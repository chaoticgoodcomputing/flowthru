---
status: proposed
contexts:
  - /src/core
exemplars: []
---

# Catalog items can observe values with plain LINQ, without gating anything

Checks ([0012](/src/core/docs/adr/0012-catalog-items-declare-checks.md)) answer pass or fail. Teams also want to *see* things about their data every run: the mean rating, rows per location, how many blanks this batch had. Today that means a step that exists only to log, or an external profiling tool. An `Info`-severity check records an outcome, but an outcome isn't a value.

## Decided

- **Items can declare observations:** `.Observe(metric: rows => …, label: "…")`. An observation computes a value, records it, and reports it. It never passes, fails or blocks anything.
- **The metric is plain LINQ over the rows** (or over the value, for single-value items). Observations deliberately differ from dataset checks here, which must use the ODCS-named fold builder. Checks gate runs, so they must be streamable, exportable and pushable to a store. Observations gate nothing, so they get full LINQ and give up all three:
  - they aren't streamable: the engine hands each metric the loaded snapshot that checks and steps share, or a separate read; during a streamed transfer, observations run on that separate read afterwards;
  - they aren't exported to ODCS;
  - they're never pushed down to a store.
- **Observations use the same timings and cache as checks.** `at:` and `CheckAt` apply ([0013](/src/core/docs/adr/0013-check-timing.md)). `Auto` resolves to where the value describes stored data: `AfterWrite` for items the run writes (`BeforeWrite` for memory bindings), `BeforeRead` for inputs, plus `OnDemand`. Values are cached by item fingerprint ([0014](/src/core/docs/adr/0014-check-results-cached-per-fingerprint.md)), so an unchanged item reports its cached value rather than recomputing it.
- **Output goes to the run report, JSON metadata, and `flowthru check`,** which prints every observation for the selected environment. Each value is stored with its `RecordedAt`, which leaves room for checks against previous runs later; those aren't part of this decision.
- **FUnit asserts observations in the test body,** by label: `report.Observed<decimal>(label: "mean rating")`. An attribute can't carry a `decimal`.
- **The name stays "observation".** It's the clearest term for this user-facing API. Core's existing `ServiceDependency.ObservationOnly` ([0003](/src/core/docs/adr/0003-observation-only-service-refs.md): services such as `ILogger` that don't affect caching) is renamed instead, to a name describing its effect, likely `CacheNeutral`. This amends [0003](/src/core/docs/adr/0003-observation-only-service-refs.md)'s naming, not its decision.

## Public API surface (Flow / Catalog developer)

```csharp
public IItem<IEnumerable<PreprocessedCompanySchema>> PreprocessedCompanies =>
  Declare(Item.Of<IEnumerable<PreprocessedCompanySchema>>("PreprocessedCompanies")
    .Observe(metric: rows => rows.Average(c => c.CompanyRating), label: "mean rating")
    .Observe(
      metric: rows => rows
        .GroupBy(c => c.IataApproved)
        .ToDictionary(g => g.Key, g => g.Average(c => c.CompanyRating)),
      label: "mean rating by iata approval")
    .Bind(b => b.Parquet().AtPath("_02_Intermediate/Datasets/preprocessed_companies.parquet")));

public IItem<ModelMetrics> ModelMetrics =>
  Declare(Item.Of<ModelMetrics>("ModelMetrics")
    .Observe(metric: m => m.R2Score, label: "r2 score")
    .Bind(b => b.Json().AtPath("_07_ModelOutput/Datasets/model_metrics.json")));
```

## Considered options

- **Observations as metrics from the check builder** (the builder's metric without a `MustBe…` assertion). Streamable and exportable, but limited to the builder's vocabulary. Rejected: observations gate nothing, so the constraints that justify the builder for checks don't apply.
- **Value-carrying `Info` checks.** Conflates an outcome with a value; both concepts are clearer apart.
- **Leaving profiling to steps or external tools.** Steps that exist only to log clutter the DAG, and external tools don't know the catalog.
- **Renaming observations** (`.Measure`, `.Record`) to avoid the clash with `ObservationOnly`. Rejected: the user-facing name matters more than an internal one.

## Consequences

- **Flow / Catalog developer**: a place for "what does this data look like?" that's next to the item and cached for free.
- **Core developer**: observation evaluation over the shared snapshot after the check pass; storage of values alongside check results; the `ObservationOnly` rename across the step metadata generator and cache planner.

## Anchor code

To be changed by the implementation:

- [src/core/Flowthru.Core/Validation/Runtime/ServiceDependency.cs](/src/core/Flowthru.Core/Validation/Runtime/ServiceDependency.cs) — `ObservationOnly` renamed
- [src/core/Flowthru.Core/Caching/CachePlanBuilder.cs](/src/core/Flowthru.Core/Caching/CachePlanBuilder.cs) — the renamed case in cache planning
- [src/core/Flowthru.Core/Caching/CacheManifest.cs](/src/core/Flowthru.Core/Caching/CacheManifest.cs) — observed values alongside check results
