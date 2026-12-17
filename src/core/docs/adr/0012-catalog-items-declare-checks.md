---
status: accepted
contexts:
  - /src/core
exemplars:
  - /src/core/Flowthru.Core/Data/Quality/DatasetMetrics.cs
  - /src/core/Flowthru.Core/Data/Quality/BuiltinChecks.cs
  - /src/core/Flowthru.Core/Data/Quality/ResourceCheck.cs
  - /examples/starter/SpaceflightsFUnit/src/SpaceflightsFUnit/Catalogs/_01_Raw/Catalog.Raw.cs
---

# Catalog items declare checks, and built-in checks replace adapter inspection

Before this decision, Flowthru validated data at pre-flight through three adapter methods ([IStorageAdapter.cs](/src/core/Flowthru.Core/Data/Storage/IStorageAdapter.cs)): `InspectShallow` (do the declared fields exist?), `InspectDeep` (does every row deserialize?) and `InspectTarget` (can we write?). They answered "is this data shaped like the schema", never "is this data *right*". A uniqueness rule, a value range, or a tolerated rate of blanks lives in step code or nowhere. The raw `companies.csv` in the Spaceflights examples has two blank `iata_approved` values in about 10,000 rows, and the preprocessing step silently reads blank as `false`. Nothing records that assumption, so nothing would notice if it stopped holding.

