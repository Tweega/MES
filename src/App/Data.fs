/// Seed data: people, rooms, equipment, telemetry signals and material lots.
/// Everything here is fictitious.
module Mes.Data

open System
open System.Security.Cryptography
open System.Text
open Mes.Domain

let hashPasskey (passkey: string) =
    SHA256.HashData(Encoding.UTF8.GetBytes passkey) |> Convert.ToHexString

let today = DateOnly.FromDateTime DateTime.Today
let private d n = today.AddDays(n: int)

// ---------------------------------------------------------------- people
// Passkeys are listed here ONLY so the simulation can be driven; a real system
// would never hold them in clear.

let demoPasskeys =
    [ "P01", "4821"
      "P02", "735190"
      "P03", "2468"
      "P04", "1357"
      "P05", "K7Q2"
      "P06", "908172"
      "P07", "3141"
      "P08", "662607"
      "P09", "B8C4"
      "P10", "1123" ]

let private person id name roles unavailable =
    { Id = id
      Name = name
      Roles = roles
      PasskeyHash = demoPasskeys |> List.find (fst >> (=) id) |> snd |> hashPasskey
      Unavailable = unavailable }

let people =
    [ person "P01" "Amira Okafor" [ Operator ] []
      person "P02" "Tomasz Wilk" [ Operator ] [ d 5; d 6 ]
      person "P03" "Grace Lindqvist" [ Supervisor; Operator ] []
      person "P04" "Dev Patel" [ Cleaner ] [ d 4 ]
      person "P05" "Lena Brandt" [ Cleaner ] []
      person "P06" "Sam Rourke" [ QA ] []
      person "P07" "Ines Duarte" [ Operator ] []
      person "P08" "Kwame Mensah" [ Operator; Supervisor ] [ d 3 ]
      person "P09" "Yuki Tanaka" [ Cleaner ] []
      person "P10" "Omar Haddad" [ Supervisor ] [] ]

let findPerson id = people |> List.tryFind (fun p -> p.Id = id)
let personName id = findPerson id |> Option.map (fun p -> p.Name) |> Option.defaultValue id

// ---------------------------------------------------------------- equipment

let private eq id typ name fixd usage servicedDaysAgo interval cleaning =
    { Id = id
      Type = typ
      Name = name
      Fixed = fixd
      Usage = usage
      LastServiced = today.AddDays(-servicedDaysAgo)
      ServiceIntervalDays = interval
      Cleaning = cleaning }

/// Human-readable names of equipment types
let typeNames =
    Map.ofList
        [ "GRANULATOR-HS", "High-shear granulator"
          "DRYER-FB", "Fluid-bed dryer"
          "BLENDER-BIN", "Bin blender"
          "PRESS-ROTARY", "Rotary tablet press"
          "KILN", "Laboratory kiln"
          "OVEN", "Drying oven"
          "COATER", "Coating pan"
          "ENCAPSULATOR", "Capsule filler"
          "MIX-VESSEL", "Mixing vessel"
          "BAL-PLATFORM", "Platform balance"
          "BAL-PRECISION", "Precision balance"
          "VESSEL-5L", "5 L vessel with stirrer"
          "MILL-CONICAL", "Conical screen mill"
          "MOISTURE", "Moisture analyser"
          "HARDNESS", "Hardness / thickness tester"
          "DRILL", "Bench drill"
          "TOOLING-9R", "9 mm round NC tooling set"
          "SCREEN-1.0", "1.0 mm mill screen"
          "BIN-50L", "50 L IBC bin"
          "FBD-BAG-30", "30 L dryer filter bag"
          "DRILL-BIT-6", "6 mm drill bit" ]

let typeName t = typeNames |> Map.tryFind t |> Option.defaultValue t

