/// Views for room / equipment / personnel booking.
module Mes.BookingUi

open System
open Falco.Markup
open Mes.Domain
open Mes.Planning
open Mes.Ui

let private dateRange (b: Booking) = describeWindow (window b.Start b.Days)

let private bookingLink (b: Booking) = Elem.a [ Attr.href (bookingUrl b.Id) ] [ txt b.Id ]

// ---------------------------------------------------------------- calendar

let calendarPage (from: DateOnly) =
    let days = [ for i in 0..13 -> from.AddDays i ]
    let freeOn d = Data.rooms |> List.filter (fun r -> (bookingOn r.Id d).IsNone) |> List.length
    layout "Room calendar" None [
        Elem.section [ cls "card" ] [
            Elem.h1 [] [ txt "Room calendar" ]
            Elem.p [ cls "muted" ] [ txt "Ten processing rooms over the next two weeks. Click a booking to see its equipment and team, or a free cell to plan a booking in that room." ]
            Elem.div [ cls "cal-nav" ] [
                Elem.a [ cls "btn subtle"; Attr.href ("/?from=" + Fmt.iso (from.AddDays -7)) ] [ txt "← Week" ]
                Elem.a [ cls "btn subtle"; Attr.href "/" ] [ txt "Today" ]
                Elem.a [ cls "btn subtle"; Attr.href ("/?from=" + Fmt.iso (from.AddDays 7)) ] [ txt "Week →" ]
                Elem.a [ cls "btn primary"; Attr.href "/bookings/new" ] [ txt "New booking" ]
            ]
        ]
        Elem.section [ cls "card scroll" ] [
            Elem.table [ cls "calendar" ] [
                Elem.thead [] [
                    Elem.tr [] [
                        Elem.th [] [ txt "Room" ]
                        for d in days do
                            Elem.th [ cls (if d = Data.today then "today" else "") ] [ txt (d.ToString "ddd"); Elem.br []; txt (d.ToString "dd MMM") ]
                    ]
                ]
                Elem.tbody [] [
                    for r in Data.rooms do
                        Elem.tr [] [
                            Elem.th [ cls "room" ] [
                                Elem.strong [] [ txt r.Id ]
                                Elem.br []
                                Elem.span [ cls "muted small" ] [ txt (Usage.describe r.Usage) ]
                            ]
                            for d in days do
                                match bookingOn r.Id d with
                                | Some b ->
                                    let kind = if b.Purpose = RnD then "rnd" else "prod"
                                    let mine = if b.RecipeCode.IsSome then " ours" else ""
                                    Elem.td [ cls ($"booked {kind}{mine} st-{b.Status}".ToLower()); Attr.title $"{b.Title} ({b.Id})" ] [
                                        Elem.a [ Attr.href (bookingUrl b.Id) ] [ txt b.Title ]
                                    ]
                                | None ->
                                    Elem.td [ cls "free" ] [
                                        if d >= Data.today then
                                            Elem.a [ Attr.href $"/bookings/new?room={r.Id}&start={Fmt.iso d}"; Attr.title "Plan a booking here" ] [ txt "+" ]
                                        else Text.empty
                                    ]
                        ]
                    Elem.tr [ cls "freecount" ] [
                        Elem.th [] [ txt "Free rooms" ]
                        for d in days do
                            let n = freeOn d
                            Elem.td [ cls (if n = 0 then "full" else "") ] [ txt (if n = 0 then "FULL" else $"{n}/10") ]
                    ]
                ]
            ]
            Elem.p [ cls "legend" ] [
                Elem.span [ cls "key prod" ] []; txt " Production  "
                Elem.span [ cls "key rnd" ] []; txt " R&D  "
                Elem.span [ cls "key ours" ] []; txt " Runs of our master recipes (can be started from the booking)"
            ]
        ]
    ]

// ---------------------------------------------------------------- bookings list & detail

