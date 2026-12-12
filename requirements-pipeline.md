# Project requirements as a pipeline

Moved here from Streamline (its CR_064) on 2026-12-12: this is MES work, and Streamline keeps only core features. If
the MES needs something general from Streamline (a pipeline template with holes, say), that goes back as a core CR
there. The general write-up is [requirements-as-functions.md](requirements-as-functions.md); the page is
[requirements-pipeline.html](requirements-pipeline.html).

The user (2026-12-03): *the MES in `C:\work\fs\falco\mes` allocates resources to a project, equipment included. Some
equipment has more than one component: a mixer might have a base with the motor, and a bowl that snaps into place; the
bowl may be used with other bases. Model the definition and allocation of resources as Streamline pipeline functions
with holes that must be filled before the pipeline can be materialised. What is materialised is a document describing
the project's resources and allocations. Each equipment specification is a function whose inputs need to be specified;
its output is a validated version of its input. The validation rules are a composition of functions from the function's
inputs to a boolean. A document on how this might work, including how the pipeline UI highlights the inputs still to
be specified.*

Status: **written 2026-12-03, design only, round 1 open.** No code. 2026-12-12: everything is to be built in the MES
first, and Streamline comes in later, for whatever proves general (see *Where Streamline comes in*). That answers Q1
and Q10. Where the sections below say "Streamline's canvas", read "the MES's own pages" for now. Paths under *In
Streamline* are in `C:\work\fs\streamline`. The page ([requirements-pipeline.html](requirements-pipeline.html)) is
still the 2026-12-03 version.

## The idea in one paragraph

A recipe's resource requirements are a **pipeline template**: a tree of *specification functions*. Each function names
its inputs (holes), carries a rule (a composition of predicates over those inputs), and, when every input is filled and
the rule holds, outputs a **validated** value. The project is the root, a function whose inputs are the validated room,
equipment and people. An item made of parts (the mixer) is a function whose inputs are its parts' validated values, so
parts are checked one by one and then checked together (does this bowl fit this base?). A pipeline is materialisable when
it has no holes and no failing rules (the same rule Streamline already applies to stream pipelines). Materialising it
produces the **allocation document**, which becomes the booking. The composition canvas shows the holes and the failing
rules, and a list beside it takes the user to each one.

## From arithmetic to allocation

### An expression with holes

Take an expression of binary operators:

```
(a + b) × c
```

It is a function of three numbers with one number out: `a`, `b` and `c` are its holes, and its **arity** is 3. Give
it three numbers and it gives one back. With some holes still open, it isn't a number yet: it is a function still
waiting for its arguments.

A hole doesn't have to be filled with a number. It can be filled with **another expression**, and then the whole grows.
Fill `a` with `d − e`:

```
((d − e) + b) × c
```

`a` was one hole, and what took its place expects two, so the arity goes from 3 to 4. The rule is general: filling one
hole of a function of arity *n* with a function of arity *m* gives a function of arity *n − 1 + m*.

- A **number** has arity 0, so filling a hole with one makes the expression smaller by one: this is **fulfilment**.
- A **binary operator** has arity 2, so filling a hole with one makes the expression larger by one: this is
  **refinement**. A requirement is broken into parts.

So the expression can grow in **two directions**:

- **On the input side (contravariant):** at its leaves, where a hole is replaced by something that itself needs
  inputs, as `a` was replaced by `d − e`.
- **On the output side (covariant):** at its root, where the whole expression becomes one input of something bigger:
  `((d − e) + b) × c` fed into `… ÷ k` becomes `(((d − e) + b) × c) ÷ k`. Its output is now an input, and `k` is a new
  hole.

When no holes are left, the arity is 0 and the expression is a **value**: it can be evaluated. This is the same as
Streamline's rule in `Docs/Workflows.md`: a pipeline is materialisable when its signature is `[] -> WriteResult`. It
is also the same as its composition rule: composing fills one input of the right-hand node, and the arity becomes the
sum less one.

### The same, with components

Now name the parts, and give them types. A project needs a room, a mixer and a press:

```
Project(room, mixer, press)                                  arity 3
```

A mixer is not a single item: it is a base with a bowl that fits it. So the `mixer` hole is filled with a function of
two inputs, as `a` was filled with `d − e`:

