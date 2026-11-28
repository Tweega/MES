/// The (entirely fictitious) master recipe for Veltrazine 50 mg tablets.
/// Veltrazine hydrochloride is an imaginary active ingredient; the excipients
/// are ordinary tableting excipients, used here only to give the steps realistic shape.
///
/// The recipe names equipment by SLOT (e.g. "press") and TYPE (e.g. "PRESS-ROTARY").
/// A booking allocates a specific item to each slot; the forms then use that item.
module Mes.Recipe

open Mes.Domain

let batchSizeTablets = 20_000

/// Quantity per batch, in kg, of an ingredient given mg per tablet
let kgPerBatch (mg: decimal) = mg * decimal batchSizeTablets / 1_000_000M

// ---------------------------------------------------------------- equipment requirements

let private req slot typ label parent =
    { Slot = slot
      Type = typ
      Label = label
      Parent = parent }

let requirements =
    [ // provided by the room (fixed)
      req "granulator" "GRANULATOR-HS" "High-shear granulator" None
      req "dryer" "DRYER-FB" "Fluid-bed dryer" None
      req "dryer-bag" "FBD-BAG-30" "Filter bag for the dryer" (Some "dryer")
      req "blender" "BLENDER-BIN" "Bin blender" None
      req "bin" "BIN-50L" "IBC bin for the blender" (Some "blender")
      req "press" "PRESS-ROTARY" "Rotary tablet press" None
      req "tooling" "TOOLING-9R" "9 mm round NC tooling for the press" (Some "press")
      // movable pool
      req "vessel" "VESSEL-5L" "Binder vessel with stirrer" None
      req "mill" "MILL-CONICAL" "Conical mill" None
      req "screen" "SCREEN-1.0" "1.0 mm screen for the mill" (Some "mill")
      req "platform-balance" "BAL-PLATFORM" "Platform balance (kg)" None
      req "precision-balance" "BAL-PRECISION" "Precision balance (g)" None
      req "moisture" "MOISTURE" "Moisture analyser" None
      req "hardness" "HARDNESS" "Hardness / thickness tester" None ]

let staffing =
    [ { Role = Operator; Count = 2 }
      { Role = Supervisor; Count = 1 }
      { Role = Cleaner; Count = 1 } ]

/// Slots whose items need a spot check / cleaning / verification (secondary items included)
let slots = requirements |> List.map (fun r -> r.Slot)

let private at slot signal = { Slot = slot; Signal = signal }
let private room signal = at roomSlot signal

// ---------------------------------------------------------------- formula

let private ing code name fn mg tol balance unit =
    { Code = code
      Name = name
      Function = fn
      MgPerTablet = mg
      TolerancePct = tol
      BalanceSlot = balance
      Unit = unit }

let ingredients =
    [ ing "API-VLZ" "Veltrazine hydrochloride" "Active ingredient" 50M 0.5M "platform-balance" "kg"
      ing "EXC-MCC" "Microcrystalline cellulose PH-101" "Filler / binder" 120M 1.0M "platform-balance" "kg"
      ing "EXC-LAC" "Lactose monohydrate 200 mesh" "Filler" 60M 1.0M "platform-balance" "kg"
      ing "EXC-CCS" "Croscarmellose sodium" "Disintegrant" 8M 1.0M "precision-balance" "g"
      ing "EXC-PVP" "Povidone K30" "Binder (in solution)" 8M 1.0M "precision-balance" "g"
      ing "EXC-SIO" "Colloidal silicon dioxide" "Glidant" 1M 2.0M "precision-balance" "g"
      ing "EXC-MGS" "Magnesium stearate (vegetable)" "Lubricant" 3M 2.0M "precision-balance" "g" ]

let targetQty (i: Ingredient) =
    let kg = kgPerBatch i.MgPerTablet
    if i.Unit = "g" then kg * 1000M else kg

let tabletMassMg = ingredients |> List.sumBy (fun i -> i.MgPerTablet) // 250 mg
let batchMassKg = kgPerBatch tabletMassMg // 5.000 kg

let purifiedWaterKg = 1.440M
let binderSolutionKg = purifiedWaterKg + kgPerBatch 8M // 1.600 kg

