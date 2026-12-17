---
status: accepted
contexts:
  - /src/core
exemplars:
  - /src/core/Flowthru.Core/Data/Quality/CheckAt.cs
  - /src/core/Flowthru.Core/Step/StepOutputs.cs
  - /src/core/Flowthru.Core.SourceGenerators/Catalog/CheckTimingAnalyzer.cs
  - /examples/starter/SpaceflightsFUnit/src/SpaceflightsFUnit/Catalogs/_02_Intermediate/Catalog.Intermediate.cs
---

# Each check runs at a set of timings, declared or derived, and pre-flight depth becomes a check timing

A check ([0012](/src/core/docs/adr/0012-catalog-items-declare-checks.md)) could run at several moments: before a step's output is written, after it lands in the store, before another step reads it, at pre-flight, or on demand outside any run. These judge different data. A value in memory can pass and be stored as something that fails (CSV drops decimal precision and the null-vs-"" distinction). A uniqueness check before an *append* only sees the new rows. Raw inputs and cached outputs are never written in the run at all. And a pre-flight check on an input can be stale by the time the step reads it.

Before this decision the only knob was run-wide: `ValidationDepth` ([ValidationDepth.cs](/src/core/Flowthru.Core/Flow/ValidationDepth.cs), [0007](/src/core/docs/adr/0007-hermetic-preflight-depth-and-structural-validation-as-data.md)) decided how many rows pre-flight inspected, for every item at once. Checks need per-check timing, without making every catalog author reason about every timing for every check.

## Decided