let bookingsPage () =
    let all = Store.bookings () |> List.sortBy (fun b -> b.Start, b.RoomId)
    layout "Bookings" None [
        Elem.section [ cls "card" ] [
            Elem.h1 [] [ txt "Bookings" ]
            Elem.table [] [
                Elem.thead [] [ Elem.tr [] [ for h in [ "ID"; "Product / study"; "Purpose"; "Room"; "Dates"; "Batches"; "Status"; "" ] do Elem.th [] [ txt h ] ] ]
                Elem.tbody [] [
                    for b in all do
                        Elem.tr [] [
                            Elem.td [] [ bookingLink b ]
                            Elem.td [] [ txt b.Title ]
                            Elem.td [] [ txt (purposeName b.Purpose) ]
                            Elem.td [] [ txt b.RoomId ]
                            Elem.td [] [ txt (dateRange b) ]
                            Elem.td [ cls "num" ] [ txt (string b.Batches) ]
                            Elem.td [] [ statusPill b.Status ]
                            Elem.td [] [
                                match Store.runForBooking b.Id with
                                | Some r -> Elem.a [ Attr.href (runUrl r) ] [ txt "Open run" ]
                                | None -> Text.empty
                            ]
                        ]
                ]
            ]
        ]
    ]

let bookingPage (b: Booking) (error: string option) =
    let w = window b.Start b.Days
    let recipe = b.RecipeCode |> Option.bind Recipe.findRecipe
    let label slot =
        recipe
        |> Option.bind (fun r -> r.Requirements |> List.tryFind (fun q -> q.Slot = slot))
        |> Option.map (fun q -> q.Label)
        |> Option.defaultValue slot
    layout ("Booking " + b.Id) None [
        Elem.section [ cls "card" ] [
            Elem.p [ cls "crumb" ] [ txt $"Booking {b.Id}" ]
            Elem.h1 [] [ txt b.Title ]
            Elem.p [] [
                statusPill b.Status
                txt $" {purposeName b.Purpose} · {b.RoomId} · {describeWindow w} ({b.Days} day(s)) · {b.Batches} batch(es)"
            ]
            Elem.p [ cls "muted" ] [ txt $"Reserved by {Data.personName b.ReservedBy} on {Fmt.dt b.ReservedAt}" ]
            match error with
            | Some e -> Elem.div [ cls "banner err" ] [ txt e ]
            | None -> Text.empty
            Elem.div [ cls "actions" ] [
                match Store.runForBooking b.Id with
                | Some r -> Elem.a [ cls "btn primary"; Attr.href (runUrl r) ] [ txt "Open production run →" ]
                | None when b.Status = Reserved && recipe.IsSome ->
                    Elem.form [ Attr.method "post"; Attr.action (bookingUrl b.Id + "/start") ] [
                        Elem.button [ Attr.type' "submit"; cls "btn primary" ] [ txt "Start production run" ]
                    ]
                | None -> Text.empty
                if b.Status = Reserved then
                    Elem.form [ Attr.method "post"; Attr.action (bookingUrl b.Id + "/cancel") ] [
                        Elem.button [ Attr.type' "submit"; cls "btn subtle" ] [ txt "Cancel booking" ]
                    ]
                else Text.empty
            ]
            if b.Status = Reserved && (b.Start <> Data.today) then
                Elem.p [ cls "muted small" ] [ txt "Simulation note: a real system would only allow the run to start within the booked dates." ]
            else Text.empty
        ]
        Elem.section [ cls "card" ] [
            Elem.h2 [] [ txt "Equipment" ]
            if b.Equipment.IsEmpty then Elem.p [ cls "muted" ] [ txt "No equipment reserved." ] else Text.empty
            Elem.table [] [
                Elem.thead [] [ Elem.tr [] [ for h in [ "Requirement"; "Item"; "Description"; "Source"; "Use"; "Service due" ] do Elem.th [] [ txt h ] ] ]
                Elem.tbody [] [
                    for a in b.Equipment do
                        match Data.findEquipment a.EquipmentId with
                        | Some e ->
                            let due = Data.serviceDue e
                            Elem.tr [] [
                                Elem.td [] [ txt (label a.Slot) ]
                                Elem.td [] [ Elem.strong [] [ txt e.Id ] ]
                                Elem.td [] [ txt e.Name ]
                                Elem.td [] [ txt (if e.Fixed then "Room (fixed)" else "Movable pool") ]
                                Elem.td [] [ txt (Usage.describe e.Usage) ]
                                Elem.td [] [ pill (if due < w.End then "bad" else "ok") (Fmt.date due) ]
                            ]
                        | None -> Elem.tr [] [ Elem.td [] [ txt a.Slot ]; Elem.td [] [ txt a.EquipmentId ] ]
                ]
            ]
        ]
        Elem.section [ cls "card" ] [
            Elem.h2 [] [ txt "Team" ]
            if b.Staff.IsEmpty then Elem.p [ cls "muted" ] [ txt "Staffed by another department." ] else Text.empty
            Elem.ul [] [ for s in b.Staff do Elem.li [] [ txt $"{Role.name s.Role}: {Data.personName s.PersonId} ({s.PersonId})" ] ]
        ]
    ]

// ---------------------------------------------------------------- planner

let private problemText (ps: string list) = String.concat "; " ps

let plannerPage (p: Plan) (st: FormState) (errors: string list) =
    let w = p.Window
    let purposeOpt (x: Purpose) label = Elem.option ([ Attr.value (string x) ] @ bool "selected" (p.Purpose = x)) [ txt label ]
    let autosubmit = data "autosubmit" "1"
    layout "New booking" None [
        Elem.form [ Attr.method "post"; Attr.action "/bookings/new"; cls "planner"; Attr.create "autocomplete" "off" ] [
            Elem.section [ cls "card" ] [
                Elem.h1 [] [ txt "New booking" ]
                Elem.p [ cls "muted" ] [ txt "Choose the dates and batch count; the system offers rooms, equipment and people that are free for the whole booking, and explains why the others are not." ]
                Elem.div [ cls "row" ] [
                    Elem.label [] [
                        txt "Recipe"
                        Elem.select [ Attr.name "recipe" ] [ for r in Recipe.recipes do Elem.option [ Attr.value r.Code ] [ txt $"{r.Name} ({r.Code})" ] ]
                    ]
                    Elem.label [] [
                        txt "Purpose"
                        Elem.select [ Attr.name "purpose"; autosubmit ] [ purposeOpt Production "Production"; purposeOpt RnD "R&D" ]
                    ]
                    Elem.label [] [
                        txt "Start date"
                        Elem.input [ Attr.type' "date"; Attr.name "start"; Attr.value (Fmt.iso w.Start); Attr.create "min" (Fmt.iso Data.today); autosubmit ]
                    ]
                    Elem.label [] [
                        txt "Batches"
                        Elem.input [ Attr.type' "number"; Attr.name "batches"; Attr.value (string p.Batches); Attr.create "min" "1"; Attr.create "max" "10"; autosubmit ]
                    ]
                ]
                Elem.p [] [
                    txt $"{p.Batches} batch(es) at {p.Recipe.BatchesPerDay} per day → "
                    Elem.strong [] [ txt $"{Recipe.daysFor p.Recipe p.Batches} day(s): {describeWindow w}" ]
                ]
                if not errors.IsEmpty then
                    Elem.div [ cls "banner err" ] [
                        Elem.strong [] [ txt "Cannot reserve:" ]
                        Elem.ul [] [ for e in errors do Elem.li [] [ txt e ] ]
                    ]
                else Text.empty
            ]
            Elem.section [ cls "card" ] [
                Elem.h2 [] [ txt "Room" ]
                Elem.div [ cls "rooms" ] [
                    for c in roomCandidates p.Recipe p.Purpose w do
                        let selected = p.Room |> Option.exists (fun r -> r.Id = c.Item.Id)
                        Elem.label [ cls ("roomopt" + (if c.Ok then " ok" else " no") + (if selected then " selected" else "")) ] [
                            Elem.input ([ Attr.type' "radio"; Attr.name "room"; Attr.value c.Item.Id; autosubmit ] @ bool "checked" selected)
                            Elem.span [ cls "roomname" ] [ Elem.strong [] [ txt c.Item.Id ]; txt (" " + c.Item.Name) ]
                            Elem.span [ cls "muted small" ] [ txt ("Fixed: " + (if c.Item.FixedEquipment.IsEmpty then "none" else String.concat ", " c.Item.FixedEquipment)) ]
                            if c.Ok then Elem.span [ cls "small okt" ] [ txt "Available — has all room-provided equipment" ]
                            else Elem.ul [ cls "small why" ] [ for x in c.Problems do Elem.li [] [ txt x ] ]
                        ]
                ]
            ]
            Elem.section [ cls "card" ] [
                Elem.h2 [] [ txt "Equipment" ]
                Elem.p [ cls "muted" ] [ txt "Room-provided items come from the chosen room; movable items from the pool. Secondary items are reserved with their parent." ]
                Elem.table [ cls "alloc" ] [
                    Elem.thead [] [ Elem.tr [] [ for h in [ "Requirement"; "Type"; "Allocated item" ] do Elem.th [] [ txt h ] ] ]
                    Elem.tbody [] [
                        for req, chosen in p.Equipment do
                            let cands = equipmentCandidates p.Purpose w p.Room req
                            let key = "eq__" + req.Slot
                            Elem.tr [ cls (if req.Parent.IsSome then "secondary" else "") ] [
                                Elem.td [] [ txt (if req.Parent.IsSome then "↳ " + req.Label else req.Label) ]
                                Elem.td [ cls "muted" ] [ txt ((Data.typeName req.Type) + (if isRoomProvided req.Type then " (room)" else "")) ]
                                Elem.td [] [
                                    if cands.IsEmpty then Elem.span [ cls "err" ] [ txt (if p.Room.IsNone then "Choose a room" else "None of this type here") ]
                                    else
                                        Elem.select [ Attr.name key ] [
                                            if chosen.IsNone then Elem.option [ Attr.value "" ] [ txt "— none available —" ] else Text.empty
                                            for c in cands do
                                                let sel = chosen |> Option.exists (fun e -> e.Id = c.Item.Id)
                                                let text = if c.Ok then $"{c.Item.Id} — {c.Item.Name} (service due {Fmt.date (Data.serviceDue c.Item)})" else $"{c.Item.Id} — unavailable: {problemText c.Problems}"
                                                Elem.option ([ Attr.value c.Item.Id ] @ bool "selected" sel @ bool "disabled" (not c.Ok && not sel)) [ txt text ]
                                        ]
                                ]
                            ]
                    ]
                ]
            ]
            Elem.section [ cls "card" ] [
                Elem.h2 [] [ txt "Team" ]
                Elem.table [ cls "alloc" ] [
                    Elem.tbody [] [
                        for role, i, chosen in p.Staff do
                            let cands = staffCandidates w role
                            Elem.tr [] [
                                Elem.td [] [ txt $"{Role.name role} {i}" ]
                                Elem.td [] [
                                    Elem.select [ Attr.name ("staff__" + staffKey role i) ] [
                                        if chosen.IsNone then Elem.option [ Attr.value "" ] [ txt "— none available —" ] else Text.empty
                                        for c in cands do
                                            let sel = chosen |> Option.exists (fun x -> x.Id = c.Item.Id)
                                            let text = if c.Ok then c.Item.Name else $"{c.Item.Name} — unavailable: {problemText c.Problems}"
                                            Elem.option ([ Attr.value c.Item.Id ] @ bool "selected" sel @ bool "disabled" (not c.Ok && not sel)) [ txt text ]
                                    ]
                                ]
                            ]
                    ]
                ]
            ]
            Elem.section [ cls "card" ] [
                Elem.h2 [] [ txt "Authorise" ]
                Elem.div [ cls "sigs-grid" ] [
                    signatureBlock st (Data.people |> List.filter (fun x -> List.contains Supervisor x.Roles)) 0 { Label = "Reserved by"; Roles = [ Supervisor ] }
                ]
            ]
            Elem.div [ cls "submit" ] [
                Elem.button [ Attr.type' "submit"; Attr.name "action"; Attr.value "check"; cls "btn" ] [ txt "Re-check availability" ]
                Elem.button [ Attr.type' "submit"; Attr.name "action"; Attr.value "reserve"; cls "btn primary big" ] [ txt "Reserve room, equipment and team" ]
            ]
        ]
    ]

// ---------------------------------------------------------------- resources

let resourcesPage () =
    let horizon = window Data.today 14
    let upcoming pred =
        Store.bookings ()
        |> List.filter (fun b -> Booking.overlaps horizon.Start horizon.End b && pred b)
        |> List.sortBy (fun b -> b.Start)
    let bookingList (bs: Booking list) =
        Elem.span [] [
            for b in bs do
                Elem.span [ cls "pill" ] [ Elem.a [ Attr.href (bookingUrl b.Id) ] [ txt $"{b.Id} {dateRange b}" ] ]
        ]
    layout "Resources" None [
        Elem.section [ cls "card" ] [
            Elem.h1 [] [ txt "Equipment" ]
            Elem.p [ cls "muted" ] [ txt "Bookings shown for the next 14 days." ]
            Elem.table [] [
                Elem.thead [] [ Elem.tr [] [ for h in [ "ID"; "Type"; "Description"; "Location"; "Use"; "Service due"; "Booked" ] do Elem.th [] [ txt h ] ] ]
                Elem.tbody [] [
                    for e in Data.equipment |> List.sortBy (fun e -> e.Fixed |> not, e.Type, e.Id) do
                        let due = Data.serviceDue e
                        let state = if due < Data.today then "bad" elif due <= Data.today.AddDays 14 then "warn" else "ok"
                        Elem.tr [] [
                            Elem.td [] [ Elem.strong [] [ txt e.Id ] ]
                            Elem.td [] [ txt (Data.typeName e.Type) ]
                            Elem.td [] [ txt e.Name ]
                            Elem.td [] [ txt (if e.Fixed then (Data.roomOf e.Id |> Option.map (fun r -> r.Id) |> Option.defaultValue "fixed") else "Movable pool") ]
                            Elem.td [] [ txt (Usage.describe e.Usage) ]
                            Elem.td [] [ pill state (Fmt.date due) ]
                            Elem.td [] [ bookingList (upcoming (fun b -> b.Equipment |> List.exists (fun a -> a.EquipmentId = e.Id))) ]
                        ]
                ]
            ]
        ]
        Elem.section [ cls "card" ] [
            Elem.h1 [] [ txt "People" ]
            Elem.table [] [
                Elem.thead [] [ Elem.tr [] [ for h in [ "ID"; "Name"; "Roles"; "Unavailable"; "Booked" ] do Elem.th [] [ txt h ] ] ]
                Elem.tbody [] [
                    for p in Data.people do
                        Elem.tr [] [
                            Elem.td [] [ txt p.Id ]
                            Elem.td [] [ txt p.Name ]
                            Elem.td [] [ txt (p.Roles |> List.map Role.name |> String.concat ", ") ]
                            Elem.td [] [ txt (p.Unavailable |> List.map Fmt.day |> String.concat ", ") ]
                            Elem.td [] [ bookingList (upcoming (fun b -> b.Staff |> List.exists (fun s -> s.PersonId = p.Id))) ]
                        ]
                ]
            ]
        ]
    ]
