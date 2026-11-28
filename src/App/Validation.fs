/// Server-side validation of submitted forms.
module Mes.Validation

open System
open System.Globalization
open Mes.Domain

type Submission = Map<string, string>

let get (form: Submission) key =
    form |> Map.tryFind key |> Option.defaultValue "" |> fun s -> s.Trim()

let parseDecimal (s: string) =
    match Decimal.TryParse(s, NumberStyles.Number, CultureInfo.InvariantCulture) with
    | true, v -> Some v
    | _ -> None

type EquipmentStatus =
    { ServiceOk: bool
      DueSoon: bool
      UsageOk: bool
      Due: DateOnly }

let equipmentStatus (purpose: Purpose) (e: Equipment) =
    let due = Data.serviceDue e
    { ServiceOk = due >= Data.today
      DueSoon = due >= Data.today && due <= Data.today.AddDays 14
      UsageOk = Usage.allows purpose e.Usage
      Due = due }

let lotProblem (material: string) (lotNo: string) =
    match Data.findLot lotNo with
    | None -> Some "Select a lot."
    | Some l when l.Material <> material -> Some $"Lot {l.LotNo} is not {material}. WRONG MATERIAL."
    | Some l when l.Status <> Released -> Some $"Lot {l.LotNo} has status {l.Status} and may not be used."
    | Some l when l.Expiry < Data.today -> Some $"Lot {l.LotNo} expired on {Fmt.date l.Expiry}."
    | Some _ -> None

/// Purpose of the booking behind a run
let runPurpose (r: ProductionRun) =
    Store.findBooking r.BookingId |> Option.map (fun b -> b.Purpose) |> Option.defaultValue Production

let private validateField (r: ProductionRun) (form: Submission) (field: Field) : Result<CapturedValue list, (string * string) list> =
    match field with
    | Note _ -> Ok []
    | Affirm(id, _) ->
        if get form id = "yes" then Ok [ { FieldId = id; Value = "confirmed"; Source = None } ]
        else Error [ id, "Confirmation required." ]
    | Entry(id, _) ->
        let v = get form id
        if v = "" then Error [ id, "Required." ] else Ok [ { FieldId = id; Value = v; Source = None } ]
    | Reading(id, _, source, limit) ->
        let ch = Store.channelId r source |> Option.bind Data.findChannel
        let unit = ch |> Option.map (fun c -> c.Unit) |> Option.defaultValue ""
        let src = get form (id + "__src")
        let reason = get form (id + "__reason")
        match ch, parseDecimal (get form id) with
        | None, _ -> Error [ id, $"No equipment is booked for slot '{source.Slot}'." ]
        | _, None -> Error [ id, "Capture the reading, or enter it manually." ]
        | _, Some _ when src = "manual" && reason = "" -> Error [ id, "A reason is required for a manual entry." ]
        | _, Some v when not (Limit.within limit v) ->
            Error [ id, $"%g{v} {unit} is OUT OF SPECIFICATION ({Limit.describe unit limit}). Adjust and re-capture, or raise a deviation." ]
        | Some c, Some v ->
            let source = if src = "manual" then Manual reason else Auto
            Ok [ { FieldId = id; Value = $"%g{v} {unit} ({c.Device})"; Source = Some source } ]
    | LotSelect(id, material) ->
        let lotNo = get form id
        let scan = get form (id + "__scan")
        match lotProblem material lotNo with
        | Some msg -> Error [ id, msg ]
        | None when not (String.Equals(scan, lotNo, StringComparison.OrdinalIgnoreCase)) ->
            Error [ id, "Scanned container label does not match the selected lot." ]
        | None -> Ok [ { FieldId = id; Value = lotNo; Source = None } ]
    | EquipmentCheck slot ->
        let key = "eq-" + slot
        match Store.equipmentIn r slot with
        | None -> Error [ key, $"No equipment is booked for slot '{slot}'." ]
        | Some e ->
            let st = equipmentStatus (runPurpose r) e
            [ if not st.ServiceOk then $"Service overdue since {Fmt.date st.Due}. Item may not be used."
              if not st.UsageOk then $"Item is classified {Usage.describe e.Usage} and may not be used for this purpose."
              if get form key <> "yes" then "Visual check confirmation required." ]
            |> function
                | [] -> Ok [ { FieldId = key; Value = $"{e.Id}: service due {Fmt.date st.Due}; visual OK"; Source = None } ]
                | errs -> Error [ key, String.concat " " errs ]
    | CleanCheck slot ->
        let key = "clean-" + slot
        match Store.equipmentIn r slot with
        | None -> Error [ key, $"No equipment is booked for slot '{slot}'." ]
        | Some e when get form key = "yes" ->
            let where = match e.Cleaning with InPlace -> "in place" | WashBay -> "at wash bay"
            Ok [ { FieldId = key; Value = $"{e.Id} cleaned {where}"; Source = None } ]
        | Some _ -> Error [ key, "Confirmation required." ]