let equipment =
    [ // ---- fixed, provided by rooms
      eq "KLN-01" "KILN" "Muffle kiln 1200 °C" true RnDOnly 100 365 InPlace
      eq "HSG-R1" "GRANULATOR-HS" "Mini high-shear granulator, 4 L" true RnDOnly 50 180 InPlace
      eq "HSG-03" "GRANULATOR-HS" "High-shear granulator, 25 L" true ProductionOnly 60 180 InPlace
      eq "FBD-03" "DRYER-FB" "Fluid-bed dryer, 30 L" true ProductionOnly 30 180 InPlace
      eq "BLD-04" "BLENDER-BIN" "Bin blender" true ProductionOnly 70 180 InPlace
      eq "TPR-03" "PRESS-ROTARY" "Rotary tablet press, 16 station" true ProductionOnly 20 90 InPlace
      eq "PAN-01" "COATER" "Perforated coating pan" true ProductionOnly 40 180 InPlace
      eq "CAP-01" "ENCAPSULATOR" "Semi-automatic capsule filler" true ProductionOnly 15 180 InPlace
      eq "MXV-01" "MIX-VESSEL" "Jacketed mixing vessel, 200 L" true ProductionOnly 90 365 InPlace
      eq "HSG-01" "GRANULATOR-HS" "High-shear granulator, 25 L" true ProductionOnly 40 180 InPlace
      eq "FBD-01" "DRYER-FB" "Fluid-bed dryer, 30 L" true ProductionOnly 170 180 InPlace
      eq "BLD-03" "BLENDER-BIN" "Bin blender" true ProductionOnly 25 180 InPlace
      eq "TPR-01" "PRESS-ROTARY" "Rotary tablet press, 16 station" true ProductionOnly 12 90 InPlace
      eq "HSG-08" "GRANULATOR-HS" "High-shear granulator, 25 L" true RnDAndProduction 10 180 InPlace
      eq "FBD-08" "DRYER-FB" "Fluid-bed dryer, 30 L" true RnDAndProduction 10 180 InPlace
      eq "BLD-08" "BLENDER-BIN" "Bin blender" true RnDAndProduction 10 180 InPlace
      eq "HSG-09" "GRANULATOR-HS" "High-shear granulator, 25 L" true RnDAndProduction 30 180 InPlace
      eq "FBD-09" "DRYER-FB" "Fluid-bed dryer, 30 L" true RnDAndProduction 30 180 InPlace
      eq "BLD-09" "BLENDER-BIN" "Bin blender" true RnDAndProduction 30 180 InPlace
      eq "TPR-09" "PRESS-ROTARY" "Rotary tablet press, 10 station" true RnDAndProduction 95 90 InPlace // overdue
      eq "KLN-02" "KILN" "Tunnel kiln" true RnDAndProduction 20 365 InPlace
      eq "OVN-01" "OVEN" "Tray drying oven" true RnDAndProduction 20 365 InPlace
      // ---- movable pool
      eq "BAL-P-03" "BAL-PLATFORM" "Platform balance, 32 kg × 1 g" false RnDAndProduction 150 365 InPlace
      eq "BAL-P-05" "BAL-PLATFORM" "Platform balance, 32 kg × 1 g" false RnDAndProduction 40 365 InPlace
      eq "BAL-P-06" "BAL-PLATFORM" "Platform balance, 15 kg × 0.5 g" false RnDOnly 40 365 InPlace
      eq "BAL-A-07" "BAL-PRECISION" "Precision balance, 2.2 kg × 0.01 g" false RnDAndProduction 80 365 InPlace
      eq "BAL-A-08" "BAL-PRECISION" "Precision balance, 2.2 kg × 0.01 g" false RnDAndProduction 300 365 InPlace
      eq "BAL-A-11" "BAL-PRECISION" "Analytical balance, 220 g × 0.1 mg" false RnDOnly 30 365 InPlace
      eq "SSV-04" "VESSEL-5L" "Stainless vessel 5 L, overhead stirrer" false RnDAndProduction 60 365 WashBay
      eq "SSV-05" "VESSEL-5L" "Stainless vessel 5 L, overhead stirrer" false RnDAndProduction 200 365 WashBay
      eq "MIL-02" "MILL-CONICAL" "Conical screen mill" false RnDAndProduction 90 180 WashBay
      eq "MIL-03" "MILL-CONICAL" "Conical screen mill" false RnDAndProduction 177 180 WashBay // due in 3 days
      eq "MA-01" "MOISTURE" "Halogen moisture analyser" false RnDAndProduction 200 365 InPlace
      eq "MA-02" "MOISTURE" "Halogen moisture analyser" false RnDAndProduction 20 365 InPlace
      eq "HRD-02" "HARDNESS" "Tablet hardness & thickness tester" false RnDAndProduction 300 365 InPlace
      eq "HRD-04" "HARDNESS" "Tablet hardness & thickness tester" false RnDAndProduction 100 365 InPlace
      eq "DRL-01" "DRILL" "Bench pillar drill" false RnDOnly 50 365 InPlace
      // ---- secondary items (movable)
      eq "TL-09R-A" "TOOLING-9R" "9 mm round NC tooling, 16 stations" false ProductionOnly 30 180 WashBay
      eq "TL-09R-B" "TOOLING-9R" "9 mm round NC tooling, 16 stations" false RnDAndProduction 160 180 WashBay
      eq "SCR-10-1" "SCREEN-1.0" "1.0 mm rasp screen" false RnDAndProduction 60 365 WashBay
      eq "SCR-10-2" "SCREEN-1.0" "1.0 mm rasp screen" false RnDAndProduction 300 365 WashBay
      eq "BIN-50-07" "BIN-50L" "50 L IBC bin" false RnDAndProduction 100 365 WashBay
      eq "BIN-50-08" "BIN-50L" "50 L IBC bin" false RnDAndProduction 100 365 WashBay
      eq "BIN-50-09" "BIN-50L" "50 L IBC bin" false RnDAndProduction 400 365 WashBay // overdue inspection
      eq "BAG-30-1" "FBD-BAG-30" "Filter bag, 30 L, PET" false RnDAndProduction 20 90 WashBay
      eq "BAG-30-2" "FBD-BAG-30" "Filter bag, 30 L, PET" false RnDAndProduction 60 90 WashBay
      eq "DB-6-01" "DRILL-BIT-6" "6 mm HSS drill bit" false RnDOnly 10 365 InPlace ]

