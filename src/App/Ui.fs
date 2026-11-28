/// HTML views (Falco.Markup): layout, run overview, step forms, batch record, recipe, simulator.
module Mes.Ui

open System
open Falco.Markup
open Mes.Domain

let cls = Attr.class'
let data name value = Attr.create ("data-" + name) value
let bool name cond = if cond then [ Attr.createBool name ] else []
let txt = Text.enc
let pill kind (text: string) = Elem.span [ cls ("pill " + kind) ] [ txt text ]
let runUrl (r: ProductionRun) = "/run/" + r.RunId
let stepUrl (r: ProductionRun) k = runUrl r + "/step/" + Store.keyString k
let bookingUrl id = "/bookings/" + id
let deviationUrl id = "/deviations/" + id

let stepLabel (k: StepKey) (s: StepDef) =
    match k.Batch with
    | Some b -> $"Batch {b} · {s.Id} {s.Title}"
    | None -> $"{s.Id} {s.Title}"

let purposeName =
    function
    | Production -> "Production"
    | RnD -> "R&D"

let statusPill (s: BookingStatus) =
    match s with
    | Reserved -> pill "info" "Reserved"
    | InProgress -> pill "warn" "In progress"
    | Completed -> pill "ok" "Completed"
    | Cancelled -> pill "" "Cancelled"

// ---------------------------------------------------------------- layout

let layout (title: string) (run: ProductionRun option) (content: XmlNode list) =
    Elem.html [ Attr.lang "en" ] [
        Elem.head [] [
            Elem.meta [ Attr.charset "utf-8" ]
            Elem.meta [ Attr.name "viewport"; Attr.content "width=device-width, initial-scale=1" ]
            Elem.title [] [ txt $"{title} · MES" ]
            Elem.link [ Attr.rel "stylesheet"; Attr.href "/app.css" ]
        ]
        Elem.body [] [
            Elem.header [ cls "top" ] [
                Elem.a [ Attr.href "/"; cls "brand" ] [ txt "MES · simulation" ]
                Elem.nav [] [
                    Elem.a [ Attr.href "/" ] [ txt "Calendar" ]
                    Elem.a [ Attr.href "/bookings" ] [ txt "Bookings" ]
                    Elem.a [ Attr.href "/bookings/new" ] [ txt "New booking" ]
                    Elem.a [ Attr.href "/resources" ] [ txt "Resources" ]
                    let openCount = Store.deviations () |> List.filter (fun d -> d.Status <> Closed) |> List.length
                    Elem.a [ Attr.href "/deviations" ] [
                        txt "Deviations"
                        if openCount > 0 then Elem.span [ cls "navcount" ] [ txt (string openCount) ] else Text.empty
                    ]
                    Elem.a [ Attr.href "/recipe" ] [ txt "Recipe" ]
                    Elem.a [ Attr.href "/sim" ] [ txt "Simulator" ]
                ]
            ]
            match run with
            | Some r ->
                Elem.div [ cls "runbar" ] [
                    Elem.a [ Attr.href (runUrl r) ] [ Elem.strong [] [ txt r.RunId ] ]
                    txt $" · {r.Recipe.Name} · {r.Room} · {r.Batches} batch(es) · "
                    Elem.a [ Attr.href (runUrl r + "/record") ] [ txt "Batch record" ]
                    txt " · "
                    Elem.a [ Attr.href (bookingUrl r.BookingId) ] [ txt ("Booking " + r.BookingId) ]
                ]
            | None -> Text.empty
            Elem.main [] content
            Elem.script [ Attr.src "/app.js" ] []
        ]
    ]

// ---------------------------------------------------------------- deviations on a run

let deviationStatusPill (d: Deviation) =
    match d.Status with
    | AwaitingAssessment -> pill "bad" (Deviation.statusName d.Status)
    | Assessed -> pill "warn" (Deviation.statusName d.Status)
    | Closed -> pill "ok" (Deviation.statusName d.Status)

/// Banner shown while deviations hold the run
let holdBanner (r: ProductionRun) =
    match Store.holding r with
    | [] -> Text.empty
    | ds ->
        Elem.div [ cls "banner hold" ] [
            Elem.strong [] [ txt "RUN ON HOLD. " ]
            txt "Nothing more can be recorded until a supervisor has assessed: "
            for d in ds do
                Elem.a [ cls "pill bad"; Attr.href (deviationUrl d.Id) ] [ txt $"{d.Id} · {d.Draft.FieldLabel}" ]
        ]