let cleaning =
    { ProductContact =
        [ "Remove product residue (dry brush / vacuum)"
          "Wash with 1% alkaline detergent solution"
          "Rinse with potable water, final rinse with purified water"
          "Wipe with 70% isopropyl alcohol and allow to air dry" ]
      Surfaces =
        [ "Wipe walls, benches and door handles with neutral detergent"
          "Disinfect with 70% IPA (Mon–Thu) or sporicidal agent (Fri)"
          "Mop floor with detergent, then disinfectant" ] }

let balanceCheckTolerancePct = 0.1M

// ---------------------------------------------------------------- step helpers

let private performedBy roles = { Label = "Performed by"; Roles = roles }
let private checkedBy roles = { Label = "Checked by"; Roles = roles }
let private verifiedBy = { Label = "Verified by (second person)"; Roles = [ Operator; Supervisor ] }
let private operator = performedBy [ Operator ]

let private step id title scope instructions fields signatures =
    { Id = id
      Title = title
      Scope = scope
      Instructions = instructions
      Fields = fields
      Signatures = signatures }

// ---------------------------------------------------------------- run-start steps

let roomReadiness =
    step "R01" "Room readiness & clean" RunStart
        [ "Confirm the room status board shows the room booked for this run."
          "Clean all room surfaces using the regime below. Record environmental conditions once cleaning is complete." ]
        [ yield Note "Surface cleaning regime:"
          for i, s in List.indexed cleaning.Surfaces do
              yield Affirm($"surf{i}", s)
          yield Affirm("waste", "All waste and previous-product materials removed from the room")
          yield Affirm("docs", "No documents, labels or materials from any other product remain in the room")
          yield Reading("temp", "Room temperature", room "temp", Range(18M, 25M))
          yield Reading("rh", "Relative humidity", room "rh", Range(30M, 60M))
          yield Reading("dp", "Differential pressure", room "dp", AtLeast 10M) ]
        [ performedBy [ Cleaner ]; checkedBy [ Supervisor ] ]

let equipmentVerification =
    step "R02" "Equipment verification" RunStart
        [ "For every item booked for this run, the system checks the service date and whether it is approved for production use."
          "Visually confirm each item is present, labelled CLEAN, and that secondary items are fitted to their parent equipment." ]
        [ for s in slots -> EquipmentCheck s ]
        [ performedBy [ Operator ]; checkedBy [ Supervisor ] ]

let balanceChecks =
    step "R03" "Balance spot checks" RunStart
        [ "Place each reference weight on the centre of the pan and capture the reading once stable."
          $"Acceptance: reading within ±%g{balanceCheckTolerancePct}%% of the nominal reference mass (recipe threshold)." ]
        [ Entry("wset", "Reference weight set ID (calibration certificate in date)")
          Note "Platform balance"
          Reading("p5", "5 kg reference", at "platform-balance" "net", Target(5M, balanceCheckTolerancePct))
          Reading("p20", "20 kg reference", at "platform-balance" "net", Target(20M, balanceCheckTolerancePct))
          Note "Precision balance"
          Reading("a20", "20 g reference", at "precision-balance" "net", Target(20M, balanceCheckTolerancePct))
          Reading("a200", "200 g reference", at "precision-balance" "net", Target(200M, balanceCheckTolerancePct))
          Affirm("level", "Both balances are level (bubble centred)") ]
        [ operator; verifiedBy ]

// ---------------------------------------------------------------- per-batch steps

let lineClearance =
    step "B01" "Line clearance" PerBatch
        [ "Clean every item of equipment and every surface before the batch starts."
          "Items marked WASH BAY must be taken to the wash bay and returned with a CLEAN label." ]
        [ yield Note("Product-contact cleaning regime: " + String.concat " → " cleaning.ProductContact)
          for s in slots do
              yield CleanCheck s
          yield Affirm("surfaces", "Benches, walls and floor cleaned and disinfected")
          yield Affirm("prev", "No material, labels or records from the previous batch remain")
          yield Affirm("status", "Room status board updated to show this batch number") ]
        [ performedBy [ Cleaner ]; checkedBy [ Operator; Supervisor ] ]