let findEquipment id = equipment |> List.tryFind (fun e -> e.Id = id)

let serviceDue (e: Equipment) = e.LastServiced.AddDays e.ServiceIntervalDays

// ---------------------------------------------------------------- rooms

let private room id name usage fixd =
    { Id = id
      Name = name
      Usage = usage
      FixedEquipment = fixd }

let rooms =
    [ room "LAB-01" "R&D lab 1 (kiln)" RnDOnly [ "KLN-01" ]
      room "LAB-02" "R&D lab 2 (mini granulation)" RnDOnly [ "HSG-R1" ]
      room "LAB-03" "Processing suite 3 (solid dose)" ProductionOnly [ "HSG-03"; "FBD-03"; "BLD-04"; "TPR-03" ]
      room "LAB-04" "Coating suite" ProductionOnly [ "PAN-01" ]
      room "LAB-05" "Encapsulation suite" ProductionOnly [ "CAP-01" ]
      room "LAB-06" "Liquids suite" ProductionOnly [ "MXV-01" ]
      room "LAB-07" "Processing suite 7 (solid dose)" ProductionOnly [ "HSG-01"; "FBD-01"; "BLD-03"; "TPR-01" ]
      room "LAB-08" "Pilot suite 8 (granulation only)" RnDAndProduction [ "HSG-08"; "FBD-08"; "BLD-08" ]
      room "LAB-09" "Pilot suite 9 (solid dose)" RnDAndProduction [ "HSG-09"; "FBD-09"; "BLD-09"; "TPR-09" ]
      room "LAB-10" "Thermal processing room" RnDAndProduction [ "KLN-02"; "OVN-01" ] ]

let findRoom id = rooms |> List.tryFind (fun r -> r.Id = id)

/// Room an item of fixed equipment lives in
let roomOf (equipmentId: string) =
    rooms |> List.tryFind (fun r -> List.contains equipmentId r.FixedEquipment)

// ---------------------------------------------------------------- telemetry signals, by device type

let private sg signal label unit decimals profile =
    { Signal = signal
      Label = label
      Unit = unit
      Decimals = decimals
      Profile = profile }

