/// Core domain types for the MES simulation.
module Mes.Domain

open System

module Fmt =
    let date (d: DateOnly) = d.ToString "dd-MMM-yyyy"
    let day (d: DateOnly) = d.ToString "ddd dd-MMM"
    let iso (d: DateOnly) = d.ToString "yyyy-MM-dd"
    let dt (d: DateTime) = d.ToString "dd-MMM-yyyy HH:mm"
    let dts (d: DateTime) = d.ToString "dd-MMM-yyyy HH:mm:ss"
    let hm (d: DateTime) = d.ToString "HH:mm"
    let stamp (d: DateTime) = d.ToString "yyMMdd-HHmmss"

// ---------------------------------------------------------------- people

type Role =
    | Cleaner
    | Operator
    | Supervisor
    | QA

module Role =
    let name =
        function
        | Cleaner -> "Cleaner"
        | Operator -> "Operator"
        | Supervisor -> "Supervisor"
        | QA -> "QA"

    let all = [ Operator; Supervisor; Cleaner; QA ]
    let parse s = all |> List.tryFind (fun r -> name r = s)

type Person =
    { Id: string
      Name: string
      Roles: Role list
      /// SHA-256 hash of the 4- or 6-character passkey. The clear passkey is never stored.
      PasskeyHash: string
      /// Days the person is not available (leave, training...)
      Unavailable: DateOnly list }

// ---------------------------------------------------------------- equipment & rooms

/// What a booking is for. Equipment and rooms are classified by which purposes they may serve.
type Purpose =
    | RnD
    | Production

type Usage =
    | RnDOnly
    | ProductionOnly
    | RnDAndProduction

module Usage =
    let allows purpose usage =
        match purpose, usage with
        | _, RnDAndProduction -> true
        | RnD, RnDOnly -> true
        | Production, ProductionOnly -> true
        | _ -> false

    let describe =
        function
        | RnDOnly -> "R&D only"
        | ProductionOnly -> "Production only"
        | RnDAndProduction -> "R&D + production"

type CleaningLocation =
    | InPlace
    | WashBay

type Equipment =
    { Id: string
      /// Equipment class, e.g. "BAL-PLATFORM". Recipes ask for a type; bookings allocate an item.
      Type: string
      Name: string
      /// Fixed in a room (provided by the room) vs. movable (drawn from the pool)
      Fixed: bool
      Usage: Usage
      LastServiced: DateOnly
      ServiceIntervalDays: int
      Cleaning: CleaningLocation }

type Room =
    { Id: string
      Name: string
      Usage: Usage
      FixedEquipment: string list }

// ---------------------------------------------------------------- materials

type LotStatus =
    | Released
    | Quarantine
    | Rejected

type Lot =
    { LotNo: string
      Material: string
      Expiry: DateOnly
      Status: LotStatus }

// ---------------------------------------------------------------- telemetry

type Profile =
    /// Reading climbs from zero towards a value (material being poured onto a balance)
    | Pour
    /// Reading fluctuates around a value (temperature, speed, timer...)
    | Steady

/// A signal that every device of a given type publishes, e.g. "net" on a balance.
type Signal =
    { Signal: string
      Label: string
      Unit: string
      Decimals: int
      Profile: Profile }

/// A concrete telemetry channel: "<device id>.<signal>"
type Channel =
    { Id: string
      Device: string
      Label: string
      Unit: string
      Decimals: int
      Profile: Profile }

// ---------------------------------------------------------------- recipe / forms

/// An equipment slot the recipe needs filled, e.g. slot "press" of type "PRESS-ROTARY".
/// A slot with a Parent is a secondary item (tooling, screen, bin, filter bag) for that parent.
type Requirement =
    { Slot: string
      Type: string
      Label: string
      Parent: string option }

type StaffRequirement = { Role: Role; Count: int }

