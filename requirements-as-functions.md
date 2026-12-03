# Project requirements as functions with holes

A way to model the definition and allocation of a project's resources (rooms, equipment, people), written from a
functional programming point of view. The worked example comes from a simulation of a manufacturing execution system
that I've been building. In it, a project books a room, equipment and a team for a date range. Nothing here depends on
that domain.

**The idea in a paragraph.** A project's requirements are a tree of **specification functions**. Each function names
its inputs (the *holes*), carries a rule (a composition of predicates over those inputs), and, when every input is
filled and the rule holds, outputs a **validated** value. The project is the root: a function whose inputs are the
validated room, equipment and people. An item made of parts (a mixer with a base and an interchangeable bowl) is a
function whose inputs are its parts, so the parts are checked one by one and then checked together (does this bowl fit
this base?). Once no holes are left and no rule fails, the function can be evaluated, and its value is the **allocation
document**: what was allocated, and the evidence that each choice was allowed.

## From arithmetic to allocation

### An expression with holes

Take an expression of binary operators:

```
(a + b) × c
```

It is a function of three numbers with one number out: `a`, `b` and `c` are its holes, and its **arity** is 3. Give it
three numbers and it gives one back. With some holes still open, it isn't a number yet: it is a function still waiting
for its arguments.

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

When no holes are left, the arity is 0 and the expression is a **value**: it can be evaluated. Until then, it can still
be inspected, checked and shown, but not evaluated.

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
or the job that starts from the booking, which may fill holes left open at booking.

There is **one difference from arithmetic**. `+` is total: any two numbers make a number. `Mixer` is **partial**: a
base and a bowl make a mixer only if the bowl fits the base, both suit the purpose, and both stay in service through
the window. Each function carries those conditions as its rule. A filled hole that breaks a rule leaves the function
with no output, just as an empty hole does, but it also has a reason. This is why the output is `Validated<'T>` and not
`'T`: having one is proof that the rule held. Types do the rest of the work that numbers didn't need: the `bowl` hole
takes a validated bowl, not a set of press tooling, and the editor offers nothing else.

### The rules are a schema, enforced locally

Taken together, the rules describe what a valid allocation is: a room of the right use, a mixer whose bowl fits its
base, people who hold their roles. That is a **schema**. But it isn't held somewhere remote and checked when the
document is saved, as a database constraint or a JSON schema would be. Each part of it lives with the function it
belongs to, and is enforced **where that function is, when its holes are filled**:

- **Errors are found at the hole that causes them**, not reported against the whole document. "BWL-20-03 fits MXB-01,
  not MXB-02" belongs to the mixer's `bowl` input, and the editor shows it there.
- **They are found as the user works**: on each edit, with half the holes still open (a rule that reads only filled
  inputs is evaluated at once). A remote schema can only answer at save, and only about the whole.
- **They compose as the functions do.** A new kind of composite brings its own rules with it, and the schema of the
  whole is the conjunction of its parts' rules. There is no second description to keep in step with the first.
- **Committing runs the same rules again**, under a lock, against the state at that moment. This is not a separate
  schema check: it is the same local rules, run once more, because the world they read (bookings, service dates) may
  have changed since the user filled the hole.

### What this means for storage

Since the functions have already established that a document is valid before it is written, **the database doesn't have
to**. It has no schema to enforce, and can be a document store (No-SQL) that keeps each allocation as it was produced,
with whatever parts its template had.

- **The schema is still known.** It is the specification functions themselves. Each document records which
  specification (name and version) produced it, so a report knows the shape of what it reads.
- **Joins can still be followed.** The references in a document (an item id, a person id, a room id) are typed by the
  specification that produced them. A report can follow them at the time of reporting: from an allocation to its bowl,
  from the bowl to its service history, from the history to the other projects that used it.
- **The database is not constrained.** A new kind of composite (a mixer that also takes a lid), or a new rule, needs no
  migration. Documents made under the old specification keep their shape, and documents made under the new one have
  the new shape.
- **No overarching schema has to be designed up front.** Each specification defines its own part, and the schema of
  the whole is the composition of the specifications actually in use. It grows as they do, on both sides, as the
  expressions above do.

The cost moves from write time to read time. A report must read by specification version, and handle the shapes that
have existed. Constraints that span documents, rather than living inside one, are still needed: the same bowl must not
be booked twice in a window. These are not schema constraints, though. They are rules like the others, run under the
lock when the booking is committed.

### So

**A requirement specification is a function, and fulfilling it is applying that function.**

- Writing the requirements is writing the function: its holes are what must be chosen, and its rules are what a
  choice must satisfy.
- Refining a requirement (a mixer is a base and a bowl) replaces a hole with a function of more holes, on the input
  side.
- Using the result elsewhere (a campaign, a job) feeds its output into a larger function, on the output side.
- Allocating fills the holes one by one, and each filled hole is checked by the rules that read it.
- When the arity reaches 0, the function can be evaluated. Its value is the allocation document, and each part of it
  carries the evidence that its rules held.

## The model

### A specification function

