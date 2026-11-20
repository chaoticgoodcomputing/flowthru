---
status: proposed
contexts:
  - /src/core
exemplars: []
---

# Each check runs at a set of timings, declared or derived, and pre-flight depth becomes a check timing

A check ([0012](/src/core/docs/adr/0012-catalog-items-declare-checks.md)) could run at several moments: before a step's output is written, after it lands in the store, before another step reads it, at pre-flight, or on demand outside any run. These judge different data. A value in memory can pass and be stored as something that fails (CSV drops decimal precision and the null-vs-"" distinction). A uniqueness check before an *append* only sees the new rows. Raw inputs and cached outputs are never written in the run at all. And a pre-flight check on an input can be stale by the time the step reads it.

Today the only knob is run-wide: `ValidationDepth` ([ValidationDepth.cs](/src/core/Flowthru.Core/Flow/ValidationDepth.cs), [0007](/src/core/docs/adr/0007-hermetic-preflight-depth-and-structural-validation-as-data.md)) decides how many rows pre-flight inspects, for every item at once. Checks need per-check timing, without making every catalog author reason about every timing for every check.

## Decided

- **The timings are a flags enum, `CheckAt`.** `PreFlightSample` (pre-flight on a sample; formerly Shallow), `PreFlightFull` (pre-flight on every row; formerly Deep), `BeforeWrite` (the value a step returned, before save), `AfterWrite` (what the store holds after save), `BeforeRead` (what the store holds when a step loads it), `OnDemand` (`flowthru check`, run by cron or CI), and the shorthand `Promise = BeforeWrite | AfterWrite`.
- **Each check runs at a set of timings: its `at:`.** An item's checks form a checks × timings matrix that's sparse (many cells can't happen) and repetitive (most checks share a row). `at:` is a check's row. `.Checks(at: …, group: g => g.Check(…).CheckEach(…))` groups checks that share a row, so each check is still written once.
- **Without `at:`, a check is `Auto`.** The engine derives its timings from facts it already has:
  - configuration items: pre-flight;
  - items the run doesn't write: `PreFlightSample` for row checks, `PreFlightFull` for dataset checks, plus `BeforeRead`;
  - items the run writes: `BeforeWrite`, plus `AfterWrite` when the binding appends or merges, or its format loses information;
  - memory-bound items: `BeforeWrite` only, since later timings see the same immutable reference.
- **An explicit set narrows; it never forces an impossible cell.** The engine drops cells that can't happen and reports explicit requests it can't honor: `BeforeWrite`/`AfterWrite` on an item constrained `CanWrite = false` (analyzer), `PreFlightSample` on a dataset check (analyzer: a sample can show duplicates exist but never that none do), a resource check at a non-pre-flight timing (analyzer). `AfterWrite` on a memory binding collapses into `BeforeWrite`.
- **Pre-flight depth is now chosen per check.** `--depth shallow` runs the `PreFlightSample` checks, `--depth deep` runs both pre-flight tiers. The run-wide `None` and `Hermetic` rungs of [0007](/src/core/docs/adr/0007-hermetic-preflight-depth-and-structural-validation-as-data.md) stay. Configuration items' checks run at `Hermetic`: values already loaded into `IConfiguration` at host build count as in-process state. Providers that fetch lazily (such as Key Vault) stay `Shallow`.
- **Bindings declare the traits `Auto` needs.** Write mode (overwrite, append, merge) and whether the binding can stage writes (temp file then rename, transaction then commit) come from the binding description. Whether a round-trip can change values is a property of the *format*, so the format extension declares it, not the user's `.Bind`.
- **What a failure does depends on when it happens.**
  - `BeforeWrite`: the step fails and nothing is written.
  - `AfterWrite` with staged writes: the write isn't promoted.
  - `AfterWrite` without staged writes: the step fails and the item is marked invalid in the check cache ([0014](/src/core/docs/adr/0014-check-results-cached-per-fingerprint.md)). Downstream steps refuse to read it until it's rewritten and passes. The data stays in the store so it can be inspected.
  - `BeforeRead`: the consuming step doesn't run.
  - Pre-flight: the run doesn't start.

  `severity:` overrides all of these: `Warn` and `Info` failures are reported, and nothing stops.
- **Streaming and caching aren't timings.** Streaming is a mode of `BeforeWrite`/`BeforeRead` when a transfer streams: row checks run per row, dataset metrics are folds that settle at end of stream, and a streaming sink's transaction rolls back on failure. Caching is what makes a check selected at several timings run once per fingerprint ([0014](/src/core/docs/adr/0014-check-results-cached-per-fingerprint.md)).
- **Testing isn't a timing.** FUnit evaluates every check against its fixture regardless of `at:` ([0015](/src/core/docs/adr/0015-funit-item-tests.md)).
- **The resolved matrix is shown, not written.** It's three-dimensional (checks × timings × environments), because binding traits differ per environment. `flowthru catalog list --env <name>` prints it per environment.

## Public API surface (Flow / Catalog developer)

```csharp
public IItem<IEnumerable<CompanySchema>> Companies =>
  Declare(Item.Of<IEnumerable<CompanySchema>>("Companies")
    .Constrain(t => t with { CanWrite = false })
    .CheckEach(
      condition: c => c.CompanyRating.Length == 0 || Percent.IsMatch(c.CompanyRating),
      label: "rating should be a percentage or blank",
      at: CheckAt.PreFlightSample | CheckAt.BeforeRead)
    .Checks(at: CheckAt.PreFlightFull | CheckAt.BeforeRead | CheckAt.OnDemand, group: g => g
      .Check(condition: r => r.DuplicateValues(c => c.Id).MustBe(0), label: "ids should be unique")
      .Check(
        condition: r => r.InvalidValues(c => c.IataApproved, validValues: ["t", "f"])
          .MustBeLessOrEqualTo(0.1, unit: CheckUnit.Percent),
        label: "iata flag should almost always be present"))
    .Bind(b => b.Csv().AtPath("_01_Raw/Datasets/companies.csv")));

public IItem<IEnumerable<PreprocessedCompanySchema>> PreprocessedCompanies =>
  Declare(Item.Of<IEnumerable<PreprocessedCompanySchema>>("PreprocessedCompanies")
    // Auto: BeforeWrite (Parquet is lossless and overwrites).
    .CheckEach(condition: c => c.CompanyRating is >= 0m and <= 1m, label: "rating should be between 0 and 1")
    // Uniqueness is only meaningful over what's stored if a binding appends.
    .Check(
      condition: r => r.DuplicateValues(c => c.Id).MustBe(0),
      label: "ids should be unique",
      at: CheckAt.AfterWrite | CheckAt.OnDemand)
    .Bind(b => b.Parquet().AtPath("_02_Intermediate/Datasets/preprocessed_companies.parquet")));
```

## Extension surface (Extension developer)

Binding descriptions report write mode and staged-write support; format extensions report whether their round-trip is lossy. Streaming sinks ([ISupportsStreamingSink.cs](/src/core/Flowthru.Core/Data/Storage/ISupportsStreamingSink.cs)) must roll back their transaction when a check fails mid-stream.

## Core invariant (Core developer)

An explicit `at:` is a subset of the possible timings, never a superset. The engine never runs a check at a timing the item's role and binding make impossible, and reports, rather than silently ignores, an explicit request it can't honor.

## Considered options

- **Per-timing blocks** (`c.BeforeWrite(…)`, `c.BeforeRead(…)`). Duplicates any check that matters at several timings, and asks authors to decide something that depends on the binding, which now varies by environment. Grouping by *set* of timings keeps the economy without the duplication.
- **Framework-only scheduling, no `at:`.** Authors sometimes know better: an expensive check that should only run on demand, or a uniqueness check that's only meaningful after an append.
- **A stream-specific timing exposed only on streaming items.** Items aren't streaming-specific: streaming is a capability of the binding ([ISupportsStreamingView.cs](/src/core/Flowthru.Core/Data/Storage/ISupportsStreamingView.cs)) and can differ per environment. Making every dataset metric a fold makes every check streamable instead.
- **A separate configuration pre-flight tier.** Rejected in favor of the narrower Hermetic carve-out for already-loaded configuration.

## Consequences

- **Flow / Catalog developer**: most checks need no `at:`. `--depth` keeps its meaning but now selects check tiers. A failed `AfterWrite` check leaves data in place, marked invalid, rather than deleting it.
- **Extension developer**: new traits on binding descriptions and formats; streaming sinks must be transactional under checks.
- **Core developer**: a hook between a step returning and its save (for `BeforeWrite`); a scheduler that resolves `Auto` per environment; an "invalid item" state honored by readers.

## Anchor code

To be changed by the implementation:

- [src/core/Flowthru.Core/Flow/ValidationDepth.cs](/src/core/Flowthru.Core/Flow/ValidationDepth.cs) — Shallow/Deep select check tiers
- [src/core/Flowthru.Core/Data/Storage/StorageTraits.cs](/src/core/Flowthru.Core/Data/Storage/StorageTraits.cs) — write mode, staged writes
- [src/core/Flowthru.Core/Data/Storage/ISupportsStreamingSink.cs](/src/core/Flowthru.Core/Data/Storage/ISupportsStreamingSink.cs) — rollback on a failed check
- [src/core/Flowthru.Core/Data/Storage/MemoryStorageAdapter.cs](/src/core/Flowthru.Core/Data/Storage/MemoryStorageAdapter.cs) — `AfterWrite` collapses into `BeforeWrite`
