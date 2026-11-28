# MES simulation — phase 1

A Falco (F#) web app that simulates electronic batch-record forms for a **fictitious** product,
*Veltrazine 50 mg tablets*. Veltrazine does not exist; the recipe is invented to exercise the system.

## Run

```powershell
cd src/App
$env:ASPNETCORE_URLS = "http://localhost:5077"
dotnet run
```

Open http://localhost:5077. Demo passkeys are listed on **Simulator** (`/sim`).

## Deviations (out-of-spec readings)

An out-of-specification reading is rejected unless it is recorded **under a deviation**:

1. **Raise:** in the reading widget, tick "Record this value under a deviation", describe what happened and choose the
   immediate action. The step's signatories sign it as normal; the value is tagged with the deviation id (`DEV-0001`).
2. **Hold:** the run is held, and nothing more can be recorded until the deviation is assessed.
3. **Assess:** a supervisor **who did not sign the step** sets the severity (minor / major / critical) and decides:
   - *Continue at risk*: keep the value and carry on, or
   - *Repeat the step*: the step record is voided (kept, greyed out, for audit) and the step is performed again with fresh
     readings.

   A critical deviation cannot continue at risk.
4. **Close:** QA records the root-cause category, investigation, corrective/preventive action (CAPA) and product impact.

The batch record shows **NOT RELEASABLE** while any of its deviations is open. The header shows the number of open
deviations, and `/deviations` lists them all.

## Saved state and factory reset

Bookings, runs and signed step records are saved to `src/App/data/mes-state.json` after every change. To use a different
file, set the config key `Mes:DataFile` (or the environment variable `Mes__DataFile`).

- The file is written to a temp file first and then swapped in, so a crash mid-write can't leave it half-written.
- If a save fails (disk full, file locked), the change is undone in memory and the user sees an error. Nothing appears
  done that wasn't saved.
- If the file can't be read at start-up, it is renamed to `mes-state.json.unreadable-<time>` (never overwritten) and the
  app starts from the seed data.
- Runs store only the recipe code. The recipe itself always comes from `Recipe.fs`.
- **Factory reset** (bottom of the Simulator page) discards all bookings, runs and records, restores the seed bookings and
  overwrites the file. It asks for confirmation first.

The Simulator page also shows the file path, when it was last saved, and what happened at start-up.

## Booking

A production run starts from a **booking**. A booking reserves a room, specific equipment items and a team for a date range
(2 batches per day). The recipe asks for equipment by *slot* and *type* (e.g. `press` → rotary tablet press, `tooling` →
9 mm tooling for the press). The booking puts an actual item in each slot, and the run's forms then use those items.

- **Rooms** (10): each has a usage class (R&D / production / both) and fixed equipment. A room is offered only if it is free
  and its fixed equipment covers every requirement the room has to provide, in a usable state.
- **Equipment**: must suit the purpose (R&D-only kit cannot be used for production), stay in service until the booking *ends*,
  and be free. Secondary items (tooling, screens, bins, filter bags) are reserved with their parent.
- **People**: must hold the role, not be on leave, and not be booked elsewhere. One person fills one role per booking.
- A supervisor signs the reservation with their passkey. Availability is checked again under a lock at the moment of reserving.
- Only staff booked on a run can sign its forms.

The seed data includes a day when all ten rooms are booked, an overdue tablet press, a mill whose service falls due in three
days, and staff leave, so the planner has something to explain.

## The recipe (VLZ-050-TAB)

250 mg tablet, 20,000 tablets (5.000 kg) per batch, made by high-shear wet granulation.

| Material | mg/tab | Per batch | Tolerance | Balance |
|---|---|---|---|---|
| Veltrazine HCl (API) | 50 | 1.000 kg | ±0.5% | BAL-P-03 |
| Microcrystalline cellulose | 120 | 2.400 kg | ±1% | BAL-P-03 |
| Lactose monohydrate | 60 | 1.200 kg | ±1% | BAL-P-03 |
| Croscarmellose sodium | 8 | 160 g | ±1% | BAL-A-07 |
| Povidone K30 | 8 | 160 g | ±1% | BAL-A-07 |
| Colloidal silicon dioxide | 1 | 20 g | ±2% | BAL-A-07 |
| Magnesium stearate | 3 | 60 g | ±2% | BAL-A-07 |
| Purified water (removed) | — | 1.440 kg | ±2% | BAL-P-03 |

Steps, in order:

- **Run start:** R01 room readiness & clean · R02 equipment verification (service dates, R&D/production use) · R03 balance spot checks (±0.1%, recipe threshold)
- **Every batch:** B01 line clearance · B02.1–B02.7 dispense each ingredient · B03 binder solution · B04 dry mix · B05 wet granulation · B06 fluid-bed drying · B07 milling (screen integrity) · B08 final blend · B09 compression (in-process checks) · B10 yield & reconciliation
- **Run end:** R90 clean down

## Code layout (`src/App`)

| File | Purpose |
|---|---|
| `Domain.fs` | Types: people/roles, equipment, lots, telemetry channels, recipe and form fields, run records |
| `Data.fs` | Seed data: people (hashed passkeys), equipment, rooms, channels, material lots |
| `Recipe.fs` | The master recipe. Each step is data: fields + required signatures |
| `Telemetry.fs` | Simulated devices (balances pour and settle; sensors fluctuate); offline switch |
| `Store.fs` | Bookings (seeded) and runs; JSON persistence with rollback; factory reset; step order; resolving slots to booked items |
| `Validation.fs` | Server-side checks: limits, manual-entry reasons, lot status/expiry/scan, passkeys, roles, booked signers |
| `Planning.fs` | Availability of rooms, equipment and people, with reasons; auto-allocation; reservation under a lock |
| `Ui.fs` | Falco.Markup views; one generic form renderer drives every step |
| `BookingUi.fs` | Room calendar, bookings list and detail, booking planner, resources page |
| `DeviationUi.fs` | Deviation list; detail page with supervisor assessment and QA closure forms |
| `wwwroot/app.js` | Live reading widget (poll, capture when stable, manual fallback); planner auto-refresh |

Form fields are one of: `Note`, `Affirm`, `Reading`, `Entry`, `LotSelect`, `EquipmentCheck`, `CleanCheck`. Adding a step means adding data to `Recipe.fs`, not writing a new form.