Data contracts (Bitol's Open Data Contract Standard, ODCS) put quality rules next to the schema, with stable ids and standard metrics. This ADR gives catalog items the same, in a form the C# compiler and Flowthru's three error phases can use. It amends [0007](/src/core/docs/adr/0007-hermetic-preflight-depth-and-structural-validation-as-data.md): pre-flight depth stops being a property of the run and becomes a property of each check ([0013](/src/core/docs/adr/0013-check-timing.md)).

## Decided

- **Items declare checks in their builder chain.** `.CheckEach(condition: row => bool, label: "…")` checks every row independently. `.Check(condition: r => …, label: "…")` checks the dataset through a metric builder. On a single-value item, `.Check(condition: value => bool, label: "…")` checks the value.
- **Labels are Rust-style "should" sentences.** The condition comes first and the label second, like `.expect("…")` on a Rust `Option`; the label states what must be true (`"ids should be unique"`), so a failure reads as a sentence: `Companies: ids should be unique (2 rows share id 3888)`. One claim per label. Labels may be interpolated; nothing enforces their stability.
- **Ids derive from labels, and can be pinned.** The derived id is the kebab-case label (`ids-should-be-unique`), used by reports, the check cache and ODCS export. An optional `id:` pins it for checks with consumers outside the build; when ODCS export lands, an analyzer will require `id:` on exported checks.
- **Every argument is named at the call site:** `condition:`, `label:`, `at:`, `severity:`, `id:`, `ttl:`, and `group:` on `.CheckGroup(…)`. An analyzer with a code fix (FT1405) enforces at least `label:`.
- **Dataset checks use an ODCS-named metric builder, and every metric is a fold.** `r.RowCount()`, `r.NullValues(…)`, `r.MissingValues(…)`, `r.InvalidValues(…, validValues: […] | pattern:)` (a `null` isn't invalid unless `countNulls: true`), `r.DuplicateValues(…)`, with ODCS operators (`MustBe`, `MustNotBe`, `MustBeGreaterThan`, `MustBeGreaterOrEqualTo`, `MustBeLessThan`, `MustBeLessOrEqualTo`, `MustBeBetween`, `MustNotBeBetween`) and `unit: CheckUnit.Rows | Percent`. In `Percent`, equality allows a tolerance of half the last digit shown (`PercentTolerance`, 0.00005 points); that tolerance is Flowthru's choice, since ODCS defines none. A failing metric keeps at most 100 offending rows (`MetricTally.MaxOffenders`), while its count stays exact. Being folds is what lets every check run on a stream ([0008](/src/core/docs/adr/0008-streaming-reads-as-catalog-item-type.md)), export to ODCS, and later be pushed down to a store. There is deliberately no escape hatch that needs every row in memory. An analyzer (FT1401) rejects the single-value `Check(rows => …)` on a row item, which C# would otherwise accept, because no constraint can say "`T` is not `IEnumerable`".
- **Severity has three levels.** `Error` (default) fails according to the timing rules in [0013](/src/core/docs/adr/0013-check-timing.md); `Warn` reports and continues; `Info` is evaluated and recorded but never surfaced as a problem. Checks never vary by environment, severity included: volume checks that small development data can't pass are covered by testing with generated bulk data ([0015](/src/core/docs/adr/0015-funit-item-tests.md)), not by weakening the check.
- **Built-in checks replace `InspectShallow`, `InspectDeep` and `InspectTarget` as concepts.** They are opt-in anchor methods, each with its own `at:`: `.CheckExists()`, `.CheckConformsToSchema()`, `.CheckEveryRowDeserializes()` and `.CheckWriteTarget()`, with the labels `"should exist"`, `"should conform to the schema"`, `"every row should deserialize"` and `"write target should be reachable"` exposed as `const string`s on `BuiltinChecks`. An item runs only the built-ins it declares. *(2026-12-11: amended. "Should exist" is on by default; see the second amendment below.)* A catalog-free item declares them with `item.WithChecks(c => …)`. They're reported and asserted exactly like declared checks.
- **Adapters keep the probes; bindings interpret them.** The adapter answers a built-in through `IStorageAdapter<T>.ProbeSample`, `ProbeAllRows` and `ProbeWriteTarget`, because descriptions do no I/O and catalog-free items have no description. A binding contributes `StructuralChecks<T>`, the policy that turns probe errors into built-in outcomes, including warnings: drift a store tolerates, such as EF Core column facets, is reported as a `Warn` check ("column types should match the model") through `WithReadWarning` rather than failing. A hand-built item passes its structural checks to the public `Item<T>(label, adapter, structuralChecks)` constructor.
- **Built-in failures keep their pre-flight diagnostics.** A failed built-in surfaces as `MissingInput` (FT3003), `SchemaDrift` (FT3004) or `InspectionFailed` (FT3005), not as `CheckFailed` (FT3009), because those codes carry distinct remedies. The `ItemReport` still shows them as checks.
- **Checks form a prerequisite chain:** resource checks, then exists, then schema-conforms, then deserializes, then write target, then declared checks. A failed prerequisite marks the checks that depend on it **Skipped**, not Failed, so one cause doesn't produce a wall of symptoms.
- **Resource checks are contributed by bindings and run once per resource.** A check about a shared resource, such as "database should be reachable" for a `DbContext` that eight items bind to, is declared by the binding description, keyed by its `ServiceDependency` ([ServiceDependency.cs](/src/core/Flowthru.Core/Validation/Runtime/ServiceDependency.cs)). The engine dedupes by (resource, label), runs each once at the head of the chain, and reports it once with the items it affects. Resource conditions are async and limited to pre-flight and on-demand timings. Catalog developers write nothing.
- **Item schemas must be deeply immutable.** Checks and steps share loaded data, so a mutable schema would let a check (or a downstream step) change what others see. An analyzer (FT1005) makes `set;` accessors and mutable collection types on item schemas a build error, and its fix suggests `init` or a read-only collection interface (`IReadOnlyList`, `IReadOnlyDictionary`).
- **The role of a check follows from the DAG.** A check on an item the run only reads is an expectation of someone else's data; on an item it writes, a promise. Same syntax; the engine derives the role and routes failures accordingly ([0013](/src/core/docs/adr/0013-check-timing.md)).
- **Out of scope: checks across items.** Referential integrity needs several items at once. ODCS itself isolates foreign keys in `relationships` (v3.1.0+) as metadata with no defined data-level verification. They may return later as export metadata.

## Public API surface (Flow / Catalog developer)

```csharp
public IItem<IEnumerable<CompanySchema>> Companies =>
  Declare(Item.Of<IEnumerable<CompanySchema>>("Companies")
    .ReadOnly()
    .CheckExists()
    .CheckEach(
      condition: c => c.CompanyRating.Length == 0 || Percent.IsMatch(c.CompanyRating),
      label: "rating should be a percentage or blank")
    .Check(condition: r => r.DuplicateValues(c => c.Id).MustBe(0), label: "ids should be unique")
    .Check(
      condition: r => r.InvalidValues(c => c.IataApproved, validValues: ["t", "f"])
        .MustBeLessOrEqualTo(0.1, unit: CheckUnit.Percent),
      label: "iata flag should almost always be present",
      severity: CheckSeverity.Warn)
    .Bind(b => b.Csv().OnLocal(LocalRoot.Data).At("_01_Raw/Datasets/companies.csv")));

public IItem<ModelMetrics> ModelMetrics =>
  Declare(Item.Of<ModelMetrics>("ModelMetrics")
    .Check(condition: m => m.R2Score <= 1m, label: "r2 score should be at most 1")
    .Bind(b => b.Json().OnLocal(LocalRoot.Data).At("_07_ModelOutput/Datasets/model_metrics.json")));
```

## Extension surface (Extension developer)

A binding description contributes `StructuralChecks<T>`, how its adapter's probes answer the built-in checks, and, where several items share a resource, `ResourceChecks` built with `Resource.Of(dependency).Using<THandle>().Check(…)`. Sampling for pre-flight is the binding's job (first N rows, `TABLESAMPLE`); the evaluator consumes what it's given.

## Core invariant (Core developer)

Every dataset metric is a fold over rows. Adding a metric that needs the whole collection breaks streaming, export and push-down at once, and must not be done through the check builder.

## Considered options

- **Real LINQ over `IEnumerable<T>` in dataset checks.** Familiar, but needs every row in memory, can't stream, and can't be exported or pushed down. Rejected for checks; accepted for non-gating observations ([0017](/src/core/docs/adr/0017-observations.md)).
- **Friendly names mapped to ODCS on export** (`Unique`, `FractionWhere`). Rejected: two vocabularies for one concept; ODCS names are the sensible default.
- **`Expect`/`ExpectEach`.** Read as "expect that rating should be…"; with a "should" label, the method reads better as a label (`Check: ids should be unique`), and "check" is what the contracts tooling (Data Contract CLI, Soda) calls them.
- **Per-environment severity** (a severity switch, a per-environment policy, or configuration overrides). Sketched and rejected: checks are the contract, and a contract that weakens where data is small isn't one.
- **More ODCS rule metadata** (dimension, description, business impact). Rejected for now ([0016](/src/core/docs/adr/0016-catalog-metadata.md)).

## Consequences

- **Flow / Catalog developer**: data assumptions move out of step code into the item, with sentences as names. Mutable schemas stop compiling. `InspectShallow`/`InspectDeep` disappear as concepts; their results show up as built-in checks the item declares. Ordinary pre-flight now probes the write target of each output that declares `.CheckWriteTarget()`, so a file output gets a sentinel write and an S3 output a PUT and DELETE before the run.
- **Extension developer**: implement the probes and a `StructuralChecks<T>` policy and, for shared resources, resource checks, instead of `Inspect*` and registration hooks.
- **Core developer**: a check evaluator (one pass per item, row checks per row, metrics as folds), the prerequisite chain, and resource-check deduplication. [PreFlightPipeline.cs](/src/core/Flowthru.Core/Validation/PreFlight/PreFlightPipeline.cs) evaluates checks instead of calling adapter inspection.

## Amendment (2026-12-11)

Catalog-free items are gone: `ItemFactory`, `item.WithChecks(…)` and the public `Item<T>(label, adapter, structuralChecks)` constructor are retired, and every item is declared in a catalog, so its built-ins are declared on its anchor and its `StructuralChecks<T>` come from its binding. The adapter keeps the probes (`ProbeSample`, `ProbeAllRows`, `ProbeWriteTarget`): descriptions still do no I/O, and the adapter is what touches the store. A custom adapter reaches a catalog through a `StoreBinding<T, TSelf>` whose `CreateAdapter` returns it and whose `StructuralChecks` say how its probes read.

## Amendment (2026-12-11): checks are tests that stay switched on

A check is a test kept in the code beside the item it guards. It runs at build time, where FUnit's item tests feed it fixtures ([0015](/src/core/docs/adr/0015-funit-item-tests.md)), and at run time, on the real data, at every timing it is selected for ([0013](/src/core/docs/adr/0013-check-timing.md)). No environment or release turns it off. This follows *The Pragmatic Programmer* (David Thomas and Andrew Hunt, 2nd edition, the 20th Anniversary Edition, 2019) twice. Topic 25, "Assertive Programming", argues under "Leave Assertions Turned On" that testing never finds every bug and that production is where the "impossible" happens, so checks stay on once the code ships. Topic 51, "Pragmatic Starter Kit", gives Tip 94, "Find Bugs Once": once a bug is found, an automated test should catch it every time from then on. A data assumption that broke once becomes a check, and every later run checks it.

Marks treat checks as a test suite. An invalid mark lists every Error check the stored data failed, like a test report ([0019](/src/core/docs/adr/0019-durable-state-apart-from-cache-and-migrated.md)). A check added to an item is a new test, and a new test that fails is a failing test, even though the data hasn't changed: the data was already wrong, and nothing had said so. So `flowthru check` marks an item that had no mark when the stored data fails a newly added Error check, as it would for any Error failure on an item a step writes. Only a rewrite clears the mark.

## Amendment (2026-12-11): "should exist" is on by default

A missing source or configuration section must halt pre-flight, and a catalog that declares no checks used to run none, so a missing input surfaced only when a step loaded it (or, for configuration, never: a missing section bound `new T()`).

- **Every item runs "should exist" without declaring it**, at `Auto`. It resolves to a pre-flight timing only where there is stored data to probe before the run: an item the run reads without writing it, and a configuration item (at `Hermetic`). An item the run writes derives no timing for it, and an item with no `.Bind` (memory for the run) carries no default. `.CheckExists(at: …)` replaces the default's timings; `.WithoutCheckExists()` opts out, for an input another system writes after the run starts. Declaring both throws.
- **FUnit item tests run it too**, like every check the item runs, so `.CheckExists()` without `at:` restates the default exactly. FT1427 warns about it and its code fix removes it.
- **A configuration item whose section is missing fails** its load, rather than binding a default instance.
- **"Should conform to the schema" stays opt-in.** Its probe is the same sample read as "should exist", so defaulting it would cost no extra I/O, but its rule isn't uniform: an empty dataset fails it, and what "the schema" means differs per binding (HTTP, GraphQL, Google Sheets, EF Core). Options left open: default it everywhere; let a binding opt in through its `StructuralChecks<T>`; or keep it opt-in.
- **Duplicate item labels fail pre-flight** (FT3007, scope `item`), naming every `Catalog.Property` that declares the label across the registered catalogs, with an environment catalog counted for its selected environment. Labels key the dependency graph, overrides and recorded state, so two items sharing one were merged into a node only one of them described.
