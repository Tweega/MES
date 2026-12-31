# Handover: MES simulation (Falco / F#)

For a Claude Code session picking up this repo. Read this first, then `README.md`, which describes features from the
user's point of view. This file covers what you need to change the code safely.

## What this is

A server-rendered web app that simulates a pharmaceutical **Manufacturing Execution System**: electronic batch-record
forms for one **fictitious** product, *Veltrazine 50 mg tablets*. Veltrazine is invented; keep it that way and don't
swap in real drug names or real organisations.

Built so far, in this order (each was a user request):

1. **Recipe forms.** A master recipe defined as data. One generic form engine renders every step: tick-box
   affirmations, live telemetry readings with a manual-entry fallback, lot selection with barcode-scan matching,
   equipment service/usage checks, and cleaning checks. Steps are signed with passkeys (4 or 6 characters), with role
   checks and two-person verification.
2. **Booking.** Rooms (10), equipment (fixed in rooms, plus a movable pool with secondary items such as tooling, screens,
   bins and filter bags) and people are reserved for a date range. A production run can only start from a booking, and
   only the staff booked on it can sign.
3. **Persistence.** All state goes to a JSON file with atomic writes and rollback on failure. Factory reset is on the
   Simulator page.
4. **Deviations.** An out-of-spec reading can be recorded under a deviation: raised → run held → independent supervisor
   assessment (continue at risk / repeat step) → QA closure. The batch record is not releasable while deviations are open.

Git: all work is on `main` (run `git log --oneline` for the history), one commit per feature plus these notes. No
remote. The working tree was clean at handover.

## Stack and running it

- .NET 10, F#, **Falco 5.2** (`Falco.Markup` for HTML), **FSharp.SystemTextJson 1.4** for persistence. No database,
  no JS framework, no tests project.
- Run (PowerShell, from `src/App`):
  ```powershell
  $env:ASPNETCORE_URLS = "http://localhost:5077"; dotnet run
  ```
  - `WebApplication.Create()` is called without args, so **`--urls` is ignored**. Use the env var.
  - Port 5000 is taken by something else on the user's machine.
- A running server **locks `bin/Debug/net10.0/App.dll`**, so `dotnet build` fails with MSB3027 until you stop it.
  Background servers were started with `Start-Process dotnet bin\Debug\net10.0\App.dll ...` and stopped by PID.
- State file: `src/App/data/mes-state.json` (gitignored). Override with config `Mes:DataFile` / env `Mes__DataFile`.
  The server prints a `MES state: ...` line at start-up saying what it loaded.
- The server is **stopped** at handover. The state file still holds a test run (`RUN-B-1000`) with two deviations;
  Factory reset clears it.

## Code map (`src/App`, compile order matters in F#)