```fsharp
/// An input of a specification: a hole until it is filled
type SpecInput =
    { Id: string            // "base", "bowl", "item"
      Type: string          // what it accepts: "Validated MIXER-BASE"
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

- **A rule is a predicate.** The leaves are `inputs -> bool`, and `All`, `Any`, `Not` and `Implies` compose them. A
  composed rule is itself a rule, so a rule is written once (`serviceValidThrough`) and reused in every specification.
- **A rule names what it reads** (`reads`). This is what lets a half-filled function be checked: a rule whose inputs are
  all filled is evaluated now, and one still waiting for an input is *pending*. If the base is overdue, the user hears
  so before choosing a bowl.
- **The result of evaluating a rule is a tree** (`RuleResult`: passed, failed with its explanation, pending). The UI
  shows the failing leaves, and the document keeps the passed ones as evidence of why each item was allowed.
- **`Validated<'T>` is a type of its own.** A parent asks for `Validated Bowl`, not `Bowl`, so an unvalidated value
  can't be wired into a parent.

### The tree for a project

```mermaid
flowchart RL
    H["Project header<br/>job type, purpose, start, quantity"]
    B["Item: MIXER-BASE<br/>hole: item"] --> M["Equipment: mixer<br/>inputs: base, bowl"]
    W["Item: BOWL-20L<br/>hole: item"] --> M
    P["Item: PRESS-ROTARY<br/>hole: item"] --> PR["Equipment: press<br/>inputs: press, tooling"]
    T["Item: TOOLING-9R<br/>hole: item"] --> PR
    R["Room<br/>hole: room"] --> J["Project"]
    M --> J
    PR --> J
    S["People: Operator x2, Supervisor, Cleaner<br/>holes: person"] --> J
    J --> D["Allocation document"]
    H -. context .-> B & W & P & T & R & S & M & PR & J
```

| Level | Function | Its holes | Its rule (examples) | Its output |
|---|---|---|---|---|
| Leaf | `Item <type>` | `item`: an equipment id | the item's type is `<type>`; `usageAllows purpose`; `serviceValidThrough window.End`; `freeIn window` | `Validated Item<type>` |
| Composite | `Equipment <type>` (mixer, press, mill) | one input per part, each `Validated Item<part type>` | the parts are compatible (`bowl.Fits` contains `base.Model`); both are suitable for the purpose; the parts' cleaning can be done together | `Validated Equipment<type>`, holding its parts |
| Room | `Room` | `room` | `usageAllows`; `freeIn window`; for each requirement the room provides, a usable fixed item | `Validated Room` |
| People | `Staff <role> #n` | `person` | holds the role; not on leave; not booked elsewhere | `Validated Person<role>` |
| Root | `Project` | one input per requirement, and one per role | **across inputs:** no item twice, no person twice; a fixed item belongs to the chosen room | the **allocation document** |

**The bowl, moved between bases:** the bowl is a leaf of its own (`Item BOWL-20L`), and no rule ties it to a particular
base. Compatibility is a rule of the *composite* (`Equipment MIXER`): this bowl and this base, as they were filled. The
same bowl can go into another project's mixer with another base, provided the rule holds there and the bowl is free in
that window.

**The context flows down; the values flow up.** The purpose and the booking window are needed by almost every rule.
They come from a *Project header* whose value is an input to every function. The editor doesn't draw those
connections; a node shows the header's values in its tooltip.

### Job types are templates; a booking applies one

- **The job type generates the template.** Its list of requirements becomes the tree: a requirement with parts becomes
  a composite, and one without becomes a leaf. Its staffing becomes the people holes, and the room becomes the room
  hole. A template can also be put together by hand, for one-off work.
- **A booking applies the template**: the header's values, and an item, person or room in each hole.
- **Committing** happens inside a transaction. Every rule is evaluated again against the state under the lock
  (someone may have booked the bowl a moment ago). If all pass, the document is written and the booking stored. If any
  fail, nothing is stored and the failing rules are shown.

### Holes, and their states

| State of an input | Meaning | Drawn as |
|---|---|---|
| **Empty** | not filled | hollow, in the accent colour |
| **Filled, pending** | filled, but a rule that reads it waits for another input | grey |
| **Filled, failing** | filled, and a rule that reads it fails | amber, with the rule's explanation |
| **Filled, valid** | filled, and every rule that reads it passes | green |
| **Deferred** | allowed to stay open until a later gate (for example, the start of the job) | dashed |

A node's state is the worst state among its inputs and its own rule. A composite **counts the holes beneath it**
(`2 to fill, 1 failing`), so a collapsed subtree still says what it lacks. The project node's count is the whole
template's. The project can be committed when there are no empty holes, no failing rules, and no deferred holes whose
gate is this one.

## How the UI shows the holes

The same check runs in the browser on every edit, against a snapshot of the resources, and on the server when the
booking is committed. The page has three parts.

### 1. The tree, coloured by state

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
                                                        [ Commit ]  disabled: 3 holes, 1 failing rule