type Ingredient =
    { Code: string
      Name: string
      Function: string
      MgPerTablet: decimal
      /// Dispensing tolerance, percent of target
      TolerancePct: decimal
      /// Recipe slot of the balance used to dispense this ingredient
      BalanceSlot: string
      /// Display unit for the dispensed quantity ("kg" or "g")
      Unit: string }

type Limit =
    | Range of min: decimal * max: decimal
    | Target of target: decimal * tolPct: decimal
    | AtMost of decimal
    | AtLeast of decimal

module Limit =
    let bounds limit =
        match limit with
        | Range(a, b) -> Some a, Some b
        | Target(t, p) -> Some(t - t * p / 100M), Some(t + t * p / 100M)
        | AtMost m -> None, Some m
        | AtLeast m -> Some m, None

    let nominal limit =
        match limit with
        | Range(a, b) -> (a + b) / 2M
        | Target(t, _) -> t
        | AtMost m -> m * 0.85M
        | AtLeast m -> m * 1.1M

    let within limit (v: decimal) =
        let lo, hi = bounds limit
        (lo |> Option.forall (fun l -> v >= l)) && (hi |> Option.forall (fun h -> v <= h))

    let describe unit limit =
        match limit with
        | Range(a, b) -> $"%g{a} – %g{b} {unit}"
        | Target(t, p) ->
            let lo, hi = bounds limit
            $"%g{t} {unit} ± %g{p}%% (%g{lo.Value} – %g{hi.Value})"
        | AtMost m -> $"≤ %g{m} {unit}"
        | AtLeast m -> $"≥ %g{m} {unit}"

/// A telemetry source named by recipe slot (or "room") and signal; resolved against a booking.
type SignalRef = { Slot: string; Signal: string }

let roomSlot = "room"

type Field =
    /// Free text shown to the user
    | Note of text: string
    /// A tick-box affirmation: "I confirm that ..."
    | Affirm of id: string * text: string
    /// A value captured from telemetry (or manually if telemetry is unavailable)
    | Reading of id: string * label: string * source: SignalRef * limit: Limit
    /// Free-text entry (e.g. reference weight set id)
    | Entry of id: string * label: string
    /// Select a lot of a material and scan its container label
    | LotSelect of id: string * material: string
    /// Automatic checks on the item booked into a slot: service date and usage classification
    | EquipmentCheck of slot: string
    /// Cleaning affirmation for the item booked into a slot (in place or at the wash bay)
    | CleanCheck of slot: string

type SignOff =
    { Label: string
      /// Any of these roles may sign
      Roles: Role list }

type Scope =
    | RunStart
    | PerBatch
    | RunEnd

type StepDef =
    { Id: string
      Title: string
      Scope: Scope
      Instructions: string list
      Fields: Field list
      Signatures: SignOff list }

type CleaningRegime =
    { ProductContact: string list
      Surfaces: string list }

type Recipe =
    { Code: string
      Name: string
      Version: string
      Description: string
      Purposes: Purpose list
      TabletMassMg: decimal
      BatchSizeTablets: int
      BatchesPerDay: int
      Ingredients: Ingredient list
      Requirements: Requirement list
      Staffing: StaffRequirement list
      /// Balance spot-check tolerance, percent
      BalanceCheckTolerancePct: decimal
      Cleaning: CleaningRegime
      Steps: StepDef list }

// ---------------------------------------------------------------- bookings

type BookingStatus =
    | Reserved
    | InProgress
    | Completed
    | Cancelled

type Allocation = { Slot: string; EquipmentId: string }

type StaffAllocation = { Role: Role; PersonId: string }

type Booking =
    { Id: string
      /// Product or study name shown on the calendar
      Title: string
      /// Recipe to run, if this booking is for one of our master recipes
      RecipeCode: string option
      Purpose: Purpose
      RoomId: string
      Start: DateOnly
      Days: int
      Batches: int
      Equipment: Allocation list
      Staff: StaffAllocation list
      Status: BookingStatus
      ReservedBy: string
      ReservedAt: DateTime }

