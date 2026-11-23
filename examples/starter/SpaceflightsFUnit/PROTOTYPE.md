# Prototype: quality checks, item tests, binding on the item

> **Partly real.** The example builds and runs. Bindings (`Declare`, `Bind`, `UseDataRoot`) and
> row, value and dataset checks (`CheckEach`, `Check`, `DuplicateValues(…).MustBe(0)`) are real
> code; declared checks on inputs run at `--validation-depth deep`. FUnit item tests
> (`FUnitItemTests`, `[CsvFixture]`/`[JsonFixture]`, `[Fails]`) are real and run under
> `dotnet test`; their build-time analyzers (unknown label, untested check, format vs schema) are
> not built yet. Surface that later tickets add sits behind `#if FLOWTHRU_PROTOTYPE_ILLUSTRATION`,
> which no build defines: check timings (`at:`, `CheckAt`, `.Checks(at:, group:)`),
> `.Constrain` on the item anchor, and configuration bindings (`b.FromConfiguration()`). Until a configuration binding exists, the
> real `Catalog` binds its options records with the configuration item builder and takes
> `IConfiguration` from DI.

> **ADRs:** the decisions here are drafted as `src/core/docs/adr/0011`–`0017` on branch
> `adr/catalog-checks-and-binding`, held off `main` until implemented.

## Reading order

This starter shows checks, item tests, and binding in a single environment.

1. **`Data/_01_Raw/Catalog.Raw.cs`**: `Companies`, the richest example. It shows constraints,
   row and dataset checks (ODCS-named builders such as `DuplicateValues(…).MustBe(0)`) with
   explicit timings (`at:` and a `.Checks(at: …, group: …)` group), its binding, and a test class
   with CSV fixtures, including built-in check failures and the inline `Samples` form. `Reviews`
   and `Shuttles` leave timing to `Auto`. `Shuttles` is stored as Excel and tested with a CSV
   fixture.
2. **`Data/_02_Intermediate/Catalog.Intermediate.cs`**: checks on a flow *output* (promises):
   one `Auto` (resolves to `BeforeWrite`), one explicit `AfterWrite | OnDemand`. Also JSON
   fixtures, stacked fixtures, and a boundary-pinning test.
3. **`Data/Catalog.cs`**: the header comment explains binding in a single environment, plus
   the implicit in-memory binding for intermediates (see `_05_ModelInput`).
4. **`Data/Catalog.g.prototype.cs`**: hand-written stand-in for what the generator would emit,
   plus the Core types the prototype assumes (`BuiltinChecks`, `CheckAt` and the `Auto` policy,
   the ODCS-named dataset check vocabulary).
5. **`Program.cs`**: registration. `UseDataRoot(…)` plus a parameterless `RegisterCatalog<Catalog>()`.

The other catalog partials (`_03`–`_08`) are mechanical: declarations and bindings, with a few
checks where they make sense (see `ModelMetrics` for a singleton item).

### Multiple environments: `examples/advanced/SpaceflightsHybridCatalog/`

The Hybrid example adds environments to the same surface:

1. **`Data/Deployment.cs`**: an abstract `Deployment` record with nested sealed `Development`,
   `Staging`, and `Production` cases: marker records with no dependencies. A widened FT0001 plus
   a CS8509 suppressor make switches over it exhaustive (Q11, "Compile spike"); it becomes
   `union Deployment(…)` on .NET 11. Partials that switch over it add
   `using static …Deployment;`.
2. **`Data/Catalog.cs`**: the header comment explains the model:
   - `.Bind(b => …)` when an item is the same everywhere, `.Bind((env, b) => env switch { … })`
     when it differs.
   - Arms return binding *descriptions*, not adapters.
   - Values resolve from `Flowthru:Catalog:<Label>:*` first, with the code literal as the default.
3. **`Data/_02_Intermediate/Catalog.Intermediate.cs`**: `Staging or Production => b.Using<SpaceflightsDbContext>().EFCoreQuery()`
   shares an arm and stays exhaustive. The row type comes from the item, and the context
   factory comes from DI only when that arm is the selected one.
4. **`Program.cs`**:
   - The environment resolves from `--env`, then `DOTNET_ENVIRONMENT`, then
     `ASPNETCORE_ENVIRONMENT`, then `Development` (`FlowthruEnvironment.Resolve(args)`).
   - The connection string comes from `ConnectionStrings:Spaceflights`, overridable by env var.
   - `UseDataRoot(...)` and `RegisterCatalog<Catalog>().SelectEnvironment(environment)`.
   - `Staging` shows that a third environment is one `Deployment` case, one appsettings file, and an
     `or` in each divergent switch.

### What happened to binding profiles

Both examples first bound items through **profiles**: separate DI-resolved classes with one
abstract member per item (`LocalBindings`, `WarehouseBindings`, `Development`/`ProductionBindings`).
Binding on the item replaced them. The profile versions were never committed; copies are in the
session scratchpad.

- **What's gained:**
  - Each item is read in one place.
  - Adding an environment is incremental.
  - Environment cases don't drag DI into binding descriptions, so every environment's bindings
    can be listed without connecting to anything.
  - Ops get a no-rebuild override knob.
- **What's given up:**
  - Identity and storage share one expression, so a catalog file changes for more reasons.
  - Adding an environment touches every divergent item. That's deliberate: it's the "did you
    decide?" check.

## Decisions embodied