/// Table of a run's deviations
let deviationTable (ds: Deviation list) =
    Elem.table [] [
        Elem.thead [] [ Elem.tr [] [ for h in [ "ID"; "Step"; "Reading"; "Value"; "Spec"; "Severity"; "Decision"; "Status" ] do Elem.th [] [ txt h ] ] ]
        Elem.tbody [] [
            for d in ds do
                Elem.tr [] [
                    Elem.td [] [ Elem.a [ Attr.href (deviationUrl d.Id) ] [ Elem.strong [] [ txt d.Id ] ] ]
                    Elem.td [] [ txt (match d.Step.Batch with Some b -> $"B{b} · {d.StepTitle}" | None -> d.StepTitle) ]
                    Elem.td [] [ txt d.Draft.FieldLabel ]
                    Elem.td [ cls "num" ] [ txt $"%g{d.Draft.Value} {d.Draft.Unit}" ]
                    Elem.td [] [ txt d.Draft.Spec ]
                    Elem.td [] [ txt (d.Assessment |> Option.map (fun a -> Deviation.severityName a.Severity) |> Option.defaultValue "—") ]
                    Elem.td [] [ txt (d.Assessment |> Option.map (fun a -> Deviation.decisionName a.Decision) |> Option.defaultValue "—") ]
                    Elem.td [] [ deviationStatusPill d ]
                ]
        ]
    ]

// ---------------------------------------------------------------- run overview

let runPage (r: ProductionRun) =
    let next = Store.nextPending r
    let item (k: StepKey, s: StepDef) =
        let state, badge =
            match Store.recordFor r k with
            | Some rec' -> "done", $"✓ {Fmt.hm rec'.CompletedAt}"
            | None when Some k = next -> "next", "Next"
            | None -> "locked", "Pending"
        Elem.li [ cls ("step " + state) ] [
            Elem.a [ Attr.href (stepUrl r k) ] [ txt (s.Id + " " + s.Title) ]
            Elem.span [ cls "badge" ] [ txt badge ]
        ]
    let groups =
        Store.sequence r
        |> List.groupBy (fun (k, s) ->
            match s.Scope, k.Batch with
            | RunStart, _ -> "Before first batch"
            | PerBatch, Some b -> $"Batch {b}"
            | _ -> "After last batch")
    let total = Store.sequence r |> List.length
    layout "Run" (Some r) [
        Elem.section [ cls "card" ] [
            Elem.h1 [] [ txt $"Production run {r.RunId}" ]
            Elem.p [] [ txt $"{r.Recipe.Name} ({r.Recipe.Code} v{r.Recipe.Version}) in {r.Room}. Started {Fmt.dt r.StartedAt}." ]
            Elem.p [] [
                txt "Team: "
                txt (r.Staff |> List.map (fun s -> $"{Data.personName s.PersonId} ({Role.name s.Role})") |> String.concat ", ")
            ]
            let done' = Store.sequence r |> List.filter (fun (k, _) -> (Store.recordFor r k).IsSome) |> List.length
            Elem.p [] [ txt $"{done'} of {total} steps complete." ]
            holdBanner r
            match next with
            | Some k when (Store.holding r).IsEmpty -> Elem.a [ cls "btn primary"; Attr.href (stepUrl r k) ] [ txt "Open next step →" ]
            | Some _ -> Text.empty
            | None when (Store.openDeviations r).IsEmpty -> Elem.p [ cls "ok" ] [ txt "All steps complete and no open deviations. Batch record ready for QA release." ]
            | None -> Elem.p [ cls "warn" ] [ txt "All steps complete, but the batch cannot be released while deviations are open." ]
        ]
        match Store.deviationsFor r.RunId with
        | [] -> Text.empty
        | ds -> Elem.section [ cls "card" ] [ Elem.h2 [] [ txt "Deviations" ]; deviationTable ds ]
        Elem.div [ cls "groups" ] [
            for name, steps in groups do
                Elem.section [ cls "card" ] [ Elem.h2 [] [ txt name ]; Elem.ol [ cls "steps" ] (steps |> List.map item) ]
        ]
    ]

// ---------------------------------------------------------------- recipe document

