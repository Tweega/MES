/// Resource planning: which rooms, equipment items and people are available for a
/// booking window, and why the others are not. Also builds and reserves bookings.
module Mes.Planning

open System
open Mes.Domain

type Window = { Start: DateOnly; End: DateOnly }

let window (start: DateOnly) days = { Start = start; End = start.AddDays(max 1 days - 1) }

let describeWindow w =
    if w.Start = w.End then Fmt.day w.Start else $"{Fmt.day w.Start} – {Fmt.day w.End}"

/// An option offered to the planner, with the reasons it cannot be used (empty = available).
type Candidate<'T> =
    { Item: 'T
      Problems: string list }

    member c.Ok = c.Problems.IsEmpty

let private overlapping (w: Window) =
    Store.bookings () |> List.filter (Booking.overlaps w.Start w.End)

let private bookingRef (b: Booking) =
    let w = window b.Start b.Days
    $"{b.Title} ({b.Id}, {describeWindow w})"

/// Is a type provided by rooms (fixed equipment) rather than drawn from the movable pool?
let isRoomProvided (typ: string) =
    Data.equipment |> List.exists (fun e -> e.Type = typ && e.Fixed)

// ---------------------------------------------------------------- equipment

let equipmentProblems (purpose: Purpose) (w: Window) (e: Equipment) =
    let due = Data.serviceDue e
    [ if not (Usage.allows purpose e.Usage) then Usage.describe e.Usage
      if due < Data.today then $"Service overdue since {Fmt.date due}"
      elif due < w.End then $"Service due {Fmt.date due}, before the booking ends"
      for b in overlapping w do
          if b.Equipment |> List.exists (fun a -> a.EquipmentId = e.Id) then "Booked: " + bookingRef b ]

let equipmentCandidates (purpose: Purpose) (w: Window) (room: Room option) (req: Requirement) =
    let pool =
        if isRoomProvided req.Type then
            room
            |> Option.map (fun r -> r.FixedEquipment |> List.choose Data.findEquipment |> List.filter (fun e -> e.Type = req.Type))
            |> Option.defaultValue []
        else
            Data.equipment |> List.filter (fun e -> not e.Fixed && e.Type = req.Type)
    pool |> List.map (fun e -> { Item = e; Problems = equipmentProblems purpose w e })

// ---------------------------------------------------------------- rooms

let roomProblems (recipe: Recipe) (purpose: Purpose) (w: Window) (room: Room) =
    [ if not (Usage.allows purpose room.Usage) then $"Room is {Usage.describe room.Usage}"
      for b in overlapping w do
          if b.RoomId = room.Id then "Booked: " + bookingRef b
      for req in recipe.Requirements do
          if isRoomProvided req.Type then
              // fixed items are booked together with their room, so only report other problems here
              let cands =
                  equipmentCandidates purpose w (Some room) req
                  |> List.map (fun c -> { c with Problems = c.Problems |> List.filter (fun x -> not (x.StartsWith "Booked:")) })
              match cands with
              | [] -> $"No {Data.typeName req.Type} in this room"
              | cs when cs |> List.forall (fun c -> not c.Ok) ->
                  for c in cs do
                      c.Item.Id + ": " + String.concat "; " c.Problems
              | _ -> () ]

let roomCandidates recipe purpose w =
    Data.rooms |> List.map (fun r -> { Item = r; Problems = roomProblems recipe purpose w r })

// ---------------------------------------------------------------- people

let personProblems (w: Window) (p: Person) =
    [ let away = p.Unavailable |> List.filter (fun d -> d >= w.Start && d <= w.End)
      if not away.IsEmpty then
          "Unavailable " + (away |> List.map Fmt.day |> String.concat ", ")
      for b in overlapping w do
          if b.Staff |> List.exists (fun s -> s.PersonId = p.Id) then "Booked: " + bookingRef b ]

let staffCandidates (w: Window) (role: Role) =
    Data.people
    |> List.filter (fun p -> List.contains role p.Roles)
    |> List.map (fun p -> { Item = p; Problems = personProblems w p })

/// Form key for the i-th person in a role, e.g. "Operator-1"
let staffKey (role: Role) (i: int) = $"{Role.name role}-{i}"

// ---------------------------------------------------------------- plans

type Plan =
    { Recipe: Recipe
      Purpose: Purpose
      Batches: int
      Window: Window
      Room: Room option
      Equipment: (Requirement * Equipment option) list
      Staff: (Role * int * Person option) list }