```
Project(room, Mixer(base, bowl), press)                      arity 4
```

The press likewise takes its tooling:

```
Project(room, Mixer(base, bowl), Press(frame, tooling))      arity 5
```

Each leaf is an item, chosen for the project's purpose and window. Choosing one fills a hole:

```
Project(LAB-08, Mixer(MXB-02, bowl), Press(TPR-01, TL-09R-B))   arity 1: the bowl is still to choose
```

On the output side, the project can itself become an input: a campaign of several projects that share a pool of bowls,
or the run that starts from the booking, which may fill the holes left open at booking (Q4).

There is **one difference from arithmetic**. `+` is total: any two numbers make a number. `Mixer` is **partial**: a
base and a bowl make a mixer only if the bowl fits the base, both suit the purpose, and both stay in service through
the window. Each function carries those conditions as its rule. A filled hole that breaks a rule leaves the function
with no output, just as an empty hole does, but it also has a reason. This is why the output is `Validated<'T>` and not
`'T`: having one is proof that the rule held. Types do the rest of the work that numbers didn't need: the `bowl` hole
takes a validated bowl, not a press tooling set, and the canvas offers nothing else.

### The rules are a schema, enforced locally

Taken together, the rules describe what a valid allocation is: a room of the right use, a mixer whose bowl fits its
base, people who hold their roles. That is a **schema**. But it isn't held somewhere remote and checked when the
document is saved, as a database constraint or a JSON schema would be. Each part of it lives with the function it
belongs to, and is enforced **where that function is, when its holes are filled**:

- **Errors are found at the hole that causes them**, not reported against the whole document. "BWL-20-03 fits MXB-01,
  not MXB-02" belongs to the mixer's `bowl` input, and the canvas shows it there.
- **They are found as the user works**: on each edit, in the browser, with half the holes still open (a rule that
  reads only filled inputs is evaluated at once). A remote schema can only answer at save, and only about the whole.
- **They compose as the functions do.** A new kind of composite brings its own rules with it, and the schema of the
  whole is the conjunction of its parts' rules. There is no second description to keep in step with the first.
- **Materialising runs the same rules again**, under the reservation lock, against the state at that moment. This is
  not a separate schema check: it is the same local rules, run once more, because the world they read (bookings,
  service dates) may have changed since the user filled the hole.

### So

**A requirement specification is a function, and fulfilling it is applying that function.**

- Writing the requirements is writing the function: its holes are what must be chosen, and its rules are what a
  choice must satisfy.
- Refining a requirement (a mixer is a base and a bowl) replaces a hole with a function of more holes, on the input
  side.
- Using the result elsewhere (a campaign, a run) feeds its output into a larger function, on the output side.
- Allocating fills the holes one by one, and each filled hole is checked by the rules that read it.
- When the arity reaches 0, the function can be evaluated. Its value is the allocation document, and each part of it
  carries the evidence that its rules held.

## What there is (looked at 2026-12-03)

