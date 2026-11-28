open System
open System.Globalization
open Falco
open Falco.Routing
open Microsoft.AspNetCore.Builder
open Microsoft.AspNetCore.Http
open Mes
open Mes.Domain

let private routeValue (ctx: HttpContext) (name: string) =
    match ctx.Request.RouteValues.TryGetValue name with
    | true, v when not (isNull v) -> string v
    | _ -> ""

let private notFound msg : HttpHandler =
    Response.withStatusCode 404 >> Response.ofPlainText msg

let private readForm (ctx: HttpContext) =
    task {
        let! form = ctx.Request.ReadFormAsync()
        return form |> Seq.map (fun kv -> kv.Key, string kv.Value) |> Map.ofSeq
    }

/// Never echo passkeys back into a page
let private withoutPasskeys (values: Map<string, string>) =
    values |> Map.filter (fun key _ -> not (key.EndsWith "__key"))

let private parseDate (s: string) =
    match DateOnly.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None) with
    | true, d -> Some d
    | _ -> None

// ---------------------------------------------------------------- runs & steps

let private withRun (handler: ProductionRun -> HttpHandler) : HttpHandler =
    fun ctx ->
        match Store.findRun (routeValue ctx "run") with
        | Some r -> handler r ctx
        | None -> notFound "Unknown run" ctx

let private withStep (handler: ProductionRun -> StepKey -> StepDef -> HttpHandler) : HttpHandler =
    withRun (fun r ctx ->
        match Store.parseKey (routeValue ctx "key") |> Option.bind (fun k -> Store.findStep r k |> Option.map (fun s -> k, s)) with
        | Some(k, s) -> handler r k s ctx
        | None -> notFound "Unknown step" ctx)

let showStep : HttpHandler =
    withStep (fun r k s -> Response.ofHtml (Ui.stepPage r k s Ui.emptyState))

let submitStep : HttpHandler =
    withStep (fun r k s ctx ->
        task {
            let! values = readForm ctx
            let rerender errors =
                Response.ofHtml (Ui.stepPage r k s { Values = withoutPasskeys values; Errors = errors }) ctx
            match Validation.validate r s values with
            | Error errors -> return! rerender errors
            | Ok(captured, sigs, drafts) ->
                let record =
                    { Key = k
                      CompletedAt = DateTime.Now
                      Values = captured
                      Signatures = sigs
                      Voided = None }
                match Store.complete r s.Title record drafts with
                | Ok raised ->
                    let target =
                        match raised, Store.nextPending r with
                        | dev :: _, _ -> Ui.deviationUrl dev
                        | [], Some n -> Ui.stepUrl r n
                        | [], None -> Ui.runUrl r + "/record"
                    return! Response.redirectTemporarily target ctx
                | Error msg -> return! rerender (Map.ofList [ "_form", msg ])
        })

// ---------------------------------------------------------------- bookings

type PlanRequest =
    { Recipe: Recipe
      Purpose: Purpose
      Start: DateOnly
      Batches: int
      Room: string
      Equipment: Map<string, string>
      Staff: Map<string, string> }

let private planRequest (get: string -> string) (values: seq<string * string>) =
    let prefixed (p: string) =
        values
        |> Seq.filter (fun (k, _) -> k.StartsWith p)
        |> Seq.map (fun (k, v) -> k.Substring p.Length, v)
        |> Map.ofSeq
    { Recipe = Recipe.findRecipe (get "recipe") |> Option.defaultValue Recipe.recipe
      Purpose = if get "purpose" = "RnD" then RnD else Production
      Start = parseDate (get "start") |> Option.defaultValue Data.today
      Batches = match Int32.TryParse(get "batches") with | true, n -> n | _ -> 2
      Room = get "room"
      Equipment = prefixed "eq__"
      Staff = prefixed "staff__" }

let private buildPlan auto (q: PlanRequest) =
    Planning.plan auto q.Recipe q.Purpose q.Start q.Batches q.Room q.Equipment q.Staff