let recipePage () =
    let rc = Recipe.recipe
    layout "Recipe" None [
        Elem.section [ cls "card" ] [
            Elem.h1 [] [ txt rc.Name ]
            Elem.p [ cls "muted" ] [
                txt $"{rc.Code} · version {rc.Version} · batch size {rc.BatchSizeTablets:N0} tablets ({Recipe.batchMassKg} kg) · {rc.BatchesPerDay} batches per day"
            ]
            Elem.p [] [ txt rc.Description ]
            Elem.p [ cls "warn" ] [ txt "Veltrazine is an invented substance. This recipe exists only to exercise the MES simulation." ]
        ]
        Elem.section [ cls "card" ] [
            Elem.h2 [] [ txt "Formula" ]
            Elem.table [] [
                Elem.thead [] [ Elem.tr [] [ for h in [ "Code"; "Material"; "Function"; "mg / tablet"; "Per batch"; "Tolerance"; "Balance" ] do Elem.th [] [ txt h ] ] ]
                Elem.tbody [] [
                    for i in rc.Ingredients do
                        Elem.tr [] [
                            Elem.td [] [ txt i.Code ]
                            Elem.td [] [ txt i.Name ]
                            Elem.td [] [ txt i.Function ]
                            Elem.td [ cls "num" ] [ txt $"%g{i.MgPerTablet}" ]
                            Elem.td [ cls "num" ] [ txt $"%g{Recipe.targetQty i} {i.Unit}" ]
                            Elem.td [ cls "num" ] [ txt $"± %g{i.TolerancePct}%%" ]
                            Elem.td [] [ txt i.BalanceSlot ]
                        ]
                    Elem.tr [ cls "total" ] [
                        Elem.td [] []
                        Elem.td [] [ txt "Purified water (granulating fluid, removed on drying)" ]
                        Elem.td [] [ txt "Solvent" ]
                        Elem.td [ cls "num" ] [ txt "—" ]
                        Elem.td [ cls "num" ] [ txt $"%g{Recipe.purifiedWaterKg} kg" ]
                        Elem.td [ cls "num" ] [ txt "± 2%" ]
                        Elem.td [] [ txt "platform-balance" ]
                    ]
                    Elem.tr [ cls "total" ] [
                        Elem.td [] []; Elem.td [] [ txt "Total tablet mass" ]; Elem.td [] []
                        Elem.td [ cls "num" ] [ txt $"%g{rc.TabletMassMg}" ]
                        Elem.td [ cls "num" ] [ txt $"%g{Recipe.batchMassKg} kg" ]
                        Elem.td [] []; Elem.td [] []
                    ]
                ]
            ]
        ]
        Elem.section [ cls "card" ] [
            Elem.h2 [] [ txt "Resource requirements" ]
            Elem.p [ cls "muted" ] [ txt "Each requirement is filled by a specific item when the run is booked. Room-provided items come from the room's fixed equipment; the rest come from the movable pool." ]
            Elem.table [] [
                Elem.thead [] [ Elem.tr [] [ for h in [ "Slot"; "Requirement"; "Type"; "Source"; "Secondary item for" ] do Elem.th [] [ txt h ] ] ]
                Elem.tbody [] [
                    for q in rc.Requirements do
                        Elem.tr [] [
                            Elem.td [] [ Elem.code [] [ txt q.Slot ] ]
                            Elem.td [] [ txt q.Label ]
                            Elem.td [] [ txt (Data.typeName q.Type) ]
                            Elem.td [] [ txt (if Planning.isRoomProvided q.Type then "Room (fixed)" else "Movable pool") ]
                            Elem.td [] [ txt (q.Parent |> Option.defaultValue "") ]
                        ]
                ]
            ]
            Elem.h3 [] [ txt "Staffing" ]
            Elem.ul [] [ for s in rc.Staffing do Elem.li [] [ txt $"{s.Count} × {Role.name s.Role}" ] ]
        ]
        Elem.section [ cls "card" ] [
            Elem.h2 [] [ txt "Cleaning regime" ]
            Elem.h3 [] [ txt "Product-contact parts" ]
            Elem.ol [] [ for s in rc.Cleaning.ProductContact do Elem.li [] [ txt s ] ]
            Elem.h3 [] [ txt "Room surfaces" ]
            Elem.ol [] [ for s in rc.Cleaning.Surfaces do Elem.li [] [ txt s ] ]
            Elem.p [] [ txt $"Balance spot-check acceptance: ± %g{rc.BalanceCheckTolerancePct}%% of reference mass." ]
        ]
        Elem.section [ cls "card" ] [
            Elem.h2 [] [ txt "Process steps" ]
            Elem.ol [ cls "process" ] [
                for s in rc.Steps do
                    let scope = match s.Scope with RunStart -> "once, before batch 1" | PerBatch -> "every batch" | RunEnd -> "once, after last batch"
                    Elem.li [] [
                        Elem.strong [] [ txt $"{s.Id} {s.Title}" ]
                        Elem.span [ cls "muted" ] [ txt $" — {scope}; signed by: " ]
                        Elem.span [] [
                            txt (s.Signatures |> List.map (fun so -> $"""{so.Label} ({so.Roles |> List.map Role.name |> String.concat "/"})""") |> String.concat ", ")
                        ]
                        Elem.ul [] [ for i in s.Instructions do Elem.li [] [ txt i ] ]
                    ]
            ]
        ]
    ]

// ---------------------------------------------------------------- form widgets

type FormState =
    { Values: Map<string, string>
      Errors: Map<string, string> }