/// Build a plan from what the planner asked for. With `auto`, anything missing or
/// unavailable is replaced by the first available option; without it, requests are kept
/// as given so that `problems` can report them.
let plan (auto: bool) (recipe: Recipe) purpose (start: DateOnly) batches (roomId: string) (eqReq: Map<string, string>) (staffReq: Map<string, string>) =
    let w = window start (Recipe.daysFor recipe batches)
    let rooms = roomCandidates recipe purpose w
    let room =
        match rooms |> List.tryFind (fun c -> c.Item.Id = roomId) with
        | Some c when c.Ok || not auto -> Some c.Item
        | _ when auto -> rooms |> List.tryFind (fun c -> c.Ok) |> Option.map (fun c -> c.Item)
        | _ -> None
    let pick (cands: Candidate<'T> list) (id: 'T -> string) (requested: string) (used: Set<string>) =
        let free c = not (used.Contains(id c.Item))
        match cands |> List.tryFind (fun c -> id c.Item = requested) with
        | Some c when not auto -> Some c.Item
        | Some c when c.Ok && free c -> Some c.Item
        | _ when auto -> cands |> List.tryFind (fun c -> c.Ok && free c) |> Option.map (fun c -> c.Item)
        | _ -> None
    let equipment =
        recipe.Requirements
        |> List.fold
            (fun (acc, used) req ->
                let requested = eqReq |> Map.tryFind req.Slot |> Option.defaultValue ""
                let chosen = pick (equipmentCandidates purpose w room req) (fun e -> e.Id) requested used
                acc @ [ req, chosen ], (chosen |> Option.map (fun e -> Set.add e.Id used) |> Option.defaultValue used))
            ([], Set.empty)
        |> fst
    let staff =
        [ for sr in recipe.Staffing do
              for i in 1 .. sr.Count -> sr.Role, i ]
        |> List.fold
            (fun (acc, used) (role, i) ->
                let requested = staffReq |> Map.tryFind (staffKey role i) |> Option.defaultValue ""
                let chosen = pick (staffCandidates w role) (fun p -> p.Id) requested used
                acc @ [ role, i, chosen ], (chosen |> Option.map (fun p -> Set.add p.Id used) |> Option.defaultValue used))
            ([], Set.empty)
        |> fst
    { Recipe = recipe
      Purpose = purpose
      Batches = batches
      Window = w
      Room = room
      Equipment = equipment
      Staff = staff }

/// Everything that stops a plan being reserved.
let problems (p: Plan) =
    let w = p.Window
    [ if w.Start < Data.today then "The start date is in the past."
      if p.Batches < 1 || p.Batches > 10 then "Batches must be between 1 and 10."
      if not (List.contains p.Purpose p.Recipe.Purposes) then $"Recipe is not approved for {p.Purpose}."
      match p.Room with
      | None -> "No room selected."
      | Some r ->
          for x in roomProblems p.Recipe p.Purpose w r do
              $"{r.Id}: {x}"
      for req, e in p.Equipment do
          match e with
          | None -> $"{req.Label}: nothing available"
          | Some e ->
              let cands = equipmentCandidates p.Purpose w p.Room req
              match cands |> List.tryFind (fun c -> c.Item.Id = e.Id) with
              | None -> $"{req.Label}: {e.Id} is not a valid choice"
              | Some c ->
                  for x in c.Problems do
                      $"{req.Label}: {e.Id} — {x}"
      let chosenEq = p.Equipment |> List.choose snd |> List.map (fun e -> e.Id)
      if chosenEq.Length <> (List.distinct chosenEq).Length then "The same item is allocated twice."
      for role, i, person in p.Staff do
          match person with
          | None -> $"{Role.name role} {i}: nobody available"
          | Some person ->
              if not (List.contains role person.Roles) then $"{person.Name} is not a {Role.name role}"
              for x in personProblems w person do
                  $"{Role.name role} {i}: {person.Name} — {x}"
      let chosen = p.Staff |> List.choose (fun (_, _, x) -> x) |> List.map (fun x -> x.Id)
      if chosen.Length <> (List.distinct chosen).Length then "The same person is booked in two roles." ]

/// Re-check and reserve atomically, so two planners cannot take the same resources.
let reserve (build: unit -> Plan) (reservedBy: string) =
    Store.transact (fun msg -> [ msg ]) (fun () ->
        let p = build ()
        match problems p with
        | [] ->
            Ok(
                Store.addBooking (fun id ->
                    { Id = id
                      Title = p.Recipe.Name
                      RecipeCode = Some p.Recipe.Code
                      Purpose = p.Purpose
                      RoomId = p.Room.Value.Id
                      Start = p.Window.Start
                      Days = Recipe.daysFor p.Recipe p.Batches
                      Batches = p.Batches
                      Equipment =
                        p.Equipment
                        |> List.choose (fun (req, e) -> e |> Option.map (fun e -> { Slot = req.Slot; EquipmentId = e.Id }))
                      Staff = p.Staff |> List.choose (fun (role, _, x) -> x |> Option.map (fun x -> { Role = role; PersonId = x.Id }))
                      Status = Reserved
                      ReservedBy = reservedBy
                      ReservedAt = DateTime.Now })
            )
        | errs -> Error errs)

/// Booking in a room on a day, if any (for the calendar)
let bookingOn (roomId: string) (d: DateOnly) =
    Store.bookings () |> List.tryFind (fun b -> b.RoomId = roomId && Booking.covers d b)