let signalsByType =
    Map.ofList
        [ "ROOM", [ sg "temp" "Room temperature" "°C" 1 Steady; sg "rh" "Relative humidity" "%RH" 0 Steady; sg "dp" "Differential pressure" "Pa" 1 Steady ]
          "BAL-PLATFORM", [ sg "net" "Net weight" "kg" 3 Pour ]
          "BAL-PRECISION", [ sg "net" "Net weight" "g" 2 Pour ]
          "GRANULATOR-HS",
          [ sg "impeller" "Impeller speed" "rpm" 0 Steady
            sg "chopper" "Chopper speed" "rpm" 0 Steady
            sg "timer" "Mix time" "s" 0 Steady
            sg "binder" "Binder added (load cell)" "kg" 3 Pour
            sg "power" "Impeller power" "kW" 2 Steady ]
          "DRYER-FB", [ sg "inlet" "Inlet air temperature" "°C" 1 Steady; sg "outlet" "Product temperature" "°C" 1 Steady ]
          "MOISTURE", [ sg "lod" "Loss on drying" "%" 2 Steady ]
          "VESSEL-5L", [ sg "timer" "Stir time" "min" 0 Steady ]
          "BLENDER-BIN", [ sg "speed" "Blender speed" "rpm" 1 Steady; sg "timer" "Blend time" "s" 0 Steady ]
          "PRESS-ROTARY", [ sg "force" "Main compression force" "kN" 1 Steady; sg "count" "Tablet counter" "tablets" 0 Steady ]
          "HARDNESS", [ sg "hardness" "Mean hardness (n=10)" "N" 0 Steady; sg "thickness" "Mean thickness (n=10)" "mm" 2 Steady ]
          "KILN", [ sg "temp" "Chamber temperature" "°C" 0 Steady ]
          "OVEN", [ sg "temp" "Chamber temperature" "°C" 1 Steady ] ]

/// Resolve "<device>.<signal>" to a channel. Devices are equipment items or rooms.
let findChannel (channelId: string) =
    match channelId.Split '.' with
    | [| device; signal |] ->
        let typ =
            match findEquipment device, findRoom device with
            | Some e, _ -> Some e.Type
            | None, Some _ -> Some "ROOM"
            | _ -> None
        typ
        |> Option.bind (fun t -> Map.tryFind t signalsByType)
        |> Option.bind (List.tryFind (fun s -> s.Signal = signal))
        |> Option.map (fun s ->
            { Id = channelId
              Device = device
              Label = s.Label
              Unit = s.Unit
              Decimals = s.Decimals
              Profile = s.Profile })
    | _ -> None

/// Every device that publishes telemetry
let telemetryDevices =
    (rooms |> List.map (fun r -> r.Id))
    @ (equipment |> List.filter (fun e -> signalsByType.ContainsKey e.Type) |> List.map (fun e -> e.Id))

// ---------------------------------------------------------------- material lots

let private lot no material expiryDays status =
    { LotNo = no
      Material = material
      Expiry = today.AddDays expiryDays
      Status = status }

let lots =
    [ lot "VLZ-24-0113" "API-VLZ" 400 Released
      lot "VLZ-24-0121" "API-VLZ" 420 Quarantine
      lot "MCC-8841" "EXC-MCC" 600 Released
      lot "MCC-8790" "EXC-MCC" -5 Released // expired
      lot "LAC-3302" "EXC-LAC" 380 Released
      lot "CCS-1170" "EXC-CCS" 500 Released
      lot "CCS-1162" "EXC-CCS" 300 Rejected
      lot "PVP-0455" "EXC-PVP" 250 Released
      lot "SIO-2209" "EXC-SIO" 700 Released
      lot "MGS-6610" "EXC-MGS" 320 Released
      lot "MGS-6598" "EXC-MGS" 90 Quarantine
      lot "PW-261128" "EXC-PW" 1 Released ]

let lotsFor material = lots |> List.filter (fun l -> l.Material = material)
let findLot no = lots |> List.tryFind (fun l -> l.LotNo = no)