let newBooking : HttpHandler =
    fun ctx ->
        let query = ctx.Request.Query
        let q = planRequest (fun k -> string query[k]) []
        Response.ofHtml (BookingUi.plannerPage (buildPlan true q) Ui.emptyState []) ctx

let submitBooking : HttpHandler =
    fun ctx ->
        task {
            let! values = readForm ctx
            let get k = values |> Map.tryFind k |> Option.defaultValue ""
            let q = planRequest get (Map.toSeq values)
            let render plan errors fieldErrors =
                Response.ofHtml (BookingUi.plannerPage plan { Values = withoutPasskeys values; Errors = fieldErrors } errors) ctx
            if get "action" <> "reserve" then
                return! render (buildPlan true q) [] Map.empty
            else
                let signOff = [ { Label = "Reserved by"; Roles = [ Supervisor ] } ]
                match Validation.validateSignatures values Validation.anyone signOff with
                | Error errs -> return! render (buildPlan false q) [ "The reservation must be signed by a supervisor." ] (Map.ofList errs)
                | Ok sigs ->
                    match Planning.reserve (fun () -> buildPlan false q) sigs.Head.PersonId with
                    | Ok b -> return! Response.redirectTemporarily (Ui.bookingUrl b.Id) ctx
                    | Error errs -> return! render (buildPlan false q) errs Map.empty
        }

let private withBooking (handler: Booking -> HttpHandler) : HttpHandler =
    fun ctx ->
        match Store.findBooking (routeValue ctx "id") with
        | Some b -> handler b ctx
        | None -> notFound "Unknown booking" ctx

let showBooking : HttpHandler = withBooking (fun b -> Response.ofHtml (BookingUi.bookingPage b None))

let cancelBooking : HttpHandler =
    withBooking (fun b ctx ->
        match Store.cancelBooking b.Id with
        | Ok() -> Response.redirectTemporarily (Ui.bookingUrl b.Id) ctx
        | Error e -> Response.ofHtml (BookingUi.bookingPage b (Some e)) ctx)

let startRun : HttpHandler =
    withBooking (fun b ctx ->
        match Store.startRun b.Id with
        | Ok r -> Response.redirectTemporarily (Ui.runUrl r) ctx
        | Error e -> Response.ofHtml (BookingUi.bookingPage b (Some e)) ctx)

let calendar : HttpHandler =
    fun ctx ->
        let from = parseDate (string ctx.Request.Query["from"]) |> Option.defaultValue Data.today
        Response.ofHtml (BookingUi.calendarPage from) ctx

// ---------------------------------------------------------------- deviations

let private withDeviation (handler: Deviation -> HttpHandler) : HttpHandler =
    fun ctx ->
        match Store.findDeviation (routeValue ctx "id") with
        | Some d -> handler d ctx
        | None -> notFound "Unknown deviation" ctx

let showDeviation : HttpHandler =
    withDeviation (fun d -> Response.ofHtml (DeviationUi.deviationPage d Ui.emptyState None))

/// Shared shape of the assess / close handlers: validate the form, apply it, show the result.
let private deviationAction validate (apply: Deviation -> 'a -> Result<'b, string>) (after: Deviation -> string) : HttpHandler =
    withDeviation (fun d ctx ->
        task {
            let! values = readForm ctx
            let rerender errors message =
                Response.ofHtml (DeviationUi.deviationPage d { Values = withoutPasskeys values; Errors = errors } message) ctx
            match validate d values with
            | Error errors -> return! rerender errors None
            | Ok decision ->
                match apply d decision with
                | Ok _ -> return! Response.redirectTemporarily (after d) ctx
                | Error e -> return! rerender Map.empty (Some e)
        })

let assessDeviation : HttpHandler =
    deviationAction
        Validation.validateAssessment
        (fun d a -> Store.assess d.Id a)
        (fun d ->
            // after "repeat the step", go straight back to the step so it can be performed again
            match Store.findDeviation d.Id, Store.findRun d.RunId with
            | Some { Assessment = Some { Decision = RepeatStep } }, Some r -> Ui.stepUrl r d.Step
            | _ -> Ui.deviationUrl d.Id)