| File | Lines | What's in it |
|---|---|---|
| `Domain.fs` | 425 | All types. `Fmt` date helpers, `Role`, `Usage.allows`, `Limit` (bounds/within/describe), `Field` union, `Recipe`, `Booking`, `StepRecord` (+ `VoidInfo`), `Deviation` and its helper module. |
| `Data.fs` | 253 | Seed data: 10 people (passkeys hashed with SHA-256; clear text kept in `demoPasskeys` for the sim page only), equipment (with `Type`, `Fixed`, `Usage`, service dates relative to today), 10 rooms with fixed kit, telemetry signals **per equipment type** (`signalsByType`), `findChannel "DEVICE.signal"`, material lots (some quarantined, rejected or expired on purpose). |
| `Recipe.fs` | 298 | The master recipe. Equipment is asked for by **slot + type** (`requirements`); secondary items have `Parent`. Fields reference telemetry as `SignalRef { Slot; Signal }`, never by equipment id. `daysFor` = batches ÷ 2 per day. |
| `Telemetry.fs` | 94 | Simulator. A scenario key is `runId:stepKey:fieldId`. `Pour` profile ramps and settles (balances); `Steady` jitters. About 1 in 8 readings land out of spec on purpose. Has device offline switches, `forget prefix` and `resetAll`. |
| `Store.fs` | 410 | All mutable state: bookings, runs, deviations. JSON `Snapshot` (version 2), `transact` (lock + apply + save + **rollback on save failure**), `openStore`, `factoryReset`. Step sequencing (`sequence`, `recordFor` ignores voided records, `nextPending`), `complete` (creates deviations), `assess` (voids the record on RepeatStep), `close`, slot→item resolution (`equipmentIn`, `channelId`). |
| `Validation.fs` | 253 | Field validation, including the OOS → deviation draft path. `validateSignatures form eligible signoffs`, where `eligible: Person -> Role -> string option` (None = allowed, Some = reason). `bookedOn` is the run-signing rule. Assessment/closure validation lives here too. |
| `Planning.fs` | 209 | Availability with reasons (`Candidate<'T> = { Item; Problems }`) for rooms, equipment and people; `plan auto ...` (auto-allocation when `auto`, otherwise keeps what was requested); `problems`; `reserve` (re-checks inside `Store.transact`). |
| `Ui.fs` | 679 | Layout and nav, run page, step form (generic widgets), batch record, recipe page, simulator page (with factory reset). Shared helpers (`cls`, `txt`, `pill`, `signatureBlock`, `FormState`, URL helpers, `holdBanner`, `deviationTable`). |
| `BookingUi.fs` | 343 | Calendar (rooms × 14 days), bookings list and detail, planner form, resources page. |
| `DeviationUi.fs` | 183 | Deviation list; detail page with the assessment and closure forms. |
| `Program.fs` | 271 | Handlers and routes. Uses `ctx.Request.ReadFormAsync()` / `RouteValues` directly rather than Falco's request mappers. |
| `wwwroot/app.js` | 139 | Reading widget (poll `/api/telemetry/{channel}?s=scenario` every 500 ms, Capture when stable, manual entry, show deviation panel when OOS), planner auto-refresh (`data-autosubmit`), `form[data-confirm]`. |
| `wwwroot/app.css` | 200 | Plain CSS, no build step. |

### Routes

```
GET  /                          room calendar (?from=yyyy-MM-dd)
GET  /bookings  /bookings/{id}  POST /bookings/{id}/cancel  /bookings/{id}/start
GET  /bookings/new (?room=&start=)   POST /bookings/new (action=check|reserve)
GET  /resources  /recipe  /sim       POST /sim/toggle/{device}  /admin/factory-reset (confirm=yes)
GET  /run/{run}  /run/{run}/record  /run/{run}/step/{key}   POST /run/{run}/step/{key}
GET  /deviations  /deviations/{id}   POST /deviations/{id}/assess  /deviations/{id}/close
GET  /api/telemetry/{channel}?s=<scenario>[&reset=1]
```

A step key is `R01` for run-level steps and `B02.3@2` for step B02.3 of batch 2. A run id is `RUN-<bookingId>`.

## Rules the code enforces (don't weaken these without asking)

- Steps are done strictly in order. A completed step is read-only. A voided record stays in `Records` for audit.
- Every sign-off: the person holds an allowed role, the passkey hash matches, everyone on a step is a different person,
  and for run steps the signer is **booked on the run** (a booked supervisor who also holds Operator may verify).
- The server never echoes passkeys back into a page (`withoutPasskeys`), and they never go in a URL. The planner posts
  for exactly this reason, even for "check".
- Out-of-spec readings are rejected unless recorded under a deviation with a description and an immediate action.
- While any deviation on a run is `AwaitingAssessment`, nothing more can be recorded on that run.
- The assessor is a supervisor who did **not** sign the raising step. Critical + ContinueAtRisk is refused.
  RepeatStep voids the record, calls `Telemetry.forget`, and moves a Completed booking back to InProgress.
- QA closure needs the QA role. The batch record shows NOT RELEASABLE while any deviation is open.
- Bookings: room usage must match the purpose and the room must be free. Room-provided requirements need usable fixed
  kit. Equipment usage must match, the service must stay valid **through the booking's end date**, and the item must be
  free. People need the role, no leave and no clash. One person fills one role per booking.
- Every state change goes through `Store.transact`. If the save throws, memory is restored and the user sees
  "Nothing was recorded".

## Gotchas hit during development

- **F# interpolated strings:** format specifiers containing `-` or `:` (e.g. `{d:dd-MMM-yyyy}`) don't parse. Use the
  `Fmt.*` helpers. A nested `"..."` inside `$"..."` also fails; use `$"""..."""` or bind a `let` first.
- **List expressions:** mixing `for x in xs -> node` with other bare elements silently **drops** nodes (warning
  FS3221). Use `for x in xs do node`. Treat FS3221 / FS0020 warnings as bugs; the build is currently warning-free.