- **The timings are a flags enum, `CheckAt`.** `PreFlightSample` (pre-flight on a sample; formerly Shallow), `PreFlightFull` (pre-flight on every row; formerly Deep), `BeforeWrite` (the value a step returned, before save), `AfterWrite` (what the store holds after save), `BeforeRead` (what the store holds when a step loads it), `OnDemand` (`flowthru check`, run by cron or CI), and the shorthand `Promise = BeforeWrite | AfterWrite`.
- **Each check runs at a set of timings: its `at:`.** An item's checks form a checks × timings matrix that's sparse (many cells can't happen) and repetitive (most checks share a row). `at:` is a check's row. `.CheckGroup(at: …, group: g => g.Check(…).CheckEach(…))` groups checks that share a row, so each check is still written once.
- **Without `at:`, a check is `Auto`.** The engine derives its timings from facts it already has: *(2026-12-11: amended. `Auto` is a flag that combines with others; see the amendment below.)*
  - configuration items: pre-flight;
  - items the run doesn't write: `PreFlightSample` for row checks, `PreFlightFull` for dataset checks, plus `BeforeRead`;
  - items the run writes: `BeforeWrite`, plus `AfterWrite` when the binding appends or merges, or its format loses information;
  - memory-bound items: `BeforeWrite` only, since later timings see the same immutable reference.
- **An explicit set narrows; it never forces an impossible cell.** The engine drops cells that can't happen and reports explicit requests it can't honor: `BeforeWrite`/`AfterWrite` on an item declared `.ReadOnly()` (analyzer; it read `.Constrain(t => t with { CanWrite = false })` until 2026-12-11), `PreFlightSample` on a dataset check (analyzer: a sample can show duplicates exist but never that none do), a resource check at a non-pre-flight timing (analyzer). These are FT1403, FT1402 and FT1404; a grouped check whose `at:` shares no timing with its group's is FT1409. `AfterWrite` on a memory binding collapses into `BeforeWrite`.
- **Built-in checks only take pre-flight and on-demand timings.** They probe the store, so `BeforeWrite` and `AfterWrite` never apply to them (FT1407 reports an explicit request). Under `Auto`, exists, conforms and write target run on the pre-flight sample and deserializes on the full tier; on an item the run writes, the read-side built-ins run on demand, since the data they would judge isn't there before the run. *(2026-12-11: amended. They derive no timing there; `at: CheckAt.Auto | CheckAt.OnDemand` asks for on demand.)* A memory item the run doesn't write is probed like a stored input: whatever the host put there is there to judge.
- **Pre-flight depth is now chosen per check.** `--depth shallow` runs the `PreFlightSample` checks, `--depth deep` runs both pre-flight tiers, built-ins included. The run-wide `None` and `Hermetic` rungs of [0007](/src/core/docs/adr/0007-hermetic-preflight-depth-and-structural-validation-as-data.md) stay. Configuration items' checks run at `Hermetic`: values already loaded into `IConfiguration` at host build count as in-process state. Providers that fetch lazily (such as Key Vault) should stay `Shallow`; Flowthru can't yet tell them apart, so every configuration item's checks run at `Hermetic`. *(2026-12-11: the flag is `--validation-depth`; `--depth` was never accepted.)*
- **Bindings declare the traits `Auto` needs.** Write mode (overwrite, append, merge) and whether the binding can stage writes (temp file then rename, transaction then commit) come from the binding description (`BindingTraits`). A staged file write goes to a hidden `.{name}.flowthru-staged-{guid}` file, and pre-flight sweeps leftovers of a crashed run (non-dry runs only) *(2026-12-11: and with validation off, `--depth none`, the sweep still runs before a run that writes.)*. Whether a round-trip can change values is a property of the *format*, so the format extension declares it, not the user's `.Bind`. *(2026-12-11: amended. Whether a binding stages is no longer a `BindingTraits` flag: it stages when its format implements `IStagedWriteBinding<T>` on a medium that implements `IStagingMedium`, as recorded in [0020](/src/core/docs/adr/0020-binding-capabilities.md). A store can still refuse at run time through `ISupportsStagedWrite.CanStage`, for example an EF Core context that isn't relational.)* *(2026-12-11: amended. A custom save says what it does to the stored data where the save is built, not where it is used: an EF Core `EFCoreSave<TContext, T>` carries its write mode, so `.WithSave(BulkSave.Insert<…>())` reports append and `BulkSave.InsertOrUpdate` merge without the Catalog Developer restating it.)* *(2026-12-12: amended. Bulk saves are declared with `.WithBulkSave(BulkSave.Insert)` on the EF Core binding, which reports the save's write mode the same way.)*
- **Timings are universal; the guarantee depends on the binding.** No binding adds or removes a timing, because timings are the Catalog Developer's promise. What differs is what a timing guarantees, which follows from how the binding carries the check out: when it stages, failing data is never visible; when it writes in place, failing data is written and then marked invalid. The binding-capability work names these ways of honoring a timing (staged, inline, separate read, unsupported); a later ADR records them when that lands, and the docs state the guarantee for each. *(2026-12-11: recorded in [0020](/src/core/docs/adr/0020-binding-capabilities.md).)*
- **What a failure does depends on when it happens.**
  - `BeforeWrite`: the step fails and nothing is written.
  - `AfterWrite` with staged writes: the write isn't promoted. A step's staged outputs are promoted one at a time, so promotion isn't atomic across outputs: if one fails to promote, the outputs before it keep their new data and it and the rest keep their old data. *(2026-12-11: amended. "Promote" is now "publish" (`IStagedWrite.Publish`). The partial result stands, and is logged as a warning through the run's logger, naming the outputs that published. An item declared `.Staged()` has a staging item whose `AfterWrite` checks are the audit of write-audit-publish: a failure fails the writing step, marks the staging item invalid, discards the other staging items the step wrote, and Core's publish step never runs. Publishing several staging items follows this same policy. See [ADR-0033](/docs/adr/0033-write-audit-publish.md).)*
  - `AfterWrite` without staged writes: the step fails and the item is marked invalid in the recorded metadata ([0019](/src/core/docs/adr/0019-durable-state-apart-from-cache-and-migrated.md); [0014](/src/core/docs/adr/0014-check-results-cached-per-fingerprint.md) first kept marks in the check cache). Downstream steps, streamed reads included, refuse to read it. The data stays in the store so it can be inspected. The mark lifts when a step rewrites the item and its checks pass, or when `flowthru check` finds that the check that set the mark now passes and no other check in its report fails at `Error`. *(2026-12-11: amended. Only a rewrite clears a mark: data that failed a check is treated like missing data, which only a rewrite brings back, so `flowthru check` never lifts one. A mark lists every Error check the stored data failed, keyed by check id, like a test report. A step's write replaces the mark with that write's results, and clears it when they pass. `flowthru check` adds the Error failures it finds on an item a step writes, marking the item if it wasn't, and never removes an entry; the latest failure of a check replaces its earlier entry. An input no step writes is never marked, since no rewrite could clear it. Each entry keeps the check's definition hash and the fingerprint of the data it judged, which leaves room for a later, explicit re-validation against a changed check; see [0019](/src/core/docs/adr/0019-durable-state-apart-from-cache-and-migrated.md).)*
  - `BeforeRead`: the consuming step doesn't run.
  - Pre-flight: the run doesn't start.

  `severity:` overrides all of these: `Warn` and `Info` failures are reported, and nothing stops.
- **Streaming and caching aren't timings.** Streaming is a mode of `BeforeWrite`/`BeforeRead` when a transfer streams, or when a step reads through `.AsStream()`: row checks run per row, dataset metrics are folds that settle at end of stream, and a streaming sink's transaction rolls back on failure. A streamed target's `AfterWrite` checks run on what the store holds once the stream commits, with unstaged semantics (the step fails, the item is marked invalid, the data stays). The pre-flight sample tier reads only the sample, through the binding's streaming view where it has one. Caching is what makes a check selected at several timings run once per fingerprint ([0014](/src/core/docs/adr/0014-check-results-cached-per-fingerprint.md)).
- **Testing isn't a timing.** FUnit evaluates every check against its fixture regardless of `at:` ([0015](/src/core/docs/adr/0015-funit-item-tests.md)).
- **The resolved matrix is shown, not written.** It's three-dimensional (checks × timings × environments), because binding traits differ per environment. `flowthru catalog checks --env <name>` prints it per environment: resource-check rows first, once per resource and label, then each item's checks, with observation rows ([0017](/src/core/docs/adr/0017-observations.md)) marked ◆. Each row says which it is (`CheckTimingRow.Entry`).

## Public API surface (Flow / Catalog developer)

```csharp
public IItem<IEnumerable<CompanySchema>> Companies =>
  Declare(Item.Of<IEnumerable<CompanySchema>>("Companies")
    .ReadOnly()
    .CheckEach(
      condition: c => c.CompanyRating.Length == 0 || Percent.IsMatch(c.CompanyRating),
      label: "rating should be a percentage or blank",
      at: CheckAt.PreFlightSample | CheckAt.BeforeRead)
    .CheckGroup(at: CheckAt.PreFlightFull | CheckAt.BeforeRead | CheckAt.OnDemand, group: g => g
      .Check(condition: r => r.DuplicateValues(c => c.Id).MustBe(0), label: "ids should be unique")
      .Check(
        condition: r => r.InvalidValues(c => c.IataApproved, validValues: ["t", "f"])
          .MustBeLessOrEqualTo(0.1, unit: CheckUnit.Percent),
        label: "iata flag should almost always be present"))
    .Bind(b => b.Csv().OnLocal(LocalRoot.Data).At("_01_Raw/Datasets/companies.csv")));

public IItem<IEnumerable<PreprocessedCompanySchema>> PreprocessedCompanies =>
  Declare(Item.Of<IEnumerable<PreprocessedCompanySchema>>("PreprocessedCompanies")
    // Auto: BeforeWrite (Parquet is lossless and overwrites).
    .CheckEach(condition: c => c.CompanyRating is >= 0m and <= 1m, label: "rating should be between 0 and 1")
    // Uniqueness is only meaningful over what's stored if a binding appends.
    .Check(
      condition: r => r.DuplicateValues(c => c.Id).MustBe(0),
      label: "ids should be unique",
      at: CheckAt.AfterWrite | CheckAt.OnDemand)
    .Bind(b => b.Parquet().OnLocal(LocalRoot.Data).At("_02_Intermediate/Datasets/preprocessed_companies.parquet")));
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
- **Core developer**: a hook between a step returning and its save (for `BeforeWrite`); a scheduler that resolves `Auto` per environment; an "invalid item" state honored by readers. `ResolveCheckTimings` and `CheckAsync` report a failed pre-flight as the public `PreFlightFailedException`.

## Amendment (2026-12-11): `Auto` is a flag that combines with others

`CheckAt.Auto` was `0`, so `CheckAt.Auto | CheckAt.OnDemand` compiled and meant only `OnDemand`, and `Auto` meant different things in different places: no `OnDemand` for checks, `OnDemand` included for observations and for read-side built-ins on written items.

- **`Auto` is its own flag (`1 << 6`) and has one meaning**: the timings the engine derives from the item's role and binding, never `OnDemand`, for checks, built-ins and observations alike. A set is resolved as what `Auto` derives (when it holds `Auto`) plus the explicit timings the role allows; the explicit ones it can't are reported as before. `0` (`CheckTimings.None`) is no timing, and `ResolvedTimings.Unhonored` is `None` when every request is honored. `CheckTimings.Derives` and `CheckTimings.Explicit` split a set.
- **Combining is additive.** `at: CheckAt.Auto | CheckAt.OnDemand` is the derived timings plus on demand, which is what catalogs meant by it.
- **A group narrows by intersection.** When both sets hold `Auto`, a grouped check keeps `Auto` and the explicit timings both name. When only one holds `Auto`, the other's timings must be among the explicit ones beside that `Auto`; otherwise the intersection depends on the role in each run, and the declaration throws. FT1409 reports both this and a disjoint pair at build time.
- **Restating `Auto` by hand is flagged.** FT1428 (Info) reports an explicit set on an item declared `.ReadOnly()` and bound to a store that names every timing `Auto` derives there, and its fix writes `CheckAt.Auto`. Only `.ReadOnly()` items are judged, since otherwise the role isn't known at build time.