```

- Inputs are coloured as in the table above. A node's badge has the failing rules' explanations as its tooltip.
- **A connection carries its state**: a failing input's connection is amber, so the trail from the project node down
  to the cause can be followed.
- **Collapse**: a composite folds into one box with its count (`mixer: 1 failing`). Opening it shows its parts.
- **Lit path**: choosing a hole lights it and every node above it, so it's clear what is waiting on it.

### 2. The holes list, beside the tree

The holes in tree order, the worst first. Each row is a link: choosing it centres the tree on the hole and opens the
picker.

```
 Still to specify                                   3 holes · 1 failing
 ✗ mixer › bowl     BWL-20-03 fits MXB-01, not MXB-02      [change]
 ○ press › tooling  9 mm round tooling                     [choose]
 ○ room                                                    [choose]
 ○ operator 2                                              [choose]
 ◌ moisture analyser   deferred to the start of the job
```

### 3. The picker: candidates, already checked

Choosing a hole offers the items of its type, each **with the hole's rules already run against it**, along with what is
already filled (only the rules whose `reads` are then all filled). The available candidates come first, then the others
greyed out with their reasons.

```
 bowl (BOWL-20L), for mixer with base MXB-02, 08-Dec – 10-Dec, R&D
 ● BWL-20-01   fits MXB-02 · service to 14-Mar · free
 ● BWL-20-04   fits MXB-02 · service to 02-Feb · free
 ○ BWL-20-03   fits MXB-01, not MXB-02
 ○ BWL-20-02   booked: VLZ-050 (B-1003, 09-Dec – 11-Dec)
 [ fill every hole automatically ]
```

**Fill every hole automatically** goes through the empty holes in tree order and fills each with the first candidate
that passes. It never replaces a value the user chose; it only fills empty holes.

## What is produced: the allocation document

```
 Allocation: VLZ-050 R&D trial · B-1007 · 08-Dec – 10-Dec · 3 batches · R&D
 Room      LAB-08   R&D + production · free · fixed kit: HSG-08 ✓ FBD-08 ✓ BLD-08 ✓
 mixer     MXB-02 + BWL-20-01
           ✓ type   ✓ usage R&D   ✓ service to 30-Apr (base), 14-Mar (bowl)   ✓ fits   ✓ free
 press     TPR-01 + TL-09R-B   ...
 Staff     Operator  Amira Okafor (P01)  ✓ role ✓ no leave ✓ free
           ...
 Rules     41 passed · 0 failed · evaluated 03-Dec 14:02 under the lock
 Reserved by Grace Lindqvist (P03)
```

- **As data:** the booking, with each allocation holding its parts (`Parts: Allocation list`). Each allocation keeps
  its evidence: the rules that passed and the values they read (the service due date, the usage).
- **As a page:** the booking's detail page, showing the tree and the evidence.
- **Down the line:** the job's own checks and forms take their items from the document, parts included. The bowl gets
  its own cleaning check, separate from the base's.

**A further step.** The rules are pure functions of the inputs and of the state of the world (bookings, service
dates). So the same specification can be evaluated again whenever that state changes, not only when the booking is
made. A booking whose press becomes overdue *after* it was reserved then shows up at once, instead of being found on the
day.

## Choices made in this design

| What | Choice |
|---|---|
| A function's output | `Validated<'T>`: the value with the evidence, which only `Spec.run` can make. |
| Rules | Predicates over the inputs, composed with `All`, `Any`, `Not` and `Implies`. Each is named and says which inputs it reads, so it can be evaluated early and explained. |
| The context (purpose, window) | A header whose value is an input to every function, not drawn. |
| Compatibility of parts | A rule of the composite, reading attributes of the parts (`Fits` on the bowl, the base's model), not a fixed pairing. |
| Where the check runs | Shared code, in the browser on every edit and on the server under the lock. |

## Open questions

| Question | Why it matters |
|---|---|
| Should people and rooms be specification functions too, or only equipment? | The rules across inputs (no person twice) then live in the project node. |
| Should a hole be allowed to stay open until a later gate (for example, choose the bowl when the job starts, not at booking)? | This adds a deferred state and a second commit: the booking, then the job. |
| Should compatibility of parts be an attribute of the part (`Fits: base models`), or a table kept by whoever owns the equipment? | An attribute is simpler. A table is easier to change without touching items. |
| Can a part belong to more than one composite in one project (one bowl swapped between two mixers on different days)? | That needs time within a booking, not just one window for the whole. |
| Should rules be written only in code, or also as expressions in configuration? | Expressions let a domain expert change a rule without a build, but then who may change one matters. |

## How I'd build it

1. **The model:** `Spec`, `Rule`, `Validated`, `RuleResult`, partial evaluation; tests of composition and of pending
   rules.
2. **The domain's rules as specifications:** the existing availability checks rewritten as named rules; the template
   generated from a job type; composites for items with parts.
3. **The check and the document:** the states of holes and nodes, the counts, and the document with its evidence.
4. **The UI:** the tree with its states, collapse, the holes list, the picker, and filling automatically.
5. **Shown to work:** a booking with a bowl that doesn't fit and then one that does, and a commit refused under the
   lock when the bowl was taken in the meantime.