**In the MES** (`C:\work\fs\falco\mes`, F#/Falco, no Streamline yet):

| | Where | What it does now |
|---|---|---|
| Requirements | `Recipe.fs`, `Requirement { Slot; Type; Label; Parent }` | The recipe asks for equipment by slot and type. A secondary item names its parent's slot: `tooling` for `press`, `screen` for `mill`, `bin` for `blender`, `dryer-bag` for `dryer`. |
| Items | `Data.fs`, `Equipment { Id; Type; Fixed; Usage; LastServiced; ServiceIntervalDays; Cleaning }` | Rooms provide their fixed items; secondary items are movable and are drawn from the pool. |
| The rules | `Planning.fs` | `equipmentProblems`: usage allows the purpose; service valid **through the booking's end**; not booked elsewhere. `roomProblems`, `personProblems`. Rules across the plan: the same item can't be allocated twice, one person per role. |
| Candidates | `Planning.Candidate<'T> = { Item; Problems }` | Every option for a slot, with the reasons it can't be used (an empty list means available). |
| Filling | `Planning.plan auto ...` | With `auto`, anything missing is given the first available option. |
| Materialising | `Planning.reserve` | Re-checks everything inside `Store.transact` (under a lock), then writes a `Booking` with `Equipment: Allocation list` (slot to item). |

There is **no mixer** in the MES data. The nearest cases are the press with interchangeable tooling, and the mill with
interchangeable screens. A secondary item's slot names its parent, but nothing checks that this tooling suits *this*
press: only the types are matched.

**In Streamline** (graph composition, CR_019 to CR_027):

| | Where | What it does now |
|---|---|---|
| A graph | `Wire/Compose.fs`: `PipelineGraph { Nodes; Bindings; TagBindings }` | Nodes are services. A binding connects one node's output to another node's input, by parameter id. |
| The check | `GraphCheck.check` (shared by browser and server) | `unboundInput`, `unboundOutput`, `typeMismatch`, `missingBuildParameter`, `cycle`, ... A graph is **materialisable when the check finds nothing**. |
| Types | `InputView { Id; Type }`, types as text | Two types match when their texts are equal, so the canvas offers only candidates of the right type. |
| The canvas | `Client/Canvas.fs` | Inputs are circles on a node's left, green when bound and red when not. A node the check finds lacking is outlined with a `!` badge, and what it lacks is its tooltip. |
| Kinds of graph | `Client/Compose.fs`: pipeline, run, trigger, each with its own check (`RunCheck`, `TriggerCheck`) | A new kind can join them with a check of its own. |
| The concept | `Docs/Workflows.md` | "Parameter fulfilment assigns streams to unfulfilled parameters; once complete the node is materialisable." Also *PipelineTemplate* and *template application*. |

What is new here is that **the values are not time series**. They are single values: an item, a person, a room, a date
range. Streamline's composition model (holes, types, the check, the canvas) carries over as it is. Its materialisation
(actors and buffers) does not need to, at least at first: see D1.

## The model

### A specification function

```fsharp
/// An input of a specification: a hole until it is filled
type SpecInput =
    { Id: string            // "base", "bowl", "item"
      Type: string          // as text, as the canvas matches types: "Validated MIXER-BASE"
      Label: string }

/// A rule: a predicate over the function's inputs, named so a failure can be reported
type Rule<'I> =
    | Check of name: string * reads: string list * holds: ('I -> bool) * explain: ('I -> string)
    | All of Rule<'I> list
    | Any of Rule<'I> list
    | Not of Rule<'I>
    | Implies of Rule<'I> * Rule<'I>

type Spec<'I, 'O> =
    { Name: string                  // "Equipment.MIXER-PLANETARY"
      Inputs: SpecInput list
      Rule: Rule<'I>
      Make: 'I -> 'O }              // the value it passes on, built from its inputs

/// Only `Spec.run` makes one: an input typed Validated<'T> can't be given a 'T that skipped its rules
type Validated<'T> = private { Value: 'T; Evidence: RuleResult list }
```

- **A rule is a predicate, as asked.** The leaves are `inputs -> bool`, and `All`, `Any`, `Not` and `Implies` compose
  them. A composed rule is itself a rule, so a rule is written once (`serviceValidThrough`) and reused in every
  specification.
- **A rule names what it reads** (`reads`). This is what lets a half-filled function be checked: a rule whose inputs are
  all filled is evaluated now, and one still waiting for an input is *pending*. If the base is overdue, the user hears
  so before choosing a bowl.
- **The result of evaluating a rule is a tree** (`RuleResult`: passed, failed with its explanation, pending). The UI
  shows the failing leaves, and the document keeps the passed ones as evidence (GMP: why this item was allowed).
- **`Validated<'T>` is a type of its own.** A parent asks for `Validated Bowl`, not `Bowl`, and the canvas matches
  types by text, so an unvalidated value can't be wired into a parent.

### The tree for a project

```mermaid
flowchart RL
    H["Project header<br/>recipe, purpose, start, batches"]
    B["Item: MIXER-BASE<br/>hole: item"] --> M["Equipment: mixer<br/>inputs: base, bowl"]
    W["Item: BOWL-20L<br/>hole: item"] --> M
    P["Item: PRESS-ROTARY<br/>hole: item"] --> PR["Equipment: press<br/>inputs: press, tooling"]
    T["Item: TOOLING-9R<br/>hole: item"] --> PR
    R["Room<br/>hole: room"] --> J["Project<br/>VLZ-050 trial"]
    M --> J
    PR --> J
    S["People: Operator x2, Supervisor, Cleaner<br/>holes: person"] --> J
    J --> D["Allocation document<br/>(terminus)"]
    H -. context .-> B & W & P & T & R & S & M & PR & J
```

| Level | Function | Its holes | Its rule (examples) | Its output |
|---|---|---|---|---|
| Leaf | `Item <type>` | `item`: an equipment id | the item's type is `<type>`; `usageAllows purpose`; `serviceValidThrough window.End`; `freeIn window` | `Validated Item<type>` |
| Composite | `Equipment <type>` (mixer, press, mill, blender, dryer) | one input per part, each `Validated Item<part type>` | the parts are compatible (`bowl.Fits` contains `base.Model`); both are suitable for the purpose; the parts' cleaning plans can be done together | `Validated Equipment<type>`, holding its parts |
| Room | `Room` | `room` | `usageAllows`; `freeIn window`; for each requirement the room provides, a usable fixed item | `Validated Room` |
| People | `Staff <role> #n` | `person` | holds the role; not on leave; not booked elsewhere | `Validated Person<role>` |
| Root | `Project` | one input per slot of the recipe, and one per role | **across inputs:** no item twice, no person twice; a fixed item belongs to the chosen room | the **allocation document** (a terminus) |

**The bowl, moved between bases:** the bowl is a leaf of its own (`Item BOWL-20L`), and no rule ties it to a particular
base. Compatibility is a rule of the *composite* (`Equipment MIXER`): this bowl and this base, as they were filled. The
same bowl can go into another project's mixer with another base, provided the rule holds there and the bowl is free in
that window. The press and its tooling, and the mill and its screen, become composites the same way, which gives the
MES the "does this tooling fit this press" check it lacks.

**The context flows down; the values flow up.** The purpose and the booking window are needed by almost every rule.
They come from a *Project header* node whose output is bound to a `context` input on every function (one output feeding
many inputs, as Streamline's emitter already allows). The canvas doesn't draw those wires (D4); a node shows the header's
values in its tooltip.

### Recipes are templates; a booking applies one

- **The recipe generates the template.** `Recipe.Requirements` becomes the template's tree: a requirement with
  children (by `Parent`) becomes a composite, and one without becomes a leaf. `Staffing` becomes the `Staff` holes, and
  the room becomes the `Room` hole. Nothing is drawn by hand for a recipe, though a hand-drawn template is still allowed
  (Q8).
- **A booking applies the template**: the header's values, and an item, person or room in each hole.
- **Materialising** happens inside the MES's transaction, as `Planning.reserve` does now. Every rule is evaluated again
  against the state under the lock (someone may have booked the bowl a moment ago). If all pass, the document is written
  and the booking stored. If any fail, nothing is stored and the failing rules are shown.

### Holes, and their states

| State of an input | Meaning | Drawn as |
|---|---|---|
| **Empty** | not filled | red, hollow |
| **Filled, pending** | filled, but a rule that reads it waits for another input | grey |
| **Filled, failing** | filled, and a rule that reads it fails | amber, with the rule's explanation |
| **Filled, valid** | filled, and every rule that reads it passes | green |
| **Deferred** (Q4) | allowed to stay open until a later gate (for example, start of run) | dashed |

A node's state is the worst state among its inputs and its own rule. A composite **counts the holes beneath it**
(`2 to fill, 1 failing`), so a collapsed subtree still says what it lacks. The project node's count is the whole
template's.

**The check gains new kinds** (`CheckKind`): `unfilledHole` (today's `unboundInput`, for a single-value input),
`ruleFails` (its rule's name and explanation), `rulePending` (information, not blocking), `deferredHole` (blocking only
at its gate). **Materialisable** means: no `unfilledHole`, no `ruleFails`, no `deferredHole` whose gate is this one.

## How the UI shows the holes

The composition page gains a fourth kind of graph, **Project** (beside pipeline, run and trigger), with its check
(`SpecCheck`). Three parts of the page change:

### 1. The canvas: the tree, coloured by state

```
 ┌ Project header ───────────┐
 │ VLZ-050 · R&D · 08-Dec ×3 │····(context to all)
 └───────────────────────────┘
                                   ┌ Equipment: mixer ──────── ! ┐
 ┌ Item: MIXER-BASE ──────┐        │ 1 failing                   │
 │ MXB-02  ✓              ├──●─────● base     (green)            │
 └────────────────────────┘        │                             ├──●──┐
 ┌ Item: BOWL-20L ─────── ! ┐      │                             │     │
 │ BWL-20-03 ⚠            ├──●─────● bowl     (amber)            │     │
 └──────────────────────────┘      │  "BWL-20-03 fits MXB-01,    │     │   ┌ Project ──────── ! ┐
                                   │   not MXB-02"               │     ├───● mixer            │
                                   └─────────────────────────────┘     │   │ 3 to fill,         │
 ┌ Item: TOOLING-9R ─────── ! ┐                                        │   │ 1 failing          │
 │ (empty)                  ├──○──── tooling (red) ── Equipment: press ┴───● press      (grey) │
 └──────────────────────────┘                                            ┌─○ room        (red) │
                                                       Room (empty) ─────┘ ○ operator-2  (red) │
                                                                           └─────────────────────┘
                                                        [ Materialise ]  disabled: 3 holes, 1 failing rule
```

- Ports are coloured as in the table above. `Canvas.fs` already draws `bound` and `unbound`; this adds `failing`,
  `pending` and `deferred`, and the badge's tooltip lists the failing rules' explanations.
- **A wire carries its state**: a failing input's wire is amber, so the trail from the project node down to the cause
  can be followed.
- **Collapse**: a composite folds into one box with its count (`mixer: 1 failing`). Opening it shows its parts.
- **Lit path**: choosing a hole lights it and every node above it (the `lit` / `dim` marks the canvas already has), so
  it's clear what is waiting on it.

### 2. The holes list, beside the canvas

The holes in tree order, the worst first. Each row is a link: choosing it centres the canvas on the hole and opens the
picker.

```
 Still to specify                                   3 holes · 1 failing
 ✗ mixer › bowl     BWL-20-03 fits MXB-01, not MXB-02      [change]
 ○ press › tooling  9 mm round NC tooling                  [choose]
 ○ room                                                    [choose]
 ○ operator 2                                              [choose]
 ◌ moisture analyser   deferred to start of run (Q4)
```

### 3. The picker: candidates, already checked

Choosing a hole offers the items of its type, each **with the hole's rules already run against it**, along with what is
already filled (only the rules whose `reads` are then all filled). This is `Planning.Candidate` generalised: the
available candidates first, then the others greyed out with their reasons.

```
 bowl (BOWL-20L), for mixer with base MXB-02, 08-Dec – 10-Dec, R&D
 ● BWL-20-01   fits MXB-02 · service to 14-Mar · free
 ● BWL-20-04   fits MXB-02 · service to 02-Feb · free
 ○ BWL-20-03   fits MXB-01, not MXB-02
 ○ BWL-20-02   booked: VLZ-050 (B-1003, 09-Dec – 11-Dec)
 [ fill every hole automatically ]
```

**Fill every hole automatically** is `Planning.plan auto`: for each empty hole in tree order, the first candidate that
passes. It never replaces a value the user chose; it only fills empty holes.

The page answers on every edit, without a round trip. The check is shared code (as `GraphCheck` is now), run in the
browser against a snapshot of the resources. The server runs it again when the pipeline is materialised.

## What is materialised: the allocation document

```
 Allocation: VLZ-050 R&D trial · B-1007 · 08-Dec – 10-Dec · 3 batches · R&D
 Room      LAB-08   R&D + production · free · fixed kit: HSG-08 ✓ FBD-08 ✓ BLD-08 ✓
 mixer     MXB-02 + BWL-20-01
           ✓ type   ✓ usage R&D   ✓ service to 30-Apr (base), 14-Mar (bowl)   ✓ fits   ✓ free
 press     TPR-09 + TL-09R-B   ...
 Staff     Operator  Amira Okafor (P01)  ✓ role ✓ no leave ✓ free
           ...
 Rules     41 passed · 0 failed · evaluated 03-Dec 14:02 under the reservation lock
 Reserved by Grace Lindqvist (P03), signed with her passkey
```

- **As data:** the MES `Booking`, with `Allocation` extended by its parts: `Parts: Allocation list option` (an option,
  so existing state files still load, as `HANDOVER.md` requires). Each allocation keeps its evidence: the rules that
  passed and the values they read (the service due date, the usage).
- **As a page:** the booking's detail page, showing the tree and the evidence.
- **Down the line:** the run's forms (R02 equipment verification, the cleaning checks) take their items from the
  document, parts included. The bowl gets its own cleaning check (wash bay), separate from the base's (in place).

## Where Streamline comes in

**Later, and only for what proves general.** The model is built in the MES first: specification functions, rules,
`Validated`, the check, the document. The UI is built there too, in the MES's own pages: the tree coloured by state, the
holes list, the picker. The MES doesn't depend on Streamline for any of it. When it works, we see which pieces have
nothing pharma-specific in them (see the next section) and propose those to Streamline as core CRs, in general terms.

What Streamline might then offer, as later steps rather than a plan:

| Step | What it means | What it would need from Streamline |
|---|---|---|
| **Authoring on the canvas** | A template drawn on Streamline's composition canvas, not only generated from the recipe. | A graph kind for templates with holes, with its own check (as runs and triggers have), if the MES's check proves general. |
| **Live allocation** | The allocation stays true after reservation. The leaves are fed by streams of the resources' state (service windows, bookings), and a booking whose press becomes overdue raises an event instead of being found at R02. | MES state as Streamline sources; the rules as functions over streams; CR_055's predicates and frames for the events. |
| **Data gathering** | Holes filled by requests to collectors (a form, a dropped file...), as in the next section. | Requests as messages, collectors as services, and inputs that receive one validated value. |

The same specification functions should serve all three: a live allocation is the evaluated tree with its leaves bound
to streams instead of to fixed values. Keeping the rules pure and free of MES storage makes that move possible.

## Build it all here first, then look for the abstractions (the user, 2026-12-12)

Everything gets built in the MES first. Once it's working, we look at which abstractions have emerged, and only those
that prove general go to Streamline as core CRs. The user expects two layers above the pharma one:

1. **Collecting data through forms in a UI.** The MES's generic form engine (one engine renders every recipe step)
   isn't specific to pharma. Forms are one way of filling holes.
2. **More general still: messages that start a data-gathering process.** A website is told to generate a URL. A user,
   perhaps a specific one, opens it, signs in and enters data for schema *x*. Submitting the form updates a recipe
   runner somewhere, which then moves to its next step. Forms are only one way to collect: a dropped file is another,
   and there are bound to be more.

**A function's inputs are seen two ways.** At one level an input is a trigger (it says *something has arrived, go on*).
At another, it is a stream input carrying data (the form's record). These may be one idea: a stream input on which a
single validated value arrives. A trigger is that same input when only the arrival matters. A hole, then, is an input
still waiting for its value, and a request to collect is what fills it.

**The shape that may emerge** (to check against what the MES actually needs, not to build now):

- **A request:** the schema, who may answer (anyone, a role, a named person), a deadline, and the run and step it
  belongs to. The request is sent as a message.
- **A collector:** receives the request and returns a value of that schema, with its provenance (who, when, how,
  signature). Examples of collectors:
  - a web form at a one-off URL
  - a dropped file
  - an API or webhook push
  - an e-mail reply
  - a scan (barcode, label)
  - an instrument or device reading (the MES's telemetry widget already does this)
  - a reading from another system (LIMS, ERP, a historian)
  - a value an AI proposes for a person to approve
  - an approval or e-signature on its own, a trigger with a signer
- **The runner:** waits on the hole, validates what arrives (the rules above), records it, and moves on. The MES's step
  sequencing (`Store.nextPending`, `complete`) is the first such runner.

What to watch for while building, as signs that something is general:

- the request and the collector need nothing pharma-specific
- the form engine needs no MES types
- a second collector (a dropped file) slots in without the runner changing

## Decisions taken to write this (each the user's to overturn)

| | What | Decision |
|---|---|---|
| D1 | Evaluated or materialised as actors | Evaluated, in the MES. Live is a later step, with Streamline (see *Where Streamline comes in*). |
| D2 | The output of a function | `Validated<'T>`: the input's value with the evidence, constructed only by `Spec.run`. |
| D3 | Rules | Predicates over the inputs, composed with `All`, `Any`, `Not` and `Implies`; named, with the inputs they read, so they can be evaluated early and explained. |
| D4 | The context (purpose, window) | A header node bound to every function's `context` input, not drawn as wires. |
| D5 | Compatibility of parts | A rule of the composite, reading attributes of the parts (`Fits` on the bowl, the base's model), not a fixed pairing. |
| D6 | The example | A planetary mixer (base + bowl) added to the MES seed data. It is invented, like everything else there (`MXB-01`, `MXB-02`, `BWL-20-01` to `-04`, one bowl that fits only `MXB-01`). The press + tooling and mill + screen become composites too. |
| D7 | Where the check runs | On the server, on every change to the planner form (the MES renders on the server) and again under the reservation lock. |
| D8 | Where it is built | **The user's, 2026-12-12:** everything in the MES first, and Streamline later for whatever proves general. |

## Questions (round 1)

| | Question | Why it matters |
|---|---|---|
| Q1 | ~~Should the specification functions live in Streamline, or in a library the MES uses?~~ | **Answered 2026-12-12 (D8):** in the MES, Streamline later. |
| Q2 | Is one evaluation at reservation enough for now? Live allocation would come later, with Streamline. | Without live allocation, a press that becomes overdue after reservation is still found at R02, as it is today. |
| Q3 | Should people and rooms be specification functions too, or only equipment? | The cross-input rules (no person twice) then live in the project node. |
| Q4 | Should a hole be allowed to stay open until a later gate (for example, choose the bowl at start of run, not at booking)? | This adds a deferred state and a second materialisation: the booking, then the run. |
| Q5 | Should compatibility of parts be an attribute of the part (`Fits: base models`) or a table owned by the equipment group? | D5 takes the attribute. A table is easier to change without touching items. |
| Q6 | Can a part belong to more than one composite in one project (one bowl swapped between two mixers on different days)? | That needs time within a booking, which the MES doesn't have now (it books a whole window). |
| Q7 | The document: the booking (data and its page), or also an export (PDF, a signed record)? | GMP may want it as a record in its own right. |
| Q8 | Should the template always come from the recipe, or may a planner draw one by hand (a study with no master recipe)? | Bookings already allow `RecipeCode = None`. |
| Q9 | Should rules be F# only, or also written as expressions in a file, as functions are (`data/functions`)? | Expressions let QA change a rule without a build, but rules are GMP-relevant, so who may change one matters. |
| Q10 | ~~Ask before each commit in the MES repo?~~ | **Answered:** yes, as its CLAUDE.md says. |
| Q11 | Which comes first: allocation (this note), or data gathering by request (a step's data asked for at a URL, the runner moving on when it arrives)? | Data gathering is the more general layer, but allocation is what this note designs. The form engine is already there for steps. |

## A possible plan (once the questions are answered)

1. **The model:** `Spec`, `Rule`, `Validated`, `RuleResult`, partial evaluation; tests of composition and pending rules.
2. **The MES's rules as specifications:** `equipmentProblems`, `roomProblems` and `personProblems` rewritten as named
   rules; the recipe-to-template generator; the mixer added to the seed data; `Planning.plan` and `reserve` on top of it
   (same behaviour, checked against today's).
3. **The check and the document:** `SpecCheck` with its kinds; the document with its evidence; `Allocation.Parts`.
4. **The UI, in the MES:** the project's tree on the planner page, coloured by state, with counts and collapse; the
   holes list, the picker and automatic filling.
5. **Shown to work:** a booking with the mixer, one bowl that doesn't fit and one that does; the reservation refused
   under the lock when the bowl is taken meanwhile; the testers' guide.
6. **Take stock:** which pieces turned out general (the model, the check, the form engine, requests and collectors),
   written up as candidate core CRs for Streamline. Live allocation and authoring on the canvas would follow from
   those.
