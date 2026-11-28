/// State for the simulation: bookings, production runs and their records.
/// State is held in memory and persisted to a JSON file after every change.
module Mes.Store

open System
open System.IO
open System.Text.Json
open System.Text.Json.Serialization
open Mes.Domain

let private gate = obj ()

/// Run a function while holding the store lock.
let locked f = lock gate f

// ---------------------------------------------------------------- seed bookings

let private seedBookings () =
    let t = Data.today
    let alloc pairs = pairs |> List.map (fun (s, e) -> { Slot = s; EquipmentId = e })
    let staff pairs = pairs |> List.map (fun (r, p) -> { Role = r; PersonId = p })
    let bk id title recipe purpose room start days batches equipment people =
        { Id = id
          Title = title
          RecipeCode = recipe
          Purpose = purpose
          RoomId = room
          Start = t.AddDays(start: int)
          Days = days
          Batches = batches
          Equipment = alloc equipment
          Staff = staff people
          Status = Reserved
          ReservedBy = "P03"
          ReservedAt = DateTime.Now.AddDays -3.0 }
    let fixedOnly (rooms: string) = Data.findRoom rooms |> Option.map (fun r -> r.FixedEquipment |> List.map (fun e -> "fixed", e)) |> Option.defaultValue []
    [ bk "B-1000" "Veltrazine 50 mg tablets" (Some Recipe.recipe.Code) Production "LAB-07" 0 1 2
          [ "granulator", "HSG-01"; "dryer", "FBD-01"; "dryer-bag", "BAG-30-1"; "blender", "BLD-03"; "bin", "BIN-50-07"
            "press", "TPR-01"; "tooling", "TL-09R-A"; "vessel", "SSV-04"; "mill", "MIL-02"; "screen", "SCR-10-1"
            "platform-balance", "BAL-P-03"; "precision-balance", "BAL-A-07"; "moisture", "MA-01"; "hardness", "HRD-02" ]
          [ Operator, "P01"; Operator, "P02"; Supervisor, "P03"; Cleaner, "P04" ]
      bk "B-1001" "Corvalin 10 mg capsules" None Production "LAB-05" 0 4 8
          [ "filler", "CAP-01"; "balance", "BAL-A-08" ] [ Operator, "P07"; Cleaner, "P09" ]
      bk "B-1002" "R&D: kiln firing trial (ceramic carrier)" None RnD "LAB-01" 0 2 1
          [ "kiln", "KLN-01"; "drill", "DRL-01"; "drill-bit", "DB-6-01"; "balance", "BAL-P-06" ] [ Operator, "P08" ]
      bk "B-1003" "Ostelanide pilot granulation" None Production "LAB-03" 0 2 2
          (fixedOnly "LAB-03" @ [ "platform-balance", "BAL-P-05"; "vessel", "SSV-05"; "moisture", "MA-02"; "hardness", "HRD-04"
                                  "tooling", "TL-09R-B"; "screen", "SCR-10-2"; "bin", "BIN-50-08"; "dryer-bag", "BAG-30-2" ])
          [ Supervisor, "P10"; Cleaner, "P05" ]
      // day +2: every room is booked
      bk "B-1004" "R&D: sintering study" None RnD "LAB-01" 2 1 1 (fixedOnly "LAB-01") []
      bk "B-1005" "R&D: granulation DoE" None RnD "LAB-02" 2 1 3 (fixedOnly "LAB-02") []
      bk "B-1006" "Ostelanide 20 mg tablets" None Production "LAB-03" 2 2 4 (fixedOnly "LAB-03") []
      bk "B-1007" "Film coating — Corvalin" None Production "LAB-04" 2 1 2 (fixedOnly "LAB-04") []
      bk "B-1008" "Pemoxal oral solution" None Production "LAB-06" 2 1 1 (fixedOnly "LAB-06") []
      bk "B-1009" "Room requalification (HVAC)" None Production "LAB-07" 2 1 0 [] []
      bk "B-1010" "R&D: binder screening" None RnD "LAB-08" 2 1 2 (fixedOnly "LAB-08") []
      bk "B-1011" "Press repair & requalification" None RnD "LAB-09" 2 2 0 [] []
      bk "B-1012" "Calcination run" None Production "LAB-10" 2 1 1 (fixedOnly "LAB-10") [] ]

let private firstFreeId = 1013

let mutable private bookingList = seedBookings ()
let mutable private runList: ProductionRun list = []
let mutable private nextId = firstFreeId

// ---------------------------------------------------------------- persistence