| | |
|---|---|
| **Binding on the item** | Each item declares label, type, `.Constrain`, checks, and `.Bind(…)`. Single-environment catalogs derive from `CatalogAbstract` and use `.Bind(b => …)`; multi-environment catalogs derive from `CatalogAbstract<TEnv>` and may use `.Bind((env, b) => env switch { … })`. `Catalog` has no constructor arguments. An item with no `.Bind` gets an implicit in-memory binding if it's only an intermediate (verified at hermetic pre-flight); strict mode makes a missing `.Bind` a build error. |
| **Environments** (Hybrid) | `.Bind((env, b) => env switch { … })` over a `Deployment` type. A missing environment is caught by switch exhaustiveness. Arms return inspectable descriptions; code fixes the backend, configuration supplies values. The environment resolves from `--env`, then `DOTNET_ENVIRONMENT`, then `ASPNETCORE_ENVIRONMENT`, then `Development`. |
| **Checks** | `.CheckEach(condition: row => bool, label: "…")` runs per row, so it can run on a sample. `.Check(condition: r => r.DuplicateValues(…).MustBe(0) / InvalidValues(…) / RowCount() …, label: "…")` needs the whole dataset; its builder uses ODCS metric and operator names (see the stand-in's section 5). Singleton items use `.Check(condition: value => bool, label: "…")`. Renamed from `Expect`/`ExpectEach`: with a "should" message, the method reads as a label ("Check: ids should be unique"), and "check" is the word the contracts tooling uses (Data Contract CLI, Soda). |
| **Named arguments** | Every argument at a check call site is named: `condition:`, `label:`, `at:`, `ttl:`, and `group:` on `.Checks`. The FUnit side follows suit: `[Fails(label: "…")]`, `report.Passed(label: "…")`, `report[label: "…"]`. For now this is a prototype convention; an analyzer with a code fix would enforce at least `label:` later. Line layout is left to CSharpier, which breaks a call one argument per line only when it exceeds 100 columns. |
| **Rust-style check labels** | The condition comes first and the label second, like `.expect("…")` on a Rust `Option` (the method itself is `Check`, not `Expect`; see the Checks row). The label is a literal "should" message stating what must be true (`"ids should be unique"`), so a failure reads as a sentence: `Companies: ids should be unique (2 rows share id 3888)`. Tests name a check by that exact message; the generator derives only a kebab-case id (`ids-should-be-unique`) for reports and ODCS. One claim per message: `ModelMetrics`' old `errors-non-negative` checked two things and is now two checks. Built-in checks use the same style ("should conform to the schema"). |
| **Checks supersede the pre-flight depth system** | `InspectShallow`/`InspectDeep`/`InspectTarget` become binding-provided built-in checks (`exists`, `schema-conforms`, `deserializes`, `target-reachable`), reported and asserted just like declared checks. Checks form a dependency chain: when a prerequisite fails, the checks that depend on it are **Skipped**, not Failed. Shallow and Deep become check timings (`PreFlightSample`, `PreFlightFull`) that each check opts into; `--depth shallow`/`deep` picks which pre-flight tiers run. |
| **Check timing** | Each check runs at a *set* of timings: `.Check(condition: …, label: …, at: CheckAt.AfterWrite \| CheckAt.OnDemand)`. Timings: `PreFlightSample`, `PreFlightFull`, `BeforeWrite`, `AfterWrite`, `BeforeRead`, `OnDemand` (plus the `Promise` shorthand). `.Checks(at: …, group: g => g.Check(…).CheckEach(…))` groups checks that share a set, so each check is still written once. Without `at:`, a check is `Auto`, and the engine resolves its timings from the item's role in the run, the binding's traits, and the check cache. An explicit set narrows and never forces an impossible cell: the engine drops impossible cells and reports explicit requests it can't honor (e.g. `BeforeWrite` on a `CanWrite = false` item, a sampled dataset check). Testing is not a timing: FUnit evaluates every check. See "Checks × timings" below. |
| **Streaming** | Items aren't streaming-specific: streaming is a binding capability (`.AsStream()` over `ISupportsStreamingView`; `ISupportsStreamingSink` for writes), so it can differ per environment. Whether a *check* can run on a stream is a property of the check: `CheckEach` is row-local, and every dataset check in the builder vocabulary is a fold. Dataset checks stay limited to that vocabulary, with no escape hatch that needs the whole collection in memory. If one is ever added, pre-flight rejects streamed transfers of items that use it. |
| **Check cache, TTL, CLI** | Check results are cached inside their item's cache entry. A check re-runs only when its definition changes, the item's fingerprint changes, or its optional `ttl:` expires. A check added to a cached item runs alone. `flowthru check --env <name>` evaluates checks against stored data (the `OnDemand` timing), honoring the cache. Scheduling is left to cron or CI. |
| **Out of scope: relationships** | Cross-item checks (referential integrity) are out. ODCS isolates foreign keys in `relationships` (v3.1.0+) as contract metadata and defines no data-level checking for them; its `sql` rules have no multi-object placeholder. At most, foreign keys come back later as export metadata. |
| **Item tests** | `[FUnitItemTests(nameof(Item))]` goes on a nested class. Each method names its fixture with a format attribute (`[CsvFixture]`, `[JsonFixture]`, …) Outcomes are declared Gherkin-style by exact message: `[Fails(label: "ids should be unique")]` (together, the exact failure set; none means nothing fails), `[Passes(label: "…")]` (ran and passed, for pinning boundaries), `[Skips(label: "…")]`. Built-in checks are `const string`s (`[Fails(label: BuiltinChecks.ShouldConformToSchema)]`). A method body is optional; when present it receives an `ItemReport<TRow>` for extra assertions such as `report[label: "ids should be unique"].Offenders`. Stacked fixture attributes give one test case per file. `[FUnitItemTest]` + `Evaluate(Samples.Of(…))` is the inline form, asserting by message in the body. Unknown messages fail at test time with "did you mean"; an analyzer flags them at build time and finds checks that no test fails. No `Checks.*` symbols are generated. |

## Checks × timings: theory

Every check could in principle run at every timing, so an item's checks form a matrix:
checks × timings. In practice the matrix is sparse and repetitive.

- **Sparse:** many cells can't happen. A read-only item is never written, a sample can't decide a
  dataset check, and a Memory binding's `AfterWrite` is its `BeforeWrite`.
- **Repetitive:** within an item, most checks share the same row.

The surface encodes exactly that:
- A check's `at:` set *is* its row.
- `.Checks(at, …)` groups checks with identical rows.
- `Auto` is a row derived from facts the engine already has.
- The engine strikes out impossible cells.

Strictly the matrix is three-dimensional: checks × timings × environments. Binding traits differ
per environment (lossy or not, appends or overwrites, can stage writes or not), so `Auto` and
the impossible cells resolve differently per environment. That's why the resolved matrix isn't
written in code.

It is a good thing to *show*, though. A per-environment view would make the derived behavior
visible: one row per check, one column per timing, each cell selected, unselected, or impossible.
That could be `flowthru catalog list --env <name>` output (question 16), or another view in the
JSON and Mermaid metadata the examples already generate.

## Changes from the earlier discussion (please review)

- **`[CsvFixture("…")]` instead of `[Fixture<Csv>("…")]`.** Each format extension ships its own
  attribute deriving from a common `FixtureAttribute`. Format options then become ordinary named
  properties (`[ExcelFixture("…", Sheet = "Sheet1")]`, `[CsvFixture("…", Delimiter = ';')]`), so
  the method-body escape hatch for options is no longer needed. The generator still discovers
  fixtures by base type, and the analyzer still checks format against schema.
- **`CheckEach` vs `Check` instead of overloads of one `Check`.** The name says which depth a
  check can run at, and it avoids overload ambiguity between row predicates and dataset-check
  lambdas.
- **`Declare(…)` instead of `CreateItem(anchor, bind:)`.** The binding is part of the item's
  builder chain (`.Bind(…)`), so `Declare` takes the finished item.

## Compile spike (2026-11-19)

A throwaway project with stub framework types, built on SDK 10.0.101 (`net10.0`, C# 14), checked
the riskiest parts of the surface. It also had a small analyzer project built against
Microsoft.CodeAnalysis 4.12.0, the version the repo pins.

**Compiles as designed:**

- Named arguments throughout: `.Check(condition:, label:, at:)`, `.Checks(at:, group: g => …)`,
  `report[label: "…"]` (named indexer argument), `[Fails(label: …)]`.
- `[CallerArgumentExpression]` captures the condition's source text exactly
  (`r => r.DuplicateValues(c => c.Id).MustBe(0)`), so the check-cache hash (question 28) needs no
  generator.
- No overload ambiguity between the single-value `Check(T => bool)` and the dataset
  `Check(metrics => assertion)`. Instance methods are tried first, and a lambda body that uses
  `DuplicateValues` doesn't bind to the single-value form.
- `.Csv()` constrained to `IFlatSchema` through a C# 14 extension block: a nested schema is a
  compile error (CS0311).
- A protected static `Item` property on `CatalogAbstract<TEnv>` shadows the static `Item` class
  inside derived catalogs, so `Item.Of<T>(…)` returns an environment-aware anchor with no change
  at the call site.
- `using static …Deployment;` brings nested environment cases into scope, so arms read
  `Development =>`, not `Deployment.Development =>`.
- Switch arms returning different binding types (`FileBinding`, `EFCoreBinding`) are target-typed
  to `IBinding<T>`.
- `.Observe(metric: rows => rows.CountBy(…).OrderByDescending(…).Take(10), …)`.

**Found and fixed in the spike:**

1. **`b.EFCoreQuery<SpaceflightsDbContext>()` doesn't compile.** Explicit type arguments on a
   C# 14 extension-block member must include the block's type parameters too
   (`EFCoreQuery<PreprocessedCompanySchema, SpaceflightsDbContext>()`), which defeats inference.
   *Fix (applied to the Hybrid prototype):* a Core-defined, service-agnostic step, `b.Using<TService>()`, carries the service type as
   a value. The EFCore extension block then targets `ServiceBinding<IEnumerable<TRow>, TContext>`,
   so `b.Using<SpaceflightsDbContext>().EFCoreQuery()` infers everything. This matches the resource
   check sketch's `.Using<…>()`.
2. **Checks followed by a two-argument `Bind` lost the environment.** With separate
   environment-aware and environment-unaware anchor types, `.CheckEach(…)` returned the unaware
   one and `.Bind((env, b) => …)` disappeared. *Fix (recorded in the stand-in's builder surface):* one anchor type, `ItemAnchor<T, TEnv>`.
   Single-environment catalogs get `TEnv = SingleEnvironment` from the static `Item.Of<T>`, and
   every check and bind method returns the same anchor type.

**Found, needs an analyzer:**

3. **The "dataset checks are folds" rule isn't enforced by types.** On a row item,
   `.Check(condition: rows => rows.Count() > 0, …)` compiles through the single-value overload,
   which is exactly the in-memory LINQ check we ruled out. C# can't constrain `T` to "not
   `IEnumerable`". *Fix:* an analyzer error on the single-value `Check` when `T` is
   `IEnumerable<…>`, pointing at `CheckEach` or a dataset metric.
4. **A two-argument `Bind` compiles on single-environment catalogs** (`env` is
   `SingleEnvironment`). Harmless, but noise. *Fix:* an analyzer warning, or hide the overload
   from IntelliSense with `[EditorBrowsable(Never)]` on single-environment anchors.

**The net10 environment path needs a suppressor, and it works:**

5. **CS8509 fires on every `Bind` switch over the record hierarchy, even when every case is
   handled.** C# can't know an abstract record is closed. That's why existing closed sums in Core
   end with `_ => throw …`, and with that arm a forgotten environment is silent. So CS8509 can't be
   promoted to an error, and on its own the record hierarchy doesn't give union-like exhaustiveness.
   *Fix, verified in the spike:* a Roslyn `DiagnosticSuppressor` paired with FT0001's analysis.
   The spike's analyzer:
   - **reports a missing case as an error** (`SPK0001: Switch over 'Deployment' does not handle:
     Staging`), with or without a `_` arm;
   - **suppresses CS8509** on switches over a closed sum when every case is handled.

   With both, users write no `_` arm and get the same compile-time behavior C# unions will give.
   The suppressor only reads FT0001's existing heuristic (an abstract record with nested sealed
   record cases), so widening FT0001 (question 11) means adding a suppressor next to it. The same
   suppressor would also remove the `_ => throw` arms from Core's own closed sums.

## Metadata

Decided in a one-at-a-time round on 2026-11-19 (closes questions 19 and 23).

| Field | Decision |
|---|---|
| **Check `severity:`** | Three levels. `Error` (default) fails according to the timing rules; `Warn` reports and continues; `Info` is evaluated and recorded but never surfaced as a problem. |
| **Check dimension** | Not included. ODCS's quality dimensions didn't earn their keep. |
| **Check description** | Not included. The label is the description. |
| **Check business impact** | Not included. |
| **Check custom properties** | Not yet. Checks have `condition`, `label`, `id`, `at`, `ttl`, `severity`. |
| **Item description** | The item's `/// <summary>` XML doc comment, lifted into metadata by the generator. |
| **Item custom metadata** (owner, classification, …) | Custom XML doc elements on the catalog property (`/// <owner>data-platform</owner>`), lifted into metadata and exported as ODCS `customProperties`. A separate, optional analyzer package can enforce conventions, such as "every item has an `<owner>`". |
| **Item status** | Not included. C# `[Obsolete]` on the catalog property covers deprecation. |
| **Version** | Deferred to ODCS export, where the exported contract is versioned. |
| **Field-level metadata** (classification, PII, business names) | Later, on the schema record's properties, since schemas are the source of truth for fields. |
| **"Observation" naming** | `.Observe(…)` keeps the name: it's the clearest term for a user-facing API. Core's existing `ServiceDependency.ObservationOnly` (`src/core/docs/adr/0003`, services such as `ILogger` that don't affect caching) gets renamed instead, as part of the implementation; a name describing its effect, such as `CacheNeutral`, is the likely candidate. |
| **Authoritative definitions** (ODCS's link to ontologies such as Apache Ossie) | On newtypes: a `Definition` property on `[FlowthruColumn]` at the newtype's declaration site. Every field typed with that newtype (e.g. `CompanyId`) inherits the definition, so semantics attach to the concept, not to each field. |

```csharp
/// <summary>Raw company records.</summary>
/// <owner>data-platform</owner>
public IItem<IEnumerable<CompanySchema>> Companies => …

[FlowthruColumn(typeof(string), Definition = "https://ontology.example/CompanyId")]
[SerializedLabel("id")]
public required CompanyId Id { get; init; }
```

## Open questions

All questions were taken through a Q&A round on 2026-11-19; each now carries a **Decided (Q&A)**
line. Still to come:

- ~~**9, 21, 36:** sketch and decide.~~ Done; see each question.
- ~~**19 + 23:** a one-at-a-time round on check metadata and item governance metadata.~~ Done;
  see "Metadata" below and new question 36.
- ~~**18:** apply the ODCS-named dataset builders to the prototype.~~ Done.
- ~~**Q8:** move the examples from `ASPNETCORE_ENVIRONMENT` to `DOTNET_ENVIRONMENT`.~~ Done.
- ~~Convert the starter from profiles to binding on the item.~~ Done.

1. ~~**How verbose profiles are.**~~ *Superseded by binding on the item (Hybrid).* Abstract members give compile-time completeness, but every
   override repeats the item type twice (IDE "implement abstract class" writes the stubs). The
   alternative is a builder, `Configure(bind => bind.Item(c => c.Companies).Csv()…)`: much
   terser, with completeness checked by an analyzer or hermetic pre-flight instead of the
   compiler.
2. **Fraction checks on small fixtures are coarse.** One blank in an 8-row fixture is 12.5%, so
   `companies_blank_iata.csv` proves the check fails in the right direction, but it can't pin the
   0.1% threshold. Testing thresholds probably calls for generated fixtures
   (`Samples.Generate(2000, …)`), not files.

   **Decided (Q&A):** Add FUnit in-memory data helpers, bring-your-own style: inline tests accept any `IEnumerable<TRow>` (Bogus, AutoFixture, hand-written). FUnit adds only `Samples.FromFixture(…).Append(…)/.Change(…)` (changes via `with`) and `Samples.Generate(n, i => …)` for volume. Property-based item tests (generate many inputs, shrink to a minimal failing row) come later as an optional CsCheck adapter package.
3. **Checks on outputs at runtime.** *Now split by timing:* a `BeforeWrite` failure fails the step
   and nothing is written; an `AfterWrite` failure needs one of the options below unless the
   binding can stage writes; a `BeforeRead` failure stops the consumer.
   After a step saves, a broken promise has to do *something*:
   fail the step, quarantine the write, or warn. Not covered here.

   **Decided (Q&A):** Default is fail the step and mark the item invalid in the check cache; downstream steps refuse to read it until it's rewritten and passes, and the bad data stays on disk for inspection. A `severity:` argument on `Check`/`CheckEach` overrides this (see 19).
4. **Evaluation cost.** The plan is one pass per item, feeding every check. `DuplicateValues` keeps a
   set of every key it has seen, which is fine for fixtures and questionable for a billion-row
   table. Pushing checks down into the store (SQL, DuckDB) would be a later optimization and
   would need equivalence tests.

   **Decided (Q&A):** Exact in-memory evaluation for v1. Push-down to the store (SQL, DuckDB) is a later optimization with equivalence tests.
5. **`.Constrain` meets the binding.** Identity says `CanWrite = false`; a binding declares what
   it can actually do. Checking that the binding satisfies the identity's constraints seems
   like a hermetic pre-flight check, replacing today's construction-time one-way ratchet.

   **Decided (Q&A):** Constraints are requirements on the binding. A hermetic pre-flight check fails if the selected environment's binding can't satisfy them. This replaces the construction-time ratchet.
6. **Who samples at `PreFlightSample`** (formerly Shallow)**.** The binding (first N rows, `TABLESAMPLE`, …) or the evaluator?

   **Decided (Q&A):** The binding takes the sample (first N rows for files, `TABLESAMPLE` for SQL); the evaluator consumes what it's given.
7. **Fixtures vs the "ignore generated data" convention.** Every example's `.gitignore` ignores
   `Data/**` except schemas, catalogs, and raw datasets. Fixtures next to the catalog partials
   needed a new un-ignore rule, and the `dotnet new` template would need one too.

   **Decided (Q&A):** Un-ignore `Data/*/Fixtures/` in every example's `.gitignore` and in the `dotnet new` templates.
8. ~~**How profiles get selected.**~~ *Hybrid answers this: one mechanism,
   `SelectEnvironment(name)` matched against `Deployment` case names, with no-match as a hermetic
   pre-flight failure. Q&A: a CLI `--env` flag wins, then `DOTNET_ENVIRONMENT`, then (for
   hosts embedding ASP.NET Core) `ASPNETCORE_ENVIRONMENT`, then `Development`. The examples should
   use `DOTNET_ENVIRONMENT`.* Original question: The starter registers one unnamed default plus a named
   profile picked by CLI or env var. Hybrid registers two named profiles and calls
   `SelectBindings(environment)`. Should it be one mechanism? Should ASPNETCORE_ENVIRONMENT /
   DOTNET_ENVIRONMENT be the built-in default selector? What happens when the name matches
   no profile? (Probably a hermetic pre-flight failure.)
9. **Context-wide checks contributed by bindings.** `VerifyEFCoreConnection` /
   `VerifyEFCoreConfiguration` check a whole DbContext, while built-in checks belong to one item.
   Eight items on one context shouldn't mean eight connection probes, so bindings need a way
   to share a check (keyed by `ServiceDependency`, perhaps).

   **Decided:** Dedupe by dependency, as sketched in `examples/advanced/SpaceflightsHybridCatalog/Sketches/ResourceChecks.sketch.cs`. Catalog developers write nothing; binding descriptions contribute `ResourceChecks` keyed by `ServiceDependency`; the engine dedupes by (resource, label), runs them first in the prerequisite chain, and marks dependent items Skipped on failure. Resource conditions are async and limited to pre-flight and `OnDemand`. Catalog-declared resource checks are left out until needed.
10. **Environment lifecycle.** Hybrid still runs `EnsureCreated()` in `Program.cs` (keyed on a connection string being present)
    before pre-flight. That could be a resource owned by the binding or environment (acquired before pre-flight),
    replacing today's `CatalogAbstract.Resource`, which no longer fits now that the Catalog
    holds no connections.

### From the design panel (Kedro and ODCS reviewers)

    **Decided (Q&A):** The host's job (`Program.cs`, migrations). Bindings stay pure descriptions. Remove `CatalogAbstract.Resource`.

**Binding**

11. **Union adoption and compiler behavior.**
    - Unions need C# 15 / .NET 11. The repo is on SDK 10, so moving is its own decision; until
      then, an analyzer checks exhaustiveness.
    - That analyzer mostly exists already: **FT0001** (`ClosedSumExhaustivenessAnalyzer` in
      `src/core/Flowthru.Core.SourceGenerators/Algebra/`) reports non-exhaustive switches over
      Flowthru's closed sums. Its heuristic only recognizes an abstract record with nested
      `sealed record` cases, so either `Deployment` takes that shape (`Deployment.Development`,
      …) or FT0001 is widened to user-declared environment types (e.g. any `TEnv` used in
      `CatalogAbstract<TEnv>`). It also covers only switch *expressions*, which is what `Bind`
      arms are.
    - A missing case is a warning, and we need its diagnostic ID before we can promote it.
    - It's untested whether CS8655 (no `null` arm) fires on every `Bind` switch.
    - It's unknown whether `where TEnv : IUnion` works as a constraint.

    **Decided (Q&A):** Ship on net10 with `abstract record Deployment` plus nested sealed cases, and widen FT0001 to recognize user environment types. Switch to `union` when the repo moves to .NET 11. **Spike:** this also needs a `DiagnosticSuppressor` for CS8509 next to FT0001, verified to work; see "Compile spike".
12. **The configuration-override convention.**
    - The key shape is `Flowthru:Catalog:<Label>:<Key>`. Each binding kind needs a defined set of
      keys (Path, Sheet, Table, …).
    - Labels must be valid configuration keys.
    - Should an override pre-flight warn when it shadows a code literal?
    - How do overrides interact with FUnit, where they should probably be ignored?

    **Decided (Q&A):** Keyed by label: `Flowthru:Catalog:<Label>:<Key>`. An analyzer requires labels to be valid configuration keys. FUnit ignores overrides.
13. **Credentials.** Hybrid only shows a connection string via env var. Should Flowthru have a
    credentials-by-name concept like Kedro's `credentials.yml`, or lean entirely on
    `IConfiguration` (user-secrets, Key Vault providers)?

    **Decided (Q&A):** No Flowthru credentials concept. Secrets come from `IConfiguration` providers (env vars, user-secrets, Key Vault).
14. **Naming-convention bindings.** Most file bindings follow
    `<layer>/Datasets/<snake_label>.<ext>`. Kedro's dataset factories remove that boilerplate. A
    catalog-level convention (`b.Parquet().ByConvention()`) would make many arms one-liners.

    **Decided (Q&A):** Not planned for now.
15. **An implicit in-memory default.** Kedro gives unregistered items a MemoryDataset. Requiring
    `.Bind(b => b.Memory())` keeps the compile-time "unbound" check. A middle ground: implicit
    Memory for items that are only ever intermediate, with a strict mode.

    **Decided (Q&A):** Planned: items used only as intermediates get an implicit in-memory binding without `.Bind`, with a strict mode that requires explicit binding.
16. **A resolved-catalog report.** `flowthru catalog list --env <name>` should print every item's
    binding and checks for an environment, with the same data in the JSON/Mermaid metadata. This
    is cheap once bindings are descriptions, and it answers "where does X live in prod?"

    **Decided (Q&A):** Surface first as `flowthru catalog list --env <name>` in the CLI. JSON/Mermaid metadata can follow.
17. **Versioned datasets and load-version pinning** (Kedro's `versioned: true`,
    `--load-versions`). Not covered.

    **Decided (Q&A):** Out of scope for the checks/binding work; track separately (it overlaps with caching).

**Checks and contracts**

18. **A structured check vocabulary.**
    - Add first-class builders for the ODCS library metrics (`NullValues`, `DuplicateValues`,
      `InvalidValues(validValues | pattern)`, `RowCount`) with ODCS operators (`mustBe`,
      `mustBeLessThan`, `mustBeBetween`) and `unit` (rows or percent).
    - Keep `CheckEach`/`Check` lambdas as the escape hatch.
    - Structured checks can be exported to ODCS and pushed down to SQL (which bears on question 4);
      lambdas export only as `type: custom`.

    **Decided (Q&A):** Adopt structured dataset-check builders that use ODCS terminology by default (null values, duplicate values, invalid values, row count, with ODCS-style operators and units). They're incremental, so they keep streaming, export and push-down possible. `CheckEach` lambdas export as `type: custom`. Applied to the prototype: `DuplicateValues(…).MustBe(0)`, `InvalidValues(…, validValues: […]).MustBeLessOrEqualTo(0.1, unit: CheckUnit.Percent)`, `RowCount().MustBeGreaterThan(0)`.
19. **Check metadata.** `Severity`, `Dimension`, `Description`. Severity is also the natural
    answer to question 3 (fail, quarantine, or warn on a broken output promise).

    **Decided (Q&A):** `severity:` with levels `Error` (default), `Warn`, `Info`. Other check metadata was taken through the one-at-a-time round; see "Metadata".
20. **Expectations on inputs vs promises on outputs.** A check on an item the flow only reads
    (e.g. raw `Companies`) is an expectation of someone else's data; a check on an item it writes
    is its own promise. They probably want different verbs or routing: an upstream breach blocks
    the run, a broken promise follows severity. Should an input be able to reference an upstream
    ODCS file as its contract?

    **Decided (Q&A):** No different syntax. The engine derives the role (read, written, or both) from the DAG and routes failures accordingly.
21. **Per-environment checks.** Thresholds stay environment-agnostic. Volume checks (`RowCount`)
    on small dev data are the real exception. Allow per-environment severity or enablement at
    most, never a switch inside `Check`.

    **Decided:** Never. Checks, including severity, are identical in every environment. Volume-style checks are covered by testing with generated bulk data (`Samples.Generate`, question 2), not by weakening them where data is small. The options considered (per-check severity switch, per-environment policy, configuration overrides) are kept in `examples/advanced/SpaceflightsHybridCatalog/Sketches/PerEnvironmentChecks.sketch.cs`.
22. **ODCS export, and later import.**
    - Generate a `.odcs.yaml` per item or catalog at build time: schema from the record types,
      quality from the structured checks, `servers` from the binding descriptions of every
      environment.
    - `datacontract lint` and `breaking` then work on generated files committed to git.
    - Import (ODCS to C# scaffolding for upstream inputs) comes second, and lossless round-tripping
      shouldn't be promised.

    **Decided (Q&A):** Plan for export, defer building it. Keep the design export-friendly (stable ids, inspectable bindings); `flowthru contract export` comes later, import after that, with no round-trip promise.
23. **Governance metadata.**
    - Minimal fields on items: owner, version, status, freshness SLA.
    - Everything else (classification, `authoritativeDefinitions`, support, roles) passes through
      as `customProperties` to export.
    - Is contract versioning per item or per catalog?

    **Decided (Q&A):** See "Metadata": XML doc comments for descriptions and custom metadata (owner, …), no status, version deferred to export, authoritative definitions on newtypes.

**Check labels**

24. **Message stability vs id stability.**
    - Deriving the kebab-case id from the message means rewording a message renames the check.
      Tests that name it fail (analyzer at build time, FUnit at test time), and a code fix
      updates them. That's fine.
    - Anything outside the build that keys on the id breaks silently: ODCS `quality[].id`, result
      history, suppressions.
    - Option: an optional pinned id (`.Check(…, "…", id: "ids-unique")`) for checks that have
      external consumers, with an analyzer requiring it once a contract is exported.

    **Decided (Q&A):** Optional `id:` argument pins a check's id; without it, the id is derived from the label. An analyzer requires `id:` once ODCS export is enabled.
25. ~~**Long constant names.**~~ *Resolved: no constants are generated. Tests name checks by
    exact message (`[Fails(label: "…")]`), validated at test time and by an analyzer.*
26. **Messages that interpolate.** Rust's `expect` takes a fixed string, and the failure detail
    ("2 rows share id 3888") comes from the check. Keep messages constant (they're identifiers)
    and put all dynamic detail in the check's own offender report.

    **Decided (Q&A):** Interpolated labels are allowed, with no analyzer enforcing stability. Where a label varies, the optional `id:` (24) is what keeps a check identifiable.

**Mutation**

27. **Can mutation leak into or out of checks?** Yes, in four ways, from most to least likely:
    - **Data changes between the check and the step that uses it.**
      - *Re-reading lazy data:* `IEnumerable<T>` items can be lazy (EFCore, streaming readers).
        If checks enumerate once and the step enumerates again, those are two separate reads.
        Concurrent writes, a replaced file, or a query without `ORDER BY` can give the step rows
        no check saw, and a read-once stream comes back empty the second time.
      - *Pre-flight timing:* input checks run at pre-flight, before the run starts. Externally
        owned raw inputs can change before the step loads them.
    - **A check mutates the row it's checking.** The examples' `init`-only records make
      `c => { c.Id = "x"; … }` a compile error, but only by convention.
      - A schema can be a class with `set;`.
      - An `init`-only record can still hold a mutable collection. `ModelOptions.Features` is a
        list, so `o => { o.Features.Clear(); return true; }` compiles.
      - With one pass feeding every check (question 4), one check's side effect changes what
        later checks see, and then what the step sees.
    - **A downstream step mutates data after its output checks passed.**
      `MemoryStorageAdapter` stores and returns the same reference. A downstream step that
      mutates a mutable member breaks the promise for every later reader, and the check result
      never changes. This hazard exists today, but checks now claim guarantees it can quietly
      void.
    - **Shared test fixtures.** A shared `Samples.Of(…)` instance mutated by a misbehaving
      check leaks into other tests. Minor.

    Candidate mitigations:
    - **Make item types deeply immutable, enforced at build time.** Flag item schemas with `set;`
      accessors or mutable collection types, and suggest `IReadOnlyList`/`ImmutableArray`.
      Schemas are already generated `partial record`s. This closes the last three cases for the
      common path.
    - **Load once at runtime.** Checks and the consuming step share one materialized snapshot,
      never two reads. This costs memory on large items (question 4).
    - **Fingerprint between pre-flight and load.** Record `ISupportsFingerprint` when pre-flight
      checks an input; compare when the step loads; re-run checks or fail if it changed.
      *Now subsumed by the check cache (see the "Check cache, TTL, CLI" decision): a
      `BeforeRead` check re-runs exactly when the fingerprint has changed.*
    - **Not expression trees just to force purity.** They forbid assignments, but they reject
      pattern matching (`c.CompanyRating is >= 0m and <= 1m` stops compiling) and still allow
      mutating calls like `.Clear()`. Immutable types are the stronger and cheaper guarantee.
      For export and SQL push-down, use the structured builders from question 18 instead.

    **Decided (Q&A):** Enforce immutability of item schemas as a **build error**: an analyzer rejects `set;` accessors and mutable collection types, suggesting `init`, `IReadOnlyList` or `ImmutableArray`.

**Timing and caching**

28. **What counts as a check's definition, for caching.**
    - The definition hash combines the message with the predicate's source text, captured at the
      call site with `[CallerArgumentExpression]`, so no generator is needed.
    - Its blind spot is code the predicate *calls*, such as the `Percent` regex. Should the hash
      also include the catalog assembly's version (coarse, invalidates every check), or should
      users be able to pin an explicit version?
    - Implementation: bump `CacheManifest` to v3, with entries like
      `Items[label].Checks[kebab-id] = { DefinitionHash, ItemFingerprint, Outcome, RecordedAt }`.
      Only passes are reused; failures are recorded for reporting. Items without fingerprints
      (Memory, some direct adapters) always re-run their checks, like `StepUncacheableReason` for
      steps.

    **Decided (Q&A):** Hash the label and the condition's source text only, and accept the blind spot for code the condition calls. `--force` on the CLI re-runs everything.
29. **Binding traits that `Auto` needs.**
    - Write mode: overwrite, append, or merge.
    - Whether the binding loses information (CSV drops decimal precision and null vs "").
    - Whether it can stage writes (temp file then rename, transaction then commit), which turns
      `AfterWrite` into a gate.
    - Store-enforced constraints (an EF key on `Id`), which could make a check redundant at
      `AfterWrite`. That's a binding fact, not a reason for per-environment `at:`.

    **Decided (Q&A):** Bindings declare **write mode** (overwrite, append, merge) and **staged writes**. **Lossiness** is a property of the *format*, so it comes from the format extension (e.g. CSV), not from the user's `.Bind`. Store-enforced keys are not planned for now.
30. **Configuration checks and Hermetic.**
    - Configuration items resolve from `IConfiguration` without touching a store, so their checks
      could run at the Hermetic stage and catch a bad `appsettings.json` on a machine with no
      environment.
    - But Hermetic's definition excludes state that differs between environments, which is
      exactly what configuration is, and providers like Key Vault reach outside the process.
    - Carve out "values already loaded into `IConfiguration`", or give configuration checks
      their own pre-flight tier?

    **Decided (Q&A):** Carve out values already loaded into `IConfiguration` at host build as hermetic, so configuration checks run at the Hermetic stage. Providers that fetch lazily (e.g. Key Vault) stay Shallow.
31. **Freshness.** "Should be updated within 24 hours" is about item metadata (last write time),
    not row values, so a predicate over `T` can't express it. A built-in metadata check
    (`.Fresh(within: …)`) would be evaluated `OnDemand` and at pre-flight. `ttl:` is the
    different case of a predicate whose result depends on more than the data.

    **Decided (Q&A):** Expose item metadata to dataset conditions (e.g. `r => r.LastWritten …`), so freshness is just another check rather than a separate built-in.
32. **Sampled dataset checks.** A sample gives one-sided evidence: it can prove `DuplicateValues` is above zero or
    `RowCount()` is above zero, but not the reverse. For now, `PreFlightSample` is limited to
    `CheckEach`. A later version could allow dataset checks there and report only their
    conclusive outcomes.

    **Decided (Q&A):** `PreFlightSample` is limited to `CheckEach`; requesting it for a dataset check is an analyzer error. Revisit later.

**Surface details**

33. **The name `condition:`.** It's a placeholder that covers both shapes the argument takes: a
    plain predicate (`c => c.Price >= 0m`) and a dataset builder (`r => r.DuplicateValues(…).MustBe(0)`), where
    `predicate:` would be wrong. Alternatives: `that:` (reads "check that …"), `rule:`, `assert:`.

    **Decided (Q&A):** Keep `condition:`.
34. **How analyzers find checks.** The "unknown label" and "check with no failing test"
    analyzers have to discover `.Check`/`.CheckEach` calls in item declarations. Checks built in
    shared helper methods can't be attributed to an item. Should that be a diagnostic ("declare
    checks inline in the item"), or should the analyzers go quiet for those items and leave
    FUnit's test-time validation as the backstop?

    **Decided (Q&A):** Allow checks in shared helpers. Where the analyzer can't attribute checks to an item, it skips label validation for that item; FUnit's test-time "did you mean" remains the backstop.
35. **Empty test bodies.** Declarative item tests (`[CsvFixture]` + `[Fails]`) still need a `{ }`
    body, because C# requires one. Leave it, or find a shape (a FUnit attribute on the class,
    say) that drops it?

    **Decided (Q&A):** Leave the empty `{ }` body.

**Observations**

36. **Observations: computed values, not pass/fail.** `Info` severity raised the idea of
    free-form queries over the data that report a value each run, such as "mean rating" or "rows
    per company location". This could be a non-asserting `.Observe(…)` or `Info` checks that carry
    a value. It needs its own design pass:
    - Can arbitrary LINQ over rows run on a stream? The dataset check builder can, because every
      metric is a fold.
    - How do observations interact with the check cache?
    - Where does the output go: run report, metadata, CLI?
    - Does a history of values over runs feed trend checks?

    **Decided:** As sketched in `Sketches/Observations.sketch.cs`, with plain LINQ as the metric:
    `.Observe(metric: rows => rows.Average(c => c.CompanyRating), label: "mean rating")`.
    Observations record values (not outcomes), cache by fingerprint, use the same `at:` timings,
    and are asserted in FUnit test bodies (`report.Observed<T>(label: …)`). Because they never
    gate, they give up what checks need: they aren't streamable (they run on the loaded snapshot
    or a separate read), aren't exported to ODCS, and aren't pushed down to a store. Dataset
    *checks* keep the ODCS-named fold builder.

## Found in the real data while writing checks

`companies.csv` has two blank `iata_approved` values in about 10k rows, and
`PreprocessCompaniesStep` silently reads blank as `false`. The
"iata flag should almost always be present" check documents and bounds that. It's a small
example of a check turning an implicit assumption into a verified one.
