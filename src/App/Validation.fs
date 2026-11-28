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

let private value fieldId v source =
    { FieldId = fieldId
      Value = v
      Source = source
      Deviation = None }

/// Field placeholder for a deviation id; the store replaces it when the deviation is created.
let pendingDeviation = "pending"

type private FieldResult = Result<CapturedValue list * DeviationDraft list, (string * string) list>

let private only values : FieldResult = Ok(values, [])

let private validateField (r: ProductionRun) (form: Submission) (field: Field) : FieldResult =
    match field with
    | Note _ -> only []
    | Affirm(id, _) ->
        if get form id = "yes" then only [ value id "confirmed" None ]
        else Error [ id, "Confirmation required." ]
    | Entry(id, _) ->
        let v = get form id
        if v = "" then Error [ id, "Required." ] else only [ value id v None ]
    | Reading(id, label, source, limit) ->
        let ch = Store.channelId r source |> Option.bind Data.findChannel
        let unit = ch |> Option.map (fun c -> c.Unit) |> Option.defaultValue ""
        let src = get form (id + "__src")
        let reason = get form (id + "__reason")
        let source' = if src = "manual" then Manual reason else Auto
        match ch, parseDecimal (get form id) with
        | None, _ -> Error [ id, $"No equipment is booked for slot '{source.Slot}'." ]
        | _, None -> Error [ id, "Capture the reading, or enter it manually." ]
        | _, Some _ when src = "manual" && reason = "" -> Error [ id, "A reason is required for a manual entry." ]
        | Some c, Some v when not (Limit.within limit v) ->
            let spec = Limit.describe unit limit
            if get form (id + "__dev") <> "yes" then
                Error [ id, $"%g{v} {unit} is OUT OF SPECIFICATION ({spec}). Re-measure, or record the value under a deviation." ]
            else
                let desc = get form (id + "__dev_desc")
                let action = get form (id + "__dev_action")
                if desc = "" || action = "" then
                    Error [ id, "To record this value under a deviation, describe what happened and choose the immediate action taken." ]
                else
                    Ok(
                        [ { value id $"%g{v} {unit} ({c.Device})" (Some source') with Deviation = Some pendingDeviation } ],
                        [ { FieldId = id
                            FieldLabel = label
                            Device = c.Device
                            Value = v
                            Unit = unit
                            Spec = spec
                            Source = source'
                            Description = desc
                            ImmediateAction = action } ]
                    )
        | Some c, Some v -> only [ value id $"%g{v} {unit} ({c.Device})" (Some source') ]
    | LotSelect(id, material) ->
        let lotNo = get form id
        let scan = get form (id + "__scan")
        match lotProblem material lotNo with
        | Some msg -> Error [ id, msg ]
        | None when not (String.Equals(scan, lotNo, StringComparison.OrdinalIgnoreCase)) ->
            Error [ id, "Scanned container label does not match the selected lot." ]
        | None -> only [ value id lotNo None ]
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
                | [] -> only [ value key $"{e.Id}: service due {Fmt.date st.Due}; visual OK" None ]
                | errs -> Error [ key, String.concat " " errs ]
    | CleanCheck slot ->
        let key = "clean-" + slot
        match Store.equipmentIn r slot with
        | None -> Error [ key, $"No equipment is booked for slot '{slot}'." ]
        | Some e when get form key = "yes" ->
            let where = match e.Cleaning with InPlace -> "in place" | WashBay -> "at wash bay"
            only [ value key $"{e.Id} cleaned {where}" None ]
        | Some _ -> Error [ key, "Confirmation required." ]

/// Check passkey signatures. `eligible` returns a reason when a person may not sign in a role.
let validateSignatures (form: Submission) (eligible: Person -> Role -> string option) (signoffs: SignOff list) =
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
            | Some p when so.Roles |> List.forall (fun r -> (eligible p r).IsSome) ->
                Error(key, so.Roles |> List.pick (eligible p))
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

let anyone (_: Person) (_: Role) : string option = None

/// May this person sign in this role on this run? Only staff booked on the run, in a booked role.
let bookedOn (r: ProductionRun) (p: Person) (role: Role) =
    r.Staff |> List.exists (fun s -> s.PersonId = p.Id && s.Role = role)
    // a person booked as Supervisor may also sign as a second-person verifier if they hold the Operator role
    || (role = Operator && List.contains Operator p.Roles && r.Staff |> List.exists (fun s -> s.PersonId = p.Id))

let private bookedReason r (p: Person) role =
    if bookedOn r p role then None else Some $"{p.Name} is not booked in a permitted role for this work."

/// Validate every field and every signature. Returns the record contents and any
/// deviations to raise, or field-keyed errors.
let validate (r: ProductionRun) (step: StepDef) (form: Submission) =
    let fieldResults = step.Fields |> List.map (validateField r form)
    let fieldErrors = fieldResults |> List.collect (function Error e -> e | _ -> [])
    let values = fieldResults |> List.collect (function Ok(v, _) -> v | _ -> [])
    let drafts = fieldResults |> List.collect (function Ok(_, d) -> d | _ -> [])
    // Only check signatures once the content is right, so people don't sign an invalid form
    if not fieldErrors.IsEmpty then
        Error(Map.ofList (("_form", "Some entries need attention. Signatures were not checked.") :: fieldErrors))
    else
        match validateSignatures form (bookedReason r) step.Signatures with
        | Error e -> Error(Map.ofList e)
        | Ok sigs -> Ok(values, sigs, drafts)

// ---------------------------------------------------------------- deviation decisions

let parseSeverity =
    function
    | "Minor" -> Some Minor
    | "Major" -> Some Major
    | "Critical" -> Some Critical
    | _ -> None

let parseDecision =
    function
    | "ContinueAtRisk" -> Some ContinueAtRisk
    | "RepeatStep" -> Some RepeatStep
    | _ -> None

let parseImpact =
    function
    | "NoImpact" -> Some NoImpact
    | "PotentialImpact" -> Some PotentialImpact
    | "ConfirmedImpact" -> Some ConfirmedImpact
    | _ -> None

/// Assessor must be a supervisor who did not sign the step that raised the deviation.
let private independentOf (d: Deviation) (p: Person) (_: Role) =
    if d.RaisedBy |> List.exists (fun s -> s.PersonId = p.Id) then
        Some $"{p.Name} signed the step that raised this deviation; the assessment must be independent."
    else None

let assessmentSignOff = { Label = "Assessed by"; Roles = [ Supervisor ] }
let closureSignOff = { Label = "Closed by"; Roles = [ QA ] }

let validateAssessment (d: Deviation) (form: Submission) =
    let severity = parseSeverity (get form "severity")
    let decision = parseDecision (get form "decision")
    let rationale = get form "rationale"
    let errors =
        [ if severity.IsNone then "severity", "Choose a severity."
          if decision.IsNone then "decision", "Choose what happens to the step."
          if severity = Some Critical && decision = Some ContinueAtRisk then
              "decision", "A critical deviation cannot continue at risk; the step must be repeated."
          if rationale = "" then "rationale", "Give the rationale for the decision." ]
    if not errors.IsEmpty then Error(Map.ofList errors)
    else
        match validateSignatures form (independentOf d) [ assessmentSignOff ] with
        | Error e -> Error(Map.ofList e)
        | Ok sigs ->
            Ok
                { Severity = severity.Value
                  Decision = decision.Value
                  Rationale = rationale
                  By = sigs.Head }

let validateClosure (form: Submission) =
    let cause = get form "cause"
    let investigation = get form "investigation"
    let capa = get form "capa"
    let impact = parseImpact (get form "impact")
    let errors =
        [ if cause = "" then "cause", "Choose a root-cause category."
          if investigation = "" then "investigation", "Summarise the investigation."
          if capa = "" then "capa", "State the corrective / preventive action (or why none is needed)."
          if impact.IsNone then "impact", "Choose the product impact." ]
    if not errors.IsEmpty then Error(Map.ofList errors)
    else
        match validateSignatures form anyone [ closureSignOff ] with
        | Error e -> Error(Map.ofList e)
        | Ok sigs ->
            Ok
                { RootCause = cause
                  Investigation = investigation
                  Capa = capa
                  Impact = impact.Value
                  By = sigs.Head }