/// What is written to disk. Runs keep only the recipe code; the recipe itself always
/// comes from code, so a stored run never carries a stale copy of it.
type RunState =
    { RunId: string
      RecipeCode: string
      BookingId: string
      Room: string
      Batches: int
      Allocation: Map<string, string>
      Staff: StaffAllocation list
      StartedAt: DateTime
      Records: StepRecord list }

type Snapshot =
    { Version: int
      SavedAt: DateTime
      NextBookingId: int
      Bookings: Booking list
      Runs: RunState list }

let private jsonOptions =
    let o = JsonSerializerOptions(WriteIndented = true)
    JsonFSharpOptions.Default().AddToJsonSerializerOptions o
    o

type PersistenceInfo =
    { Path: string option
      LastSaved: DateTime option
      LoadMessage: string }

let mutable private statePath: string option = None
let mutable private lastSaved: DateTime option = None
let mutable private loadMessage = "Persistence not configured; state is in memory only."

let persistence () =
    { Path = statePath
      LastSaved = lastSaved
      LoadMessage = loadMessage }

let private toState (r: ProductionRun) : RunState =
    { RunId = r.RunId
      RecipeCode = r.Recipe.Code
      BookingId = r.BookingId
      Room = r.Room
      Batches = r.Batches
      Allocation = r.Allocation
      Staff = r.Staff
      StartedAt = r.StartedAt
      Records = r.Records }

let private ofState (s: RunState) : ProductionRun option =
    Recipe.findRecipe s.RecipeCode
    |> Option.map (fun recipe ->
        { RunId = s.RunId
          Recipe = recipe
          BookingId = s.BookingId
          Room = s.Room
          Batches = s.Batches
          Allocation = s.Allocation
          Staff = s.Staff
          StartedAt = s.StartedAt
          Records = s.Records })

/// Write the whole state atomically: write a temp file, then replace the real one,
/// so a crash mid-write never leaves a half-written file.
let private save () =
    match statePath with
    | None -> ()
    | Some path ->
        let now = DateTime.Now
        let snapshot =
            { Version = 1
              SavedAt = now
              NextBookingId = nextId
              Bookings = bookingList
              Runs = runList |> List.map toState }
        Directory.CreateDirectory(Path.GetDirectoryName path) |> ignore
        let tmp = path + ".tmp"
        File.WriteAllText(tmp, JsonSerializer.Serialize(snapshot, jsonOptions))
        File.Move(tmp, path, true)
        lastSaved <- Some now