let closeDeviation : HttpHandler =
    deviationAction (fun _ values -> Validation.validateClosure values) (fun d c -> Store.close d.Id c) (fun d -> Ui.deviationUrl d.Id)

// ---------------------------------------------------------------- telemetry & simulator

let private jsonOptions = Text.Json.JsonSerializerOptions(PropertyNamingPolicy = Text.Json.JsonNamingPolicy.CamelCase)

let telemetry : HttpHandler =
    fun ctx ->
        let channel = routeValue ctx "channel"
        let q = ctx.Request.Query
        let scenario = string q["s"]
        if string q["reset"] = "1" then
            // re-arm the scenario ("runId:stepKey:fieldId") with a fresh simulated outcome
            match scenario.Split ':' with
            | [| runId; stepKey; fieldId |] ->
                Store.findRun runId
                |> Option.bind (fun r -> Store.parseKey stepKey |> Option.bind (Store.findStep r))
                |> Option.bind (fun s -> s.Fields |> List.tryPick (function Reading(id, _, _, l) when id = fieldId -> Some l | _ -> None))
                |> Option.iter (fun l -> Telemetry.arm scenario l true)
            | _ -> ()
        Response.ofJsonOptions jsonOptions (Telemetry.read channel scenario) ctx

let toggleDevice : HttpHandler =
    fun ctx ->
        let d = routeValue ctx "device"
        Telemetry.setOffline d (not (Telemetry.isOffline d))
        Response.redirectTemporarily "/sim" ctx

let factoryReset : HttpHandler =
    fun ctx ->
        task {
            let! values = readForm ctx
            // the hidden field guards against a stray POST; the page also asks for confirmation
            if values |> Map.tryFind "confirm" <> Some "yes" then
                return! Response.ofHtml (Ui.simPage (Some "Factory reset was not confirmed; nothing was changed.")) ctx
            else
                match Store.factoryReset () with
                | Ok() -> return! Response.redirectTemporarily "/" ctx
                | Error e -> return! Response.ofHtml (Ui.simPage (Some e)) ctx
        }

let page (view: unit -> Falco.Markup.XmlNode) : HttpHandler = fun ctx -> Response.ofHtml (view ()) ctx

let wapp = WebApplication.Create()

/// State file: config key Mes:DataFile (or env var Mes__DataFile), default <content root>/data/mes-state.json
let dataFile =
    match wapp.Configuration["Mes:DataFile"] with
    | null | "" -> IO.Path.Combine(wapp.Environment.ContentRootPath, "data", "mes-state.json")
    | path -> path

printfn "MES state: %s" (Store.openStore dataFile)

wapp.UseStaticFiles() |> ignore

wapp.UseRouting()
    .UseFalco([
        get "/" calendar
        get "/bookings" (page BookingUi.bookingsPage)
        get "/bookings/new" newBooking
        post "/bookings/new" submitBooking
        get "/bookings/{id}" showBooking
        post "/bookings/{id}/cancel" cancelBooking
        post "/bookings/{id}/start" startRun
        get "/resources" (page BookingUi.resourcesPage)
        get "/deviations" (page DeviationUi.deviationsPage)
        get "/deviations/{id}" showDeviation
        post "/deviations/{id}/assess" assessDeviation
        post "/deviations/{id}/close" closeDeviation
        get "/recipe" (page Ui.recipePage)
        get "/run/{run}" (withRun (fun r -> Response.ofHtml (Ui.runPage r)))
        get "/run/{run}/record" (withRun (fun r -> Response.ofHtml (Ui.recordPage r)))
        get "/run/{run}/step/{key}" showStep
        post "/run/{run}/step/{key}" submitStep
        get "/sim" (page (fun () -> Ui.simPage None))
        post "/sim/toggle/{device}" toggleDevice
        post "/admin/factory-reset" factoryReset
        get "/api/telemetry/{channel}" telemetry
    ])
    .Run(Response.ofPlainText "Not found")