let emptyState = { Values = Map.empty; Errors = Map.empty }

let value (st: FormState) key = st.Values |> Map.tryFind key |> Option.defaultValue ""

let errorFor (st: FormState) key =
    match st.Errors |> Map.tryFind key with
    | Some e -> Elem.div [ cls "err" ] [ txt e ]
    | None -> Text.empty

let hasError (st: FormState) key = st.Errors.ContainsKey key

let private checkbox (st: FormState) (id: string) (text: string) =
    Elem.div [ cls (if hasError st id then "field affirm invalid" else "field affirm") ] [
        Elem.label [] [
            Elem.input ([ Attr.type' "checkbox"; Attr.name id; Attr.value "yes" ] @ bool "checked" (value st id = "yes"))
            Elem.span [] [ txt text ]
        ]
        errorFor st id
    ]

let private readingWidget (r: ProductionRun) (scenarioPrefix: string) (st: FormState) (id, label: string, source: SignalRef, limit) =
    match Store.channelId r source |> Option.bind Data.findChannel with
    | None -> Elem.div [ cls "field invalid" ] [ txt $"{label}: no equipment booked for slot '{source.Slot}'." ]
    | Some ch ->
        let lo, hi = Limit.bounds limit
        let scenario = scenarioPrefix + ":" + id
        Telemetry.arm scenario limit false
        let src = value st (id + "__src")
        let prior = value st id
        Elem.div
            [ cls (if hasError st id then "field reading invalid" else "field reading")
              data "channel" ch.Id
              data "scenario" scenario
              data "unit" ch.Unit
              data "min" (lo |> Option.map string |> Option.defaultValue "")
              data "max" (hi |> Option.map string |> Option.defaultValue "") ] [
            Elem.div [ cls "rd-head" ] [
                Elem.strong [] [ txt label ]
                Elem.span [ cls "spec" ] [ txt ("Spec: " + Limit.describe ch.Unit limit) ]
                Elem.span [ cls "dev" ] [ txt ch.Id ]
            ]
            Elem.div [ cls "rd-live" ] [
                Elem.span [ cls "rd-value" ] [ txt "—" ]
                Elem.span [ cls "rd-unit" ] [ txt ch.Unit ]
                Elem.span [ cls "rd-state" ] [ txt "connecting…" ]
            ]
            Elem.div [ cls "rd-actions" ] [
                Elem.button [ Attr.type' "button"; cls "btn capture"; Attr.createBool "disabled" ] [ txt "Capture reading" ]
                Elem.button [ Attr.type' "button"; cls "btn subtle reset" ] [ txt "Re-weigh / re-measure" ]
                Elem.button [ Attr.type' "button"; cls "btn subtle manual-toggle" ] [ txt "Enter manually" ]
            ]
            Elem.div ([ cls "rd-manual" ] @ bool "hidden" (src <> "manual")) [
                Elem.label [] [
                    txt $"Manual value ({ch.Unit})"
                    Elem.input [ Attr.type' "text"; Attr.create "inputmode" "decimal"; cls "manual-value"; Attr.value (if src = "manual" then prior else "") ]
                ]
                Elem.label [] [
                    txt "Reason for manual entry"
                    Elem.input [ Attr.type' "text"; Attr.name (id + "__reason"); Attr.value (value st (id + "__reason")); Attr.placeholder "e.g. balance interface offline – read from display" ]
                ]
            ]
            let priorOos = Validation.parseDecimal prior |> Option.exists (fun v -> not (Limit.within limit v))
            let devKey = id + "__dev"
            Elem.div ([ cls "rd-deviation" ] @ bool "hidden" (not priorOos && value st devKey <> "yes")) [
                Elem.p [ cls "dev-intro" ] [
                    Elem.strong [] [ txt "Out of specification. " ]
                    txt "Re-measure if you think the reading is wrong. Otherwise record the value under a deviation: the run is then held until a supervisor assesses it."
                ]
                Elem.label [ cls "dev-check" ] [
                    Elem.input ([ Attr.type' "checkbox"; Attr.name devKey; Attr.value "yes" ] @ bool "checked" (value st devKey = "yes"))
                    Elem.span [] [ txt "Record this value under a deviation" ]
                ]
                Elem.label [] [
                    txt "What happened"
                    Elem.textarea [ Attr.name (id + "__dev_desc"); Attr.rows "3"; Attr.placeholder "Describe the observation, what was checked, and anything unusual" ] [ txt (value st (id + "__dev_desc")) ]
                ]
                Elem.label [] [
                    txt "Immediate action taken"
                    Elem.select [ Attr.name (id + "__dev_action") ] [
                        Elem.option [ Attr.value "" ] [ txt "— select —" ]
                        for a in Deviation.immediateActions do
                            Elem.option ([ Attr.value a ] @ bool "selected" (value st (id + "__dev_action") = a)) [ txt a ]
                    ]
                ]
            ]
            Elem.div [ cls "rd-captured" ] [
                txt "Recorded: "
                Elem.strong [ cls "rd-recorded" ] [ txt (if prior = "" then "nothing yet" else $"{prior} {ch.Unit}") ]
                Elem.span [ cls "rd-src" ] [ txt (if src = "" then "" else $" ({src})") ]
            ]
            Elem.input [ Attr.type' "hidden"; Attr.name id; Attr.value prior; cls "rd-hidden-value" ]
            Elem.input [ Attr.type' "hidden"; Attr.name (id + "__src"); Attr.value src; cls "rd-hidden-src" ]
            errorFor st id
        ]

let private lotWidget (st: FormState) (id: string) (material: string) =
    let selected = value st id
    Elem.div [ cls (if hasError st id then "field lot invalid" else "field lot") ] [
        Elem.label [] [
            txt $"Lot of {material}"
            Elem.select [ Attr.name id ] [
                Elem.option [ Attr.value "" ] [ txt "— select lot —" ]
                for l in Data.lotsFor material do
                    let expired = l.Expiry < Data.today
                    let note = $"""{l.Status}{if expired then ", EXPIRED" else ""} · exp {Fmt.date l.Expiry}"""
                    Elem.option ([ Attr.value l.LotNo ] @ bool "selected" (selected = l.LotNo)) [ txt $"{l.LotNo} ({note})" ]
            ]
        ]
        Elem.label [] [
            txt "Scan container label (or type lot number)"
            Elem.input [ Attr.type' "text"; Attr.name (id + "__scan"); Attr.value (value st (id + "__scan")); Attr.create "autocomplete" "off" ]
        ]
        errorFor st id
    ]

let private slotHeading (r: ProductionRun) (slot: string) (e: Equipment) =
    let req = Store.requirement r slot
    Elem.div [ cls "eq-head" ] [
        Elem.strong [] [ txt $"{e.Id} " ]
        txt e.Name
        Elem.span [ cls "muted" ] [
            txt (req |> Option.map (fun q -> " · " + q.Label) |> Option.defaultValue "")
            txt (if e.Fixed then " · fixed in room" else " · movable")
        ]
    ]

let private equipmentWidget (r: ProductionRun) (st: FormState) (slot: string) =
    let key = "eq-" + slot
    match Store.equipmentIn r slot with
    | None -> Elem.div [ cls "field invalid" ] [ txt $"No equipment booked for slot '{slot}'." ]
    | Some e ->
        let s = Validation.equipmentStatus (Validation.runPurpose r) e
        Elem.div [ cls (if hasError st key then "field equip invalid" else "field equip") ] [
            slotHeading r slot e
            Elem.div [ cls "eq-checks" ] [
                pill (if s.ServiceOk then "ok" else "bad") (if s.ServiceOk then $"Service due {Fmt.date s.Due}" else $"SERVICE OVERDUE {Fmt.date s.Due}")
                if s.DueSoon then pill "warn" "due within 14 days" else Text.empty
                pill (if s.UsageOk then "ok" else "bad") (Usage.describe e.Usage)
                match Store.requirement r slot |> Option.bind (fun q -> q.Parent) with
                | Some parent -> pill "" ("Fit to " + (Store.equipmentIn r parent |> Option.map (fun p -> p.Id) |> Option.defaultValue parent))
                | None -> Text.empty
            ]
            Elem.label [] [
                Elem.input ([ Attr.type' "checkbox"; Attr.name key; Attr.value "yes" ] @ bool "checked" (value st key = "yes"))
                Elem.span [] [ txt "Present, labelled CLEAN, undamaged; secondary items fitted" ]
            ]
            errorFor st key
        ]

let private cleanWidget (r: ProductionRun) (st: FormState) (slot: string) =
    let key = "clean-" + slot
    match Store.equipmentIn r slot with
    | None -> Elem.div [ cls "field invalid" ] [ txt $"No equipment booked for slot '{slot}'." ]
    | Some e ->
        let where = match e.Cleaning with InPlace -> "in place" | WashBay -> "at the WASH BAY"
        checkbox st key $"{e.Id} {e.Name} cleaned {where} and visually clean"

/// Signature block. `eligible` are the people who may be chosen here.
let signatureBlock (st: FormState) (eligible: Person list) (i: int) (so: SignOff) =
    let key = $"sig{i}"
    let roles = so.Roles |> List.map Role.name |> String.concat " or "
    Elem.div [ cls (if hasError st key then "sig invalid" else "sig") ] [
        Elem.div [ cls "sig-label" ] [ Elem.strong [] [ txt so.Label ]; Elem.span [ cls "muted" ] [ txt $" — {roles}" ] ]
        Elem.label [] [
            txt "Name"
            Elem.select [ Attr.name (key + "__person") ] [
                Elem.option [ Attr.value "" ] [ txt "— select —" ]
                for p in eligible do
                    Elem.option ([ Attr.value p.Id ] @ bool "selected" (value st (key + "__person") = p.Id)) [ txt p.Name ]
            ]
        ]
        Elem.label [] [
            txt "Passkey"
            Elem.input [ Attr.type' "password"; Attr.name (key + "__key"); Attr.create "maxlength" "6"; Attr.create "autocomplete" "off"; cls "passkey" ]
        ]
        errorFor st key
    ]

let private renderField r scenarioPrefix st field =
    match field with
    | Note t -> Elem.p [ cls "note" ] [ txt t ]
    | Affirm(id, t) -> checkbox st id t
    | Entry(id, label) ->
        Elem.div [ cls (if hasError st id then "field invalid" else "field") ] [
            Elem.label [] [ txt label; Elem.input [ Attr.type' "text"; Attr.name id; Attr.value (value st id) ] ]
            errorFor st id
        ]
    | Reading(id, label, source, limit) -> readingWidget r scenarioPrefix st (id, label, source, limit)
    | LotSelect(id, material) -> lotWidget st id material
    | EquipmentCheck slot -> equipmentWidget r st slot
    | CleanCheck slot -> cleanWidget r st slot

// ---------------------------------------------------------------- step pages

let private fieldLabel (s: StepDef option) (fieldId: string) =
    s
    |> Option.bind (fun s ->
        s.Fields
        |> List.tryPick (function
            | Affirm(id, t) when id = fieldId -> Some t
            | Reading(id, l, _, _) when id = fieldId -> Some l
            | Entry(id, l) when id = fieldId -> Some l
            | LotSelect(id, m) when id = fieldId -> Some $"Lot of {m}"
            | EquipmentCheck slot when "eq-" + slot = fieldId -> Some $"Equipment check: {slot}"
            | CleanCheck slot when "clean-" + slot = fieldId -> Some $"Cleaned: {slot}"
            | _ -> None))
    |> Option.defaultValue fieldId

let private recordView (r: ProductionRun) (rec': StepRecord) =
    let s = Store.findStep r rec'.Key
    Elem.div [ cls "record" ] [
        Elem.table [] [
            Elem.thead [] [ Elem.tr [] [ Elem.th [] [ txt "Entry" ]; Elem.th [] [ txt "Value" ]; Elem.th [] [ txt "Source" ] ] ]
            Elem.tbody [] [
                for v in rec'.Values do
                    Elem.tr [] [
                        Elem.td [] [ txt (fieldLabel s v.FieldId) ]
                        Elem.td [] [ txt v.Value ]
                        Elem.td [] [
                            match v.Source with
                            | Some Auto -> txt "telemetry"
                            | Some(Manual reason) -> pill "warn" $"MANUAL: {reason}"
                            | None -> Text.empty
                            match v.Deviation with
                            | Some dev -> Elem.a [ cls "pill bad"; Attr.href (deviationUrl dev) ] [ txt $"OUT OF SPEC · {dev}" ]
                            | None -> Text.empty
                        ]
                    ]
            ]
        ]
        Elem.ul [ cls "sigs" ] [
            for sg in rec'.Signatures do
                Elem.li [] [ txt $"{sg.Label}: {sg.PersonName} ({sg.PersonId}) at {Fmt.dts sg.SignedAt}" ]
        ]
    ]

/// A voided attempt, shown greyed out for the audit trail
let private voidedView (r: ProductionRun) (rec': StepRecord) =
    match rec'.Voided with
    | None -> Text.empty
    | Some v ->
        Elem.div [ cls "voided" ] [
            Elem.p [] [
                pill "bad" "VOIDED"
                txt $" {Fmt.dts v.VoidedAt} under "
                Elem.a [ Attr.href (deviationUrl v.Deviation) ] [ txt v.Deviation ]
                txt $" — {v.Reason}"
            ]
            recordView r rec'
        ]

let stepPage (r: ProductionRun) (k: StepKey) (s: StepDef) (st: FormState) =
    let ks = Store.keyString k
    let next = Store.nextPending r
    let header =
        Elem.section [ cls "card" ] [
            Elem.p [ cls "crumb" ] [ txt (match k.Batch with Some b -> $"Batch {b} of {r.Batches}" | None -> "Run-level step") ]
            Elem.h1 [] [ txt $"{s.Id} {s.Title}" ]
            Elem.ul [ cls "instructions" ] [ for i in s.Instructions do Elem.li [] [ txt i ] ]
        ]
    let nextButton label =
        match next with
        | Some n -> Elem.a [ cls "btn primary"; Attr.href (stepUrl r n) ] [ txt label ]
        | None -> Text.empty
    let voided =
        match Store.voidedFor r k with
        | [] -> Text.empty
        | vs -> Elem.section [ cls "card" ] (Elem.h2 [] [ txt "Earlier attempts (voided)" ] :: (vs |> List.map (voidedView r)))
    match Store.recordFor r k with
    | Some rec' ->
        layout s.Title (Some r) [
            header
            holdBanner r
            Elem.section [ cls "card" ] [ Elem.h2 [] [ txt $"Completed {Fmt.dt rec'.CompletedAt}" ]; recordView r rec' ]
            voided
            if (Store.holding r).IsEmpty then nextButton "Next step →" else Text.empty
        ]
    | None when next <> Some k ->
        layout s.Title (Some r) [
            header
            Elem.section [ cls "card warn" ] [
                Elem.p [] [ txt "This step cannot be started yet: earlier steps are still open." ]
                nextButton "Go to the step that is due →"
            ]
        ]
    | None when not (Store.holding r).IsEmpty ->
        layout s.Title (Some r) [ header; holdBanner r; voided ]
    | None ->
        let eligible (so: SignOff) =
            Data.people |> List.filter (fun p -> so.Roles |> List.exists (Validation.bookedOn r p))
        layout s.Title (Some r) [
            header
            voided
            Elem.form [ Attr.method "post"; Attr.action (stepUrl r k); cls "stepform"; Attr.create "autocomplete" "off" ] [
                match st.Errors |> Map.tryFind "_form" with
                | Some e -> Elem.div [ cls "banner err" ] [ txt e ]
                | None -> Text.empty
                Elem.section [ cls "card" ] (
                    Elem.h2 [] [ txt "Record" ] :: (s.Fields |> List.map (renderField r (r.RunId + ":" + ks) st))
                )
                Elem.section [ cls "card" ] [
                    Elem.h2 [] [ txt "Signatures" ]
                    Elem.p [ cls "muted" ] [ txt "Only staff booked on this run may sign. By entering your passkey you confirm the entries above are true and were made by you or in your presence." ]
                    Elem.div [ cls "sigs-grid" ] (s.Signatures |> List.mapi (fun i so -> signatureBlock st (eligible so) i so))
                ]
                Elem.div [ cls "submit" ] [ Elem.button [ Attr.type' "submit"; cls "btn primary big" ] [ txt "Sign and complete step" ] ]
            ]
        ]

// ---------------------------------------------------------------- batch record

let recordPage (r: ProductionRun) =
    let manual =
        r.Records
        |> List.sumBy (fun x -> x.Values |> List.filter (fun v -> match v.Source with Some(Manual _) -> true | _ -> false) |> List.length)
    layout "Batch record" (Some r) (
        [ Elem.section [ cls "card" ] [
              Elem.h1 [] [ txt $"Electronic batch record — {r.RunId}" ]
              Elem.p [] [ txt $"{r.Recipe.Name} · {r.Room} · {r.Batches} batch(es) · {r.Records.Length} steps recorded" ]
              Elem.h3 [] [ txt "Equipment used" ]
              Elem.p [ cls "muted" ] [
                  txt (r.Allocation |> Map.toList |> List.map (fun (slot, id) -> $"{slot}: {id}") |> String.concat " · ")
              ]
              if manual > 0 then Elem.p [ cls "warn" ] [ txt $"{manual} value(s) were entered manually and need review." ] else Text.empty
              let openDevs = Store.openDeviations r
              let complete = (Store.nextPending r).IsNone
              Elem.h3 [] [ txt "Release status" ]
              if not openDevs.IsEmpty then
                  Elem.p [ cls "banner err" ] [ txt $"NOT RELEASABLE: {openDevs.Length} open deviation(s) must be closed by QA first." ]
              elif not complete then Elem.p [ cls "warn" ] [ txt "In progress: not all steps are complete." ]
              else Elem.p [ cls "ok" ] [ txt "All steps complete and no open deviations: ready for QA release." ]
          ]
          holdBanner r
          match Store.deviationsFor r.RunId with
          | [] -> Text.empty
          | ds -> Elem.section [ cls "card" ] [ Elem.h2 [] [ txt "Deviations" ]; deviationTable ds ]
          if r.Records.IsEmpty then Elem.section [ cls "card" ] [ Elem.p [] [ txt "No steps recorded yet." ] ] else Text.empty ]
        @ (r.Records
           |> List.map (fun rec' ->
               let title = Store.findStep r rec'.Key |> Option.map (stepLabel rec'.Key) |> Option.defaultValue (Store.keyString rec'.Key)
               Elem.section [ cls (if rec'.Voided.IsSome then "card is-voided" else "card") ] [
                   Elem.h2 [] [ txt title ]
                   Elem.p [ cls "muted" ] [ txt $"Completed {Fmt.dts rec'.CompletedAt}" ]
                   if rec'.Voided.IsSome then voidedView r rec' else recordView r rec'
               ]))
    )

// ---------------------------------------------------------------- simulator controls

let simPage (message: string option) =
    let info = Store.persistence ()
    let active =
        Store.runs ()
        |> List.collect (fun r -> r.Room :: (r.Allocation |> Map.toList |> List.map snd))
        |> Set.ofList
    let devices = Telemetry.devices |> List.sortBy (fun d -> not (active.Contains d), d)
    layout "Simulator" None [
        match message with
        | Some m -> Elem.div [ cls "banner err" ] [ txt m ]
        | None -> Text.empty
        Elem.section [ cls "card" ] [
            Elem.h2 [] [ txt "Saved state" ]
            Elem.table [] [
                Elem.tbody [] [
                    Elem.tr [] [ Elem.th [] [ txt "File" ]; Elem.td [] [ Elem.code [] [ txt (info.Path |> Option.defaultValue "none (in memory only)") ] ] ]
                    Elem.tr [] [ Elem.th [] [ txt "Last saved" ]; Elem.td [] [ txt (info.LastSaved |> Option.map Fmt.dts |> Option.defaultValue "never") ] ]
                    Elem.tr [] [ Elem.th [] [ txt "At start-up" ]; Elem.td [] [ txt info.LoadMessage ] ]
                ]
            ]
        ]
        Elem.section [ cls "card" ] [
            Elem.h1 [] [ txt "Simulator controls" ]
            Elem.p [] [ txt "Take a device offline to see the manual-entry path. Readings land out of specification about one time in eight; use “Re-weigh / re-measure” to try again. Devices used by started runs are listed first." ]
            Elem.table [] [
                Elem.thead [] [ Elem.tr [] [ Elem.th [] [ txt "Device" ]; Elem.th [] [ txt "In a run" ]; Elem.th [] [ txt "Telemetry" ]; Elem.th [] [] ] ]
                Elem.tbody [] [
                    for d in devices do
                        let off = Telemetry.isOffline d
                        Elem.tr [] [
                            Elem.td [] [ txt d ]
                            Elem.td [] [ txt (if active.Contains d then "yes" else "") ]
                            Elem.td [] [ pill (if off then "bad" else "ok") (if off then "OFFLINE" else "online") ]
                            Elem.td [] [
                                Elem.form [ Attr.method "post"; Attr.action ("/sim/toggle/" + d) ] [
                                    Elem.button [ Attr.type' "submit"; cls "btn subtle" ] [ txt (if off then "Bring online" else "Take offline") ]
                                ]
                            ]
                        ]
                ]
            ]
        ]
        Elem.section [ cls "card" ] [
            Elem.h2 [] [ txt "Demo passkeys" ]
            Elem.p [ cls "muted" ] [ txt "Shown only because this is a simulation. Passkeys are stored as SHA-256 hashes." ]
            Elem.table [] [
                Elem.thead [] [ Elem.tr [] [ for h in [ "ID"; "Name"; "Roles"; "Passkey" ] do Elem.th [] [ txt h ] ] ]
                Elem.tbody [] [
                    for p in Data.people do
                        Elem.tr [] [
                            Elem.td [] [ txt p.Id ]
                            Elem.td [] [ txt p.Name ]
                            Elem.td [] [ txt (p.Roles |> List.map Role.name |> String.concat ", ") ]
                            Elem.td [] [ Elem.code [] [ txt (Data.demoPasskeys |> List.find (fst >> (=) p.Id) |> snd) ] ]
                        ]
                ]
            ]
        ]
        Elem.section [ cls "card danger"; Attr.id "factory-reset" ] [
            Elem.h2 [] [ txt "Factory reset" ]
            Elem.p [] [
                txt "Permanently discards "
                Elem.strong [] [ txt $"all {Store.bookings().Length} bookings and {Store.runs().Length} production run(s), including signed batch records" ]
                txt ", and restores the original seed bookings. The saved state file is overwritten. This cannot be undone."
            ]
            Elem.form [ Attr.method "post"; Attr.action "/admin/factory-reset"; cls "inline"; data "confirm" "Factory reset: permanently delete all bookings, runs and batch records?" ] [
                Elem.input [ Attr.type' "hidden"; Attr.name "confirm"; Attr.value "yes" ]
                Elem.button [ Attr.type' "submit"; cls "btn danger" ] [ txt "Factory reset" ]
            ]
        ]
    ]