/// Check passkey signatures. `eligible` limits who may sign (e.g. the staff booked on a run).
let validateSignatures (form: Submission) (eligible: Person -> Role -> bool) (signoffs: SignOff list) =
    let results =
        signoffs
        |> List.mapi (fun i so ->
            let key = $"sig{i}"
            let pid = get form (key + "__person")
            let pass = get form (key + "__key")
            match Data.findPerson pid with
            | None -> Error(key, "Select who is signing.")
            | Some p when not (so.Roles |> List.exists (fun r -> List.contains r p.Roles)) ->
                Error(key, $"{p.Name} does not hold a role permitted to sign here.")
            | Some p when not (so.Roles |> List.exists (eligible p)) ->
                Error(key, $"{p.Name} is not booked in a permitted role for this work.")
            | Some _ when pass.Length <> 4 && pass.Length <> 6 -> Error(key, "Passkey must be 4 or 6 characters.")
            | Some p when Data.hashPasskey pass <> p.PasskeyHash -> Error(key, "Passkey not recognised.")
            | Some p ->
                Ok { Label = so.Label
                     PersonId = p.Id
                     PersonName = p.Name
                     SignedAt = DateTime.Now })
    let errors = results |> List.choose (function Error e -> Some e | _ -> None)
    let sigs = results |> List.choose (function Ok s -> Some s | _ -> None)
    let dupes = sigs |> List.countBy (fun s -> s.PersonId) |> List.filter (fun (_, n) -> n > 1)
    if not errors.IsEmpty then Error errors
    elif not dupes.IsEmpty then Error [ $"sig{signoffs.Length - 1}", "Each signature must be from a different person." ]
    else Ok sigs

/// May this person sign in this role on this run? Only staff booked on the run, in a booked role.
let bookedOn (r: ProductionRun) (p: Person) (role: Role) =
    r.Staff |> List.exists (fun s -> s.PersonId = p.Id && s.Role = role)
    // a person booked as Supervisor may also sign as a second-person verifier if they hold the Operator role
    || (role = Operator && List.contains Operator p.Roles && r.Staff |> List.exists (fun s -> s.PersonId = p.Id))

/// Validate every field and every signature. Returns the record contents, or field-keyed errors.
let validate (r: ProductionRun) (step: StepDef) (form: Submission) =
    let fieldResults = step.Fields |> List.map (validateField r form)
    let fieldErrors = fieldResults |> List.collect (function Error e -> e | _ -> [])
    let values = fieldResults |> List.collect (function Ok v -> v | _ -> [])
    // Only check signatures once the content is right, so people don't sign an invalid form
    if not fieldErrors.IsEmpty then
        Error(Map.ofList (("_form", "Some entries need attention. Signatures were not checked.") :: fieldErrors))
    else
        match validateSignatures form (bookedOn r) step.Signatures with
        | Error e -> Error(Map.ofList e)
        | Ok sigs -> Ok(values, sigs)