- **Record-label inference:** `Booking` and `Deviation` (and others) share field names like `Id` and `Status`, so F#
  picks the latest-declared type. Annotate lambda and function parameters when that bites (see `bookingList` in
  `BookingUi.fs`).
- **Persistence compatibility:** the serializer uses `WithSkippableOptionFields()`, so a new **option** field is
  backward compatible (it's absent in older files). A new non-option field breaks loading of existing files. Make it an
  option or bump `Snapshot.Version` with a migration. Runs store `RecipeCode` only; the recipe always comes from code.
- **`Falco.Markup`:** `Attr.createBool "checked"` etc. for boolean attributes, `Attr.create "data-x"` for anything not
  predefined, `Text.enc` for text (the `txt` helper). `Response.ofHtml` takes the root `XmlNode`.
- **Seed dates** are relative to `DateTime.Today` when the state file is first created, then fixed. After a few days the
  seed bookings are in the past; Factory reset regenerates them around today.
- **PowerShell test scripts:** variable names are case-insensitive, so a function parameter `$b` shadows `$B`.

## How things were verified

There are no automated tests. Each feature was checked by building warning-free and then driving the running server
over HTTP with PowerShell `Invoke-WebRequest`. The checks posted forms, asserted on redirects (`-MaximumRedirection 0`)
and on `class="err"` / `banner err` text, and restarted the server to check persistence.

The pages were first seen in a browser on 2026-12-31, as headless Edge screenshots for the flyer (`flyer/`,
`Falco-MES-flyer.pdf`), after a run had been driven over HTTP through batch 1, deviation included. That found three
faults, now fixed:
- B03 had two fields with the id `water` (the lot and the reading), so a browser posted both values under one name, and
  no run could get past B03. The lot field is now `lot`, as in the dispensing steps. Field ids must be unique within a
  step.
- The planner's room cards ran their lines together: `.planner label { display: block }` beat `.roomopt`'s grid.
- The run page's status pills stretched on steps whose names wrap.

The live reading widget was seen polling and settling ("stable · in spec"). Clicking through it (Capture, the manual
toggle, planner auto-refresh) in an interactive browser still hasn't been done.

Demo passkeys are listed on `/sim`. The useful ones: Amira P01 `4821` (Operator), Tomasz P02 `735190` (Operator),
Grace P03 `2468` (Supervisor+Operator), Dev P04 `1357` (Cleaner), Lena P05 `K7Q2` (Cleaner), Sam P06 `908172` (QA),
Kwame P08 `662607` (Operator+Supervisor), Omar P10 `1123` (Supervisor). Seed booking B-1000 (LAB-07, today) is ready
to start a run.

Seed scenarios built in on purpose:
- every room booked two days from now;
- TPR-09 (the LAB-09 press) overdue for service;
- MIL-03 service due in 3 days;
- BIN-50-09 overdue;
- R&D-only kit (BAL-P-06, BAL-A-11, DRL-01 with its drill bit);
- staff leave (Tomasz +5/+6, Dev +4, Kwame +3);
- a quarantined API lot, an expired MCC lot, a rejected CCS lot.

## Working with this user

- They describe features in domain terms and expect sensible GMP-flavoured design choices. State the rules you chose
  in the reply.
- **Commit only when asked.** Commits so far end with a `Co-Authored-By: Claude ...` line.
- After each feature they've wanted: build warning-free, verify against the running server, update `README.md`, then
  give a short summary that includes limitations.
- Stop any server you start when you're done, or say that it's still running and give its PID.

## Known gaps / likely next steps

- Deviations only cover OOS readings. Lots, equipment and environment aren't covered, and there's no "stop / reject
  batch" decision.
- No passkey lockout after repeated failures, no login/session, and no audit trail beyond the records themselves.
- A run can start on any date (a real system would restrict it to the booked window); the UI notes this.
- Single recipe. `Recipe.recipes` is a list, so adding another means adding data plus any new equipment types and
  signals in `Data.fs`.
- The whole state is rewritten on every change. That's fine at this scale; a real system needs a database and an
  append-only audit log.
- The original brief mentioned **R&D vs production equipment** (done), **cleaning agents per recipe** (as text in the
  recipe only), and **batch count chosen at reservation** (done).