let dispense (n: int) (i: Ingredient) =
    let target = targetQty i
    step $"B02.{n}" $"Dispense {i.Name}" PerBatch
        [ $"Select a released, in-date lot of {i.Code} and scan the container label."
          "Tare a clean, labelled container on the balance, then dispense the target quantity."
          "The weighing and the material identity must be verified by a second person." ]
        [ Note $"{i.Function} — {i.MgPerTablet} mg/tablet × {batchSizeTablets:N0} tablets"
          LotSelect("lot", i.Code)
          Reading("net", $"Net weight of {i.Code}", at i.BalanceSlot "net", Target(target, i.TolerancePct))
          Affirm("label", "Container labelled with material, lot, net weight, batch number and date") ]
        [ { Label = "Dispensed by"; Roles = [ Operator ] }; verifiedBy ]

let binderPrep =
    step "B03" "Prepare binder solution" PerBatch
        [ "Weigh purified water into the binder vessel."
          "Add the dispensed povidone K30 slowly with stirring; stir until fully dissolved (clear solution, no lumps)." ]
        [ LotSelect("water", "EXC-PW")
          Reading("water", "Purified water", at "platform-balance" "net", Target(purifiedWaterKg, 2M))
          Affirm("pvp", "Entire dispensed quantity of povidone K30 added (container empty)")
          Reading("stir", "Stir time", at "vessel" "timer", Range(15M, 30M))
          Affirm("clear", "Solution is clear and free of lumps") ]
        [ operator; verifiedBy ]

let dryMix =
    step "B04" "Dry mix" PerBatch
        [ "Charge Veltrazine HCl, MCC, lactose and croscarmellose sodium into the granulator. Close the lid."
          "Mix with impeller at 250 rpm, chopper off, for 3 minutes." ]
        [ Affirm("charged", "API, MCC, lactose and croscarmellose charged; all containers empty")
          Reading("imp", "Impeller speed", at "granulator" "impeller", Range(240M, 260M))
          Reading("time", "Dry mix time", at "granulator" "timer", Range(175M, 185M)) ]
        [ operator ]

let wetGranulation =
    step "B05" "Wet granulation" PerBatch
        [ "With impeller at 250 rpm and chopper at 1500 rpm, add the binder solution over 2 minutes."
          "Wet-mass for a further 60 s. Record impeller power at end-point." ]
        [ Reading("binder", "Binder solution added", at "granulator" "binder", Target(binderSolutionKg, 2M))
          Reading("chop", "Chopper speed", at "granulator" "chopper", Range(1400M, 1600M))
          Reading("power", "Impeller power at end-point", at "granulator" "power", Range(4.2M, 5.0M))
          Affirm("snow", "Granules pass the 'snowball' squeeze test (hold shape, break cleanly)") ]
        [ operator; verifiedBy ]

let drying =
    step "B06" "Fluid-bed drying" PerBatch
        [ "Fit the booked filter bag. Transfer wet granules to the dryer. Dry with inlet air at 60 °C."
          "Stop when product temperature reaches 40 °C; test loss on drying on a 5 g sample." ]
        [ Reading("inlet", "Inlet air temperature", at "dryer" "inlet", Range(55M, 65M))
          Reading("outlet", "Product temperature at end", at "dryer" "outlet", Range(38M, 45M))
          Reading("lod", "Loss on drying", at "moisture" "lod", Range(1.0M, 2.0M))
          Affirm("bag", "Filter bag intact; no granule loss to exhaust") ]
        [ operator ]

let milling =
    step "B07" "Dry milling" PerBatch
        [ "Fit the booked 1.0 mm screen to the mill. Check screen integrity BEFORE milling."
          "Mill the dried granules into the booked IBC bin. Check screen integrity AFTER milling and weigh the milled granules." ]
        [ Affirm("pre", "Screen intact before milling (no tears, no missing mesh)")
          Affirm("post", "Screen intact after milling")
          Reading("gran", "Milled granule weight (bin net)", at "platform-balance" "net", Range(4.75M, 4.95M)) ]
        [ operator; verifiedBy ]

