# Contributing to Flowthru Core

This document is for **Core Developers** — folks curating Flowthru's core engine and the packages that ship with it (Cli, FUnit, source generators, code fixes). Core is what every other role builds on.

**Audience scope:** assumes the repo-wide glossary in [/CONTRIBUTING.md](/CONTRIBUTING.md) (the three error phases, [[API Surface]], [[Error Surface]]), plus [examples/CONTRIBUTING.md](/examples/CONTRIBUTING.md) (Flow/Catalog Developer vocabulary) and [src/extensions/CONTRIBUTING.md](/src/extensions/CONTRIBUTING.md) (Extension Developer vocabulary — especially the [[Extension surface]] concept). Terms defined here are the *additional* vocabulary specific to Core work.

See [/CONTRIBUTING.md](/CONTRIBUTING.md) for cross-cutting design rules.

## What Core Is

`src/core/` is the set of capabilities Flowthru ships as its core offering:

- **Flowthru.Core** — the engine: Flow building, Step execution, Catalog adapter contracts, validation, caching, hosting
- **Flowthru.Cli** — the CLI host (run Flows, query metadata)
- **Flowthru.Core.SourceGenerators** / **Flowthru.Core.CodeFixes** — the Roslyn surface that turns Flowthru's design-time guarantees into IDE diagnostics with fixes
- **Flowthru.FUnit** / **Flowthru.FUnit.SourceGenerators** / **Flowthru.FUnit.CodeFixes** — the functional unit-test library
- **Flowthru** — the umbrella package that bundles Core for downstream consumption

FUnit is part of Core (not a satellite) because rapid test feedback on Step logic *is* part of the design-time experience — not a separate phase. The compiler, Roslyn analyzers, and FUnit are the three mechanisms by which Core delivers design-time guarantees: catching what types can express, what the language can't quite reach, and what only execution against representative inputs can reveal. In a production CI loop, FUnit tests are confirmed green before any Flow ever reaches pre-flight.

## The Core Discipline

Two principles govern every Core change. They are in tension by design — and that tension is what Core's existence resolves.

### 1. Treat Core as a Haskell / Hackage production project

FP rigor — precise types, closed sums, applicative/monadic composition, structured failure-as-values — is the *primary mechanism* by which Flowthru delivers:

- **Design-time guarantees** the type system enforces before any IL runs
- **Pre-flight parsing and validation** that turns environmental concerns into structured `Validated<TError, TValue>` results
- **The commitments extension authors must fulfill** when closing slices of the [[Extension surface]] — broadcast through interfaces and abstract types whose implementations the compiler then checks

Soft FP corrodes these guarantees. A `Maybe<T>` quietly replaced with a nullable `T?`, an exhaustive `Match` quietly replaced with a `switch` plus a `default` clause — each erodes the design-time safety promise. Core code should look more like Haskell or modern Scala than like idiomatic mid-2010s C#.

### 2. Don't let that rigor leak

Flow and Catalog Developers must keep the experience they're promised: a ceremony-free, understandable, rapidly iterable [[API Surface]] and an [[Error Surface]] biased toward fast-acting design-time errors. Closed sums, Kleisli arrows, applicative combinators are *internal* vocabulary. The public surfaces Flow / Catalog Developers touch should look like ordinary modern C# — records, attributes, type-parameterized factories.

The two principles work in concert: Core uses FP precisely *so that less precision is required of the developer surface*. Slack in one shows up as ceremony in the other.

### Friend assemblies

`InternalsVisibleTo` names test projects only (`<Project>.Tests`), with one exception: `Flowthru.Core` grants it to `Flowthru.FUnit`, because FUnit is part of Core. Its item tests swap an item's binding for a fixture (`CatalogAbstract.ReplaceBinding`) and evaluate every check at full depth (`ItemEvaluation`), and neither belongs on the Catalog Developer surface. Don't extend the exception to extensions or other packages. An extension that needs a Core internal is asking for a public API (or an [[Extension surface]] seam), so design one instead.

## Source Generators and Code Fixes

Source generators and code fixes are Core concerns, not a specialty:

- **Source generators** cover gaps in C#'s language that FP-in-types can't reach — emitting marker interfaces from `[FlowthruSchema]` that gate serializer compatibility, generating Step metadata for caching, generating Python interop bindings, etc. Reach for FP/Prelude first; reach for source generation when the language won't let you.
- **Code fixes** are how design-time errors become *actionable*. Because Flowthru surfaces more breaking errors earlier than runtime-only frameworks, every Roslyn diagnostic Core emits should ship with a code fix: "this is wrong" *and* "here's how to fix it." Without the fix, the early error is a tax; with the fix, it's a feature.

Every new analyzer or source-generator diagnostic ships with its companion code fix as part of the same change, and that fix supports Fix All at solution scope. Code migrations ship as code fixes that users apply with `dotnet format analyzers --diagnostics FTxxxx`, and `dotnet format` applies only fixes whose `GetFixAllProvider()` supports `FixAllScope.Solution`. Use `WellKnownFixAllProviders.BatchFixer` when the fix's edits are independent and stay in the diagnostic's document. Otherwise write a Fix All provider that plans every diagnostic in scope, and test it across several documents. `FixAllScopeTests` in each code-fix test project enforces the rule.

Diagnostic IDs in Core use the bare `FT` prefix (`FT1301`, `FT1303`, ...). Bare `FT` is reserved for Core analyzers and source generators; extensions allocate their own `FT<suffix>` namespace — see [src/extensions/CONTRIBUTING.md](/src/extensions/CONTRIBUTING.md#diagnostic-id-namespaces). The reservation prevents collisions when Core adds new diagnostics and lets each owner version their numbering independently.

## Engine Logging

Engine components (`FlowthruService`, `ParallelFlowScheduler`, future schedulers) take `ILogger` (non-generic) as a constructor dependency. `AddFlowthru` registers a singleton resolved as `loggerFactory.CreateLogger("Flowthru")`, so the engine and every step share **one logger identity** under the single category `Flowthru`. Lifecycle, pre-flight, and cache-decision logs go out through that shared logger. The `Microsoft.Extensions.Logging.Abstractions` dependency is the only logging coupling Core carries — concrete providers come from the host via `services.AddLogging(...)`. Hosts that don't register a factory get the `NullLogger` fallback wired by `AddFlowthru` and see no output.

`FlowthruActivitySource` still emits trace spans (`flowthru.run`, `flowthru.preflight`, `flowthru.step`) for OpenTelemetry and other distributed-tracing consumers — that was always activities' real job. The CLI-side `FlowthruActivityLogger` bridge that translated those activities into log lines has been retired; the decision is recorded under [`src/core/docs/adr/`](/src/core/docs/adr). The step-side convention (`Create(ILogger)`) lives in [/examples/CONTRIBUTING.md](/examples/CONTRIBUTING.md).

The smart-caching planner treats `ILogger` as **cache-neutral** — the source generator emits it as `ServiceDependency.CacheNeutral` rather than `ServiceDependency.CSharp`, so a step that declares only a logger remains cache-eligible (and its downstream consumers don't inherit uncacheability via the cascade rule); see [`src/core/docs/adr/`](/src/core/docs/adr). Steps that declare both a regular service and a logger still cascade through the regular dep — `CacheNeutral` doesn't change *what* gets resolved, only *whether* the planner counts the dep when deciding cacheability.

## Prelude

`Flowthru.Prelude` houses the FP primitives the rest of Core builds on — `FlowIO<T>`, `EffResult<A>`, `Validated<TError, TValue>`, `FlowUnit`, `FlowResource`, plus the `IFlowResource` interface.

The contents are vendored and adapted from [LanguageExt v5](https://github.com/louthy/language-ext). License acknowledgement: `Flowthru.Core/Prelude/LICENSE-LanguageExt.md`. Think of Prelude as Flowthru's equivalent of a Haskell `Prelude` module or LanguageExt's own core — the FP helpers that everything else builds on.

There is no formal graduation criterion for what earns a place in Prelude; the LanguageExt provenance is the practical guide. When in doubt about whether to add something, default to keeping it *out* of Prelude — small Prelude is the right Prelude.

## Glossary

### Roles

**Core Developer**: The role that curates Flowthru's core library — the [[API Surface]] for Flow/Catalog developers and the [[Extension surface]] for Extension Developers. Designs the core abstractions (FlowBuilder, IStepNode, IItem, Catalog, Prelude types), the Roslyn surface (source generators + code fixes), the functional unit-test library (FUnit), and the error-phase machinery.

**Responsibilities:**
- Keep the [[API Surface]] small, expressive, and ceremony-free for Flow and Catalog Developers
- Keep the [[Error Surface]] biased toward [[Design-time error|design-time]] and [[Pre-flight error|pre-flight]] — minimize [[Runtime error (phase)|runtime]] failures
- Provide clear extension points for Extension Developers; ship Core changes that fail dependent extensions at compile time, not runtime
- Reason in correct FP terms ([[Closed sum]], [[Kleisli arrow]], [[Combinator]], [[Applicative vs monadic composition]]) — the architecture's correctness depends on it
- Ship every new Roslyn diagnostic with a companion code fix that supports Fix All at solution scope

_Avoid_: framework maintainer (Core Developer is the specific Flowthru role)

### Core Developer Vocabulary

**DAG**: The bipartite arrow/place graph the engine schedules. Items are *places* — named typed objects (`IItem` : `INode`). Steps are *arrows* — Kleisli arrows of `FlowIO` (`IStepNode` : `INode`), of shape `Func<TIn, FlowIO<TOut>>`. Bipartite means arrows compose only through places, which is what makes the graph a category in the formal sense.
_Avoid_: pipeline, workflow graph
*Note*: "category" here is the formal mathematical sense (objects + morphisms); the Catalog Developer entry for [[Data category]] uses "category" in the classification sense. Context disambiguates.

**Precedence**: The data-flow ordering relation over the [[DAG]] — a producer step before the consumer of its output item, the partial order `DependencyAnalyzer` topologically sorts. It is the *only* relation the graph's structure encodes; the scheduler may run any precedence-incomparable steps in either order or concurrently.
_Avoid_: dependency (overloaded — name the data-flow axis "precedence" specifically; see [[Conflict]]), happens-before

**Conflict**: A second relation over the [[DAG]], orthogonal to [[Precedence]] and enforced by the scheduler rather than the graph: two precedence-incomparable steps that share a non-shareable side-effecting resource must not co-run. Derived from each node's [[Service dependency|service dependencies]] and their resolved capacities, keyed by `(operation, resource)` — so `read:X` and `write:X` are distinct (concurrent readers don't conflict with one writer). The scheduler admits at most a resource's declared capacity of concurrent holders; modelling conflict is what makes raising `ExecutionOptions.Parallelism` sound. See [`src/core/docs/adr/`](/src/core/docs/adr).
_Avoid_: dependency (that is [[Precedence]]), mutex / lock (mechanisms; conflict is the relation they enforce)

**Service dependency**: The identity of a runtime service or external resource a node depends on — `ServiceDependency`, a closed sum of `CSharp` / `External` / `CacheNeutral`, carried by both archetypes through `INode.ServiceDependencies`. A step declares the services injected into its transform; an item declares the shared resource it is backed by, so a step inherits the [[Conflict]] keys of the items it reads and writes. Drives caching (an output-affecting dep makes a step uncacheable) and conflict (a capacity-constrained dep serializes co-touching steps).
_Avoid_: ServiceRef (the pre-0.x name this replaced), ServiceReference (carries the WCF "Add Service Reference" / SOAP-proxy connotation), service handle, ObservationOnly (the old name of `CacheNeutral`, renamed because a catalog item's observation is something else)

**Service profile**: The resolved behavioural metadata of a [[Service dependency]], on two orthogonal axes: `AffectsOutputs` (the cache axis) and `Capacity` / `ReadCapacity` (the [[Conflict]] axis). Resolved per host by an `IServiceProfileProvider` — capacity is contextual, so it is computed, not stored on the dependency. The orthogonality is load-bearing: the Python worker is cache-*neutral* (`AffectsOutputs=false` — its determinism is captured by code version) yet concurrency-*constrained* (`Capacity=1`), which no single subtype flag could express.
_Avoid_: capacity (one field of the profile, not the whole), service metadata

**Closed sum**: An abstract record with a private constructor and a fixed set of sealed nested record variants, consumed by exhaustive pattern matching (typically via a terminal `Match` method). Used throughout Flowthru to model outcomes whose alternatives are known up-front — `EffResult` (Success/Failure), `Validated` (Valid/Invalid), `StepResult`, `RuntimeError`, `PreFlightError` — so consumers must handle every variant and the compiler enforces it.
_Avoid_: discriminated union (correct in theory, but C# users will reach for F#'s `DU` and miss the closed-vs-open distinction), tagged union, polymorphism

**Runtime error (Core Developer)**: The `RuntimeError` type — a [[Closed sum]] whose variants name the ways a Step's execution can fail, carried as a *value* through `FlowIO` rather than thrown. Distinct from the error phase of the same name ([[Runtime error (phase)]]), which is *when* a failure is caught; this is the type that represents one. The distinction matters in Core because a great deal of Core's machinery manipulates `RuntimeError` values during phases that are not the runtime phase — pre-flight can construct and inspect them without any Step having run.
_Avoid_: exception (a `RuntimeError` is never thrown — turning one into a throw is the bug this vocabulary exists to prevent), failure (too broad — `Validated` and `PreFlightError` are also failures)

**Kleisli arrow**: A function of shape `A → M<B>` for some monad `M`. In Flowthru, `IStepNode<TIn, TOut>.Transform` is `Func<TIn, FlowIO<TOut>>` — a Kleisli arrow of the `FlowIO` monad. The user-supplied pure `A → B` from a `[FlowthruStep]`-attributed `Create()` is lifted into this shape at flow-construction time, which is why composition through the engine has clean monadic semantics rather than ad-hoc plumbing.
_Avoid_: transform (correct at the user surface; in Core the precise term is Kleisli arrow), callback, handler

**Combinator**: A method that composes values of a type without exposing the variants. On a closed sum, combinators (`Map`, `Bind`, `Zip`, `Select`, `SelectMany`) chain operations on the contained value while staying inside the same closed sum. To exit the closed sum and produce a non-closed-sum result, use `Match` instead.
_Avoid_: helper method, fluent API

**Applicative vs monadic composition**: Two ways to chain operations on a closed sum. *Applicative* (`Zip`, `ZipAll`) accumulates errors from all branches — for pre-flight validation where every problem should surface at once. *Monadic* (`Bind`, LINQ `from`/`in`/`select`) short-circuits on the first error — for operations that genuinely depend on earlier success. Choose by asking: are these checks independent (applicative) or dependent (monadic)?
_Avoid_: parallel vs sequential

**Check honoring**: How the engine keeps a check timing's promise for one use of an item. The use's access path (`AccessPath`: the item itself `InMemory`, `.AsStream()` `Streamed`, or an in-place view `InPlace`) and the timing resolve, through `CheckHonoring.Resolve`, to a closed sum `Honoring`: `Inline` (judge the value or the rows as they pass), `SeparateRead` (read the stored data again), `Staged` (judge a staged write, then publish or discard it) or `Unsupported` (with a reason). An explicit `at:` that resolves `Unsupported` fails pre-flight (FT3015); `Auto` narrows to what can be honored. Pre-flight and on-demand timings are always a separate read.
_Avoid_: check scheduling (the timing says when; honoring says how), enforcement

**Borrowed input**: A value a Step's execution loads from one of its inputs. The Step borrows it for that execution; Core owns it. An Item bound in memory hands every reader the same instance, so a Step must never dispose an input, and must list every Item it reads in `Inputs`: once every Step of the run that reads an in-memory Item it wrote has succeeded (a Step the cache serves counts), the scheduler releases the Item (`IntermediateRelease`, on by default through `ExecutionOptions.ReleaseIntermediates`). Release drops Core's reference so the garbage collector can reclaim the value, and a later read fails naming the release rather than reading as empty. It never disposes: a value holding a native resource (a Polars frame, a DuckDB connection) is released like any other, and freeing what it holds is left to its finalizer. The run's outputs, Items it reads but didn't write, and the inputs of a Step that failed are never released.
_Avoid_: owned input, consumed input (a Step reads its inputs; it never takes them over)

**Run state**: What one run or `flowthru check` works against, built once by the host and passed down: the items it writes, its [[Mark ledger]], its check cache, the state lock its saves go under (`StateWriteLock`), its clock, its logger and its observation log (`RunState`). The scheduler gives each step a `StepRun` (`run.For(step)`), which adds what the step decides: whether its outputs all stage, and whether it redirects writes to staging items. Loads and saves take it as a parameter; nothing reads it from ambient context. Outside a host, `RunState.Detached(flow)` holds no cache, marks or lock. The one ambient that stays is the staged-write session, which storage adapters reach without a run.
_Avoid_: run context, ambient scope

**Mark ledger**: The run's invalid marks (`MarkLedger`), loaded from the recorded metadata alone and saved back as changes, apart from the check cache, so a lost or refused cache manifest never loses a mark.
_Avoid_: invalid cache, mark cache

**Hermetic pre-flight**: The introspection rung that performs *no I/O* — structure and wiring validated against in-process state alone (DAG soundness, DI-registration presence, dispatcher presence), with no socket, file, or database access. The organizing axis of `ValidationDepth` is this I/O boundary, not row depth: `Hermetic` below the line, `Shallow`/`Deep` above it. The use is an offline smoke test (`DryRun.On + Hermetic`). Distinct from the **plan-build precondition** — assembling and acyclicity-checking the merged DAG, which is required to produce *any* runnable plan and so happens at every depth, surfacing failures as `Validated` data rather than gating on depth. See [`src/core/docs/adr/`](/src/core/docs/adr).
_Avoid_: "structure-only" (undersells that the promise is zero-I/O, not graph-only), "offline mode" (it is a validation depth, not a run mode — `DryRun` is the orthogonal run-vs-don't axis)

**Anchor**: A structured property in a Flowthru analyzer's emitted `Diagnostic` that ties the diagnostic to a specific [[DAG]] element — a Step, Item, Edge, Flow, or Schema. Read by Tool renderers (notably the planned VSCode Editor Frontend's F2 surface) to project the diagnostic onto a DAG canvas in addition to the source-positional squiggly. Composite by design: a diagnostic may carry multiple Anchors of mixed kinds (Step + Item + Edge for a "no producer" diagnostic), and the renderer prioritizes label-keyed Anchors over type-symbol fallbacks. The contract is decided but unbuilt; its ADR is parked on the `adr/diagnostic-anchor-contract` branch rather than in [`src/core/docs/adr/`](/src/core/docs/adr), and merges only with an implementation.
_Avoid_: "tag" (Roslyn already uses `DiagnosticTag` for orthogonal concerns), "location" (Roslyn's `Location` is source-positional; an Anchor is semantic — it identifies a DAG element, not a span).

**Anchor block**: The complete set of `Flowthru.Anchor.*` property keys carried by a single diagnostic. Always uses numbered keys (`.0`, `.1`, …) even for single-anchor diagnostics — symmetry over special cases. A diagnostic's Anchor block is built via `FlowthruAnchor.Builder()` and attached at `CreateFlowthruDiagnostic` time; the extension-method pattern follows the Roslyn idiom (see `Roslyn.Diagnostics.Analyzers/Core/DiagnosticExtensions.cs`) rather than introducing a `FlowthruAnalyzer` base class.
_Avoid_: "anchor set" (suggests unordered; the numbered indices are ordered for renderer stability), "property bag" (too generic — every Roslyn diagnostic has properties; the Anchor block is the specifically-keyed subset).

**`Anchor.None` sentinel**: Explicit "this diagnostic has no DAG meaning" marker, carried as `Flowthru.Anchor.None = "true"` in lieu of any kind-keyed Anchor. Used by diagnostics about authoring shape that don't correspond to any node or edge in a Flow Dev's DAG — extension-capability mismatches, analyzer-test scaffolding, source-generator preconditions. The sentinel disambiguates *intentional* unanchorability from *forgotten* anchoring; the test convention treats a missing Anchor block (no kind-keyed entries and no sentinel) as a failure.
_Avoid_: omitting the block entirely (silent omission is ambiguous between "unanchorable" and "the analyzer author forgot"; the sentinel makes intent explicit).