/// Apply a change and persist it. If saving fails the in-memory state is rolled back,
/// so nothing is shown as done that was not written to disk.
let transact (saveFailed: string -> 'e) (change: unit -> Result<'a, 'e>) : Result<'a, 'e> =
    locked (fun () ->
        let bookings, runs, next = bookingList, runList, nextId
        let records = runList |> List.map (fun r -> r, r.Records)
        match change () with
        | Error e -> Error e
        | Ok v ->
            try
                save ()
                Ok v
            with ex ->
                bookingList <- bookings
                runList <- runs
                nextId <- next
                for r, recs in records do
                    r.Records <- recs
                let where = statePath |> Option.defaultValue "?"
                Error(saveFailed $"Could not save to {where}: {ex.Message.TrimEnd(char 46)}. Nothing was recorded."))

/// Point the store at a state file and load it. A missing file starts from the seed data;
/// an unreadable one is set aside (never overwritten) and the seed data is used.
let openStore (path: string) =
    locked (fun () ->
        statePath <- Some path
        if not (File.Exists path) then
            save ()
            loadMessage <- $"No saved state found; started from seed data and created {path}."
        else
            try
                let s = JsonSerializer.Deserialize<Snapshot>(File.ReadAllText path, jsonOptions)
                let runs = s.Runs |> List.map (fun x -> x, ofState x)
                bookingList <- s.Bookings
                runList <- runs |> List.choose snd
                nextId <- s.NextBookingId
                lastSaved <- Some s.SavedAt
                let skipped = runs |> List.filter (snd >> Option.isNone) |> List.map (fun (x, _) -> x.RunId)
                loadMessage <-
                    $"Loaded {s.Bookings.Length} bookings and {runList.Length} runs saved {Fmt.dts s.SavedAt}."
                    + (if skipped.IsEmpty then "" else " Skipped runs with unknown recipes: " + String.concat ", " skipped + ".")
            with ex ->
                let aside = $"{path}.unreadable-{Fmt.stamp DateTime.Now}"
                File.Move(path, aside)
                save ()
                loadMessage <- $"Saved state could not be read ({ex.Message}). It was moved to {aside}; started from seed data."
        loadMessage)

let private keepMessage (s: string) = s

/// Discard everything and return to the seed data. The saved file is overwritten.
let factoryReset () =
    transact keepMessage (fun () ->
        bookingList <- seedBookings ()
        runList <- []
        nextId <- firstFreeId
        Telemetry.resetAll ()
        Ok())

// ---------------------------------------------------------------- bookings

let bookings () = bookingList
let findBooking id = bookingList |> List.tryFind (fun b -> b.Id = id)

/// Add a booking. Call inside `transact` together with the availability check.
let addBooking (make: string -> Booking) =
    let b = make $"B-{nextId}"
    nextId <- nextId + 1
    bookingList <- bookingList @ [ b ]
    b

let private setStatus id status =
    bookingList <- bookingList |> List.map (fun b -> if b.Id = id then { b with Status = status } else b)

let cancelBooking id =
    transact keepMessage (fun () ->
        match findBooking id with
        | Some b when b.Status = Reserved -> setStatus id Cancelled; Ok()
        | Some b -> Error $"Booking is {b.Status}; only a reserved booking can be cancelled."
        | None -> Error "Unknown booking.")

// ---------------------------------------------------------------- runs

let runs () = runList
let findRun id = runList |> List.tryFind (fun r -> r.RunId = id)
let runForBooking bookingId = runList |> List.tryFind (fun r -> r.BookingId = bookingId)

let startRun (bookingId: string) =
    transact keepMessage (fun () ->
        match findBooking bookingId with
        | None -> Error "Unknown booking."
        | Some b ->
            match runForBooking bookingId, b.Status, b.RecipeCode |> Option.bind Recipe.findRecipe with
            | Some r, _, _ -> Ok r
            | None, Reserved, Some recipe ->
                let r =
                    { RunId = $"RUN-{b.Id}"
                      Recipe = recipe
                      BookingId = b.Id
                      Room = b.RoomId
                      Batches = b.Batches
                      Allocation = b.Equipment |> List.map (fun a -> a.Slot, a.EquipmentId) |> Map.ofList
                      Staff = b.Staff
                      StartedAt = DateTime.Now
                      Records = [] }
                runList <- runList @ [ r ]
                setStatus b.Id InProgress
                Ok r
            | None, Reserved, None -> Error "This booking is not for a master recipe held in this system."
            | None, status, _ -> Error $"Booking is {status}; a run can only start from a reserved booking.")

// ---------------------------------------------------------------- step sequence

let keyString (k: StepKey) =
    match k.Batch with
    | Some b -> $"{k.StepId}@{b}"
    | None -> k.StepId

let parseKey (s: string) =
    match s.Split '@' with
    | [| id; b |] ->
        match Int32.TryParse b with
        | true, n -> Some { StepId = id; Batch = Some n }
        | _ -> None
    | [| id |] -> Some { StepId = id; Batch = None }
    | _ -> None

/// The full ordered list of step instances for a run.
let sequence (r: ProductionRun) =
    let byScope scope = r.Recipe.Steps |> List.filter (fun s -> s.Scope = scope)
    [ for s in byScope RunStart -> { StepId = s.Id; Batch = None }, s
      for b in 1 .. r.Batches do
          for s in byScope PerBatch -> { StepId = s.Id; Batch = Some b }, s
      for s in byScope RunEnd -> { StepId = s.Id; Batch = None }, s ]

let findStep (r: ProductionRun) key = sequence r |> List.tryFind (fun (k, _) -> k = key) |> Option.map snd

let recordFor (r: ProductionRun) key = r.Records |> List.tryFind (fun x -> x.Key = key)

let nextPending (r: ProductionRun) =
    sequence r |> List.tryFind (fun (k, _) -> (recordFor r k).IsNone) |> Option.map fst

let complete (r: ProductionRun) (record: StepRecord) =
    transact keepMessage (fun () ->
        if (recordFor r record.Key).IsNone && nextPending r = Some record.Key then
            r.Records <- r.Records @ [ record ]
            if (nextPending r).IsNone then setStatus r.BookingId Completed
            Ok()
        else
            Error "This step is not the next step due, or it has already been completed.")

// ---------------------------------------------------------------- resolving recipe slots against a run

let equipmentIn (r: ProductionRun) slot =
    r.Allocation |> Map.tryFind slot |> Option.bind Data.findEquipment

let channelId (r: ProductionRun) (s: SignalRef) =
    if s.Slot = roomSlot then Some $"{r.Room}.{s.Signal}"
    else r.Allocation |> Map.tryFind s.Slot |> Option.map (fun e -> $"{e}.{s.Signal}")

let requirement (r: ProductionRun) slot =
    r.Recipe.Requirements |> List.tryFind (fun q -> q.Slot = slot)