let finalBlend =
    step "B08" "Final blend & lubrication" PerBatch
        [ "Add colloidal silicon dioxide to the bin; blend 5 min at 12 rpm."
          "Add magnesium stearate (passed through 500 µm sieve); blend 3 min at 12 rpm. Do not over-blend." ]
        [ Affirm("sio", "Colloidal silicon dioxide added; container empty")
          Affirm("mgs", "Magnesium stearate sieved and added; container empty")
          Reading("speed", "Blender speed", at "blender" "speed", Range(11M, 13M))
          Reading("lube", "Lubrication blend time", at "blender" "timer", Range(170M, 190M)) ]
        [ operator ]

let compression =
    step "B09" "Compression" PerBatch
        [ "Confirm the booked 9 mm tooling is fitted to the press. Set up for 250 mg tablets."
          "Take 10 tablets at start-up and test: weight of 10, hardness, thickness." ]
        [ Affirm("tool", "Tooling fitted, punch tips inspected, no damage")
          Reading("w10", "Weight of 10 tablets", at "precision-balance" "net", Target(2.5M, 5M))
          Reading("hard", "Mean hardness", at "hardness" "hardness", Range(60M, 100M))
          Reading("thick", "Mean thickness", at "hardness" "thickness", Range(3.8M, 4.2M))
          Reading("force", "Main compression force", at "press" "force", Range(8M, 14M)) ]
        [ operator; verifiedBy ]

let reconciliation =
    step "B10" "Yield & reconciliation" PerBatch
        [ "Weigh all compressed tablets (bulk container net). Record the press counter."
          $"Theoretical yield {batchMassKg} kg / {batchSizeTablets:N0} tablets. Acceptance 95.0 – 100.5 %%." ]
        [ Reading("bulk", "Net weight of compressed tablets", at "platform-balance" "net", Range(4.75M, 5.025M))
          Reading("count", "Press counter", at "press" "count", Range(19000M, 20100M))
          Affirm("rej", "Rejected tablets and sampling counted and bagged for destruction")
          Affirm("labelled", "Bulk container labelled QUARANTINE with product, batch, net weight") ]
        [ operator; checkedBy [ Supervisor ] ]

// ---------------------------------------------------------------- run-end steps

let cleanDown =
    step "R90" "End-of-run clean down" RunEnd
        [ "After the final batch, perform a full clean of all equipment and the room."
          "Remove movable equipment to the wash bay; return tooling and screens to the tooling store." ]
        [ yield! cleaning.ProductContact |> List.mapi (fun i s -> Affirm($"pc{i}", s))
          yield! cleaning.Surfaces |> List.mapi (fun i s -> Affirm($"sf{i}", s))
          yield Affirm("tooling", "Tooling and mill screen returned to the tooling store")
          yield Affirm("board", "Room status board set to CLEAN – AVAILABLE") ]
        [ performedBy [ Cleaner ]; checkedBy [ Supervisor ] ]

let recipe =
    { Code = "VLZ-050-TAB"
      Name = "Veltrazine 50 mg tablets"
      Version = "1.1 (fictitious)"
      Description =
        "Immediate-release 250 mg uncoated tablet containing 50 mg Veltrazine HCl, made by high-shear wet granulation, fluid-bed drying, milling, blending and compression."
      Purposes = [ Production; RnD ]
      TabletMassMg = tabletMassMg
      BatchSizeTablets = batchSizeTablets
      BatchesPerDay = 2
      Ingredients = ingredients
      Requirements = requirements
      Staffing = staffing
      BalanceCheckTolerancePct = balanceCheckTolerancePct
      Cleaning = cleaning
      Steps =
        [ roomReadiness; equipmentVerification; balanceChecks; lineClearance ]
        @ (ingredients |> List.mapi (fun n i -> dispense (n + 1) i))
        @ [ binderPrep
            dryMix
            wetGranulation
            drying
            milling
            finalBlend
            compression
            reconciliation
            cleanDown ] }

let recipes = [ recipe ]
let findRecipe code = recipes |> List.tryFind (fun r -> r.Code = code)

/// Days a booking needs for n batches
let daysFor (r: Recipe) batches = (batches + r.BatchesPerDay - 1) / r.BatchesPerDay