module Booking =
    let endDate (b: Booking) = b.Start.AddDays(b.Days - 1)
    let isActive (b: Booking) = b.Status = Reserved || b.Status = InProgress

    let overlaps (start: DateOnly) (finish: DateOnly) (b: Booking) =
        isActive b && b.Start <= finish && start <= endDate b

    let covers (d: DateOnly) (b: Booking) = isActive b && b.Start <= d && d <= endDate b

// ---------------------------------------------------------------- run records

type ValueSource =
    | Auto
    | Manual of reason: string

type CapturedValue =
    { FieldId: string
      Value: string
      Source: ValueSource option
      /// Deviation under which an out-of-specification value was recorded
      Deviation: string option }

type Signature =
    { Label: string
      PersonId: string
      PersonName: string
      SignedAt: DateTime }

/// One step instance: a step definition, optionally bound to a batch number.
type StepKey = { StepId: string; Batch: int option }

/// A step record set aside (kept for audit) because the step must be performed again.
type VoidInfo =
    { Reason: string
      Deviation: string
      VoidedAt: DateTime }

type StepRecord =
    { Key: StepKey
      CompletedAt: DateTime
      Values: CapturedValue list
      Signatures: Signature list
      Voided: VoidInfo option }

// ---------------------------------------------------------------- deviations

type DeviationStatus =
    | AwaitingAssessment
    | Assessed
    | Closed

type Severity =
    | Minor
    | Major
    | Critical

type Decision =
    /// Keep the recorded value and carry on; the batch is at risk until QA closes the deviation
    | ContinueAtRisk
    /// Void the step record and perform the step again
    | RepeatStep

type Impact =
    | NoImpact
    | PotentialImpact
    | ConfirmedImpact

type Assessment =
    { Severity: Severity
      Decision: Decision
      Rationale: string
      By: Signature }

type Closure =
    { RootCause: string
      Investigation: string
      Capa: string
      Impact: Impact
      By: Signature }

/// What the operator states when recording an out-of-spec value under deviation.
type DeviationDraft =
    { FieldId: string
      FieldLabel: string
      Device: string
      Value: decimal
      Unit: string
      Spec: string
      Source: ValueSource
      Description: string
      ImmediateAction: string }

type Deviation =
    { Id: string
      RunId: string
      Step: StepKey
      StepTitle: string
      Draft: DeviationDraft
      RaisedAt: DateTime
      RaisedBy: Signature list
      Status: DeviationStatus
      Assessment: Assessment option
      Closure: Closure option }

module Deviation =
    let severityName =
        function
        | Minor -> "Minor"
        | Major -> "Major"
        | Critical -> "Critical"

    let decisionName =
        function
        | ContinueAtRisk -> "Continue at risk"
        | RepeatStep -> "Repeat the step"

    let impactName =
        function
        | NoImpact -> "No impact on product quality"
        | PotentialImpact -> "Potential impact (further testing required)"
        | ConfirmedImpact -> "Confirmed impact"

    let statusName =
        function
        | AwaitingAssessment -> "Awaiting assessment"
        | Assessed -> "Awaiting QA closure"
        | Closed -> "Closed"

    let immediateActions =
        [ "Stopped processing and informed the supervisor"
          "Re-measured; result still out of specification"
          "Material / product placed on hold"
          "Equipment taken out of use and labelled"
          "Other (see description)" ]

    let rootCauses =
        [ "Equipment"; "Material"; "Method / procedure"; "Person"; "Environment"; "Measurement system"; "Not determined" ]

type ProductionRun =
    { RunId: string
      Recipe: Recipe
      BookingId: string
      Room: string
      Batches: int
      /// Recipe slot -> booked equipment id
      Allocation: Map<string, string>
      /// Booked staff; only these people may sign the run's forms
      Staff: StaffAllocation list
      StartedAt: DateTime
      mutable Records: StepRecord list }
