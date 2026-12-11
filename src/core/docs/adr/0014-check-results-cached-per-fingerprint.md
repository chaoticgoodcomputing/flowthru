---
status: accepted
contexts:
  - /src/core
exemplars:
  - /src/core/Flowthru.Core/Caching/CheckCache.cs
  - /src/core/Flowthru.Core/Caching/NodeFingerprint.cs
  - /src/core/Flowthru.Core/Caching/CacheManifestStore.cs
---

# Check results are cached inside their item's cache entry, keyed by the item's fingerprint and the check's definition

Checks can be selected at several timings ([0013](/src/core/docs/adr/0013-check-timing.md)): after a write, before the next read, at pre-flight, on demand. Without caching, one unchanged dataset would be checked at each of them. Smart caching already skips a step whose output is up to date, which means the output is never written in that run, so its write-time checks never run. If a check was added or changed since that output was written, the cached data has never been held to it. And between a pre-flight check and the moment a step reads its input, the store can change.

`CacheManifest` ([CacheManifest.cs](/src/core/Flowthru.Core/Caching/CacheManifest.cs)) already recorded, per item label, the fingerprint its storage reported on the last successful run (`NodeFingerprint(Value, RecordedAt)`, [NodeFingerprint.cs](/src/core/Flowthru.Core/Caching/NodeFingerprint.cs)). Check results belong next to it.

## Decided

- **Check results nest inside their item's cache entry.** `CacheManifest` moves to schema version 3: `Items[label]` gains `Checks[id] = { DefinitionHash, ItemFingerprint, Outcome, RecordedAt }`, and an optional `Invalid` mark (the `AfterWrite` check that failed, [0013](/src/core/docs/adr/0013-check-timing.md)). *(2026-12-11: the mark moved to recorded metadata; see [0019](/src/core/docs/adr/0019-durable-state-apart-from-cache-and-migrated.md).)* Resource checks, which have no item, are cached in a top-level `Resources` map keyed by the resource's name. Ids are the derived or pinned check ids from [0012](/src/core/docs/adr/0012-catalog-items-declare-checks.md).
- **A check re-runs only when something it depends on changed:** its definition hash changed, the item's fingerprint changed, or its optional `ttl:` expired. A check added to an item whose cached data is otherwise up to date runs alone, against that cached data.
- **The definition hash is the label plus the condition's source text,** captured at the call site with `[CallerArgumentExpression]`. The compile spike confirmed it captures the lambda exactly (`r => r.DuplicateValues(c => c.Id).MustBe(0)`), so no generator is needed. Code the condition *calls* (a regex defined elsewhere, a helper method) isn't part of the hash; that blind spot is accepted and documented, and `flowthru check --force` re-runs everything.
- **The cache unifies the timings.** A check that passed against fingerprint F after the write doesn't re-run before the next read if the fingerprint is still F. A new fingerprint means the store changed since, and the check runs again. This is also how a change between pre-flight and load is caught.
- **Only passes are reused.** Failures are recorded, for reports and for the invalid-item state of [0013](/src/core/docs/adr/0013-check-timing.md), but always re-evaluated. A reused result says so (`CheckResult.Reused`).
- **Invalid marks are durable state.** Fingerprints and passes can be rebuilt by running again; an invalid mark can't, because the data it condemns is still in the store. So the manifest is never silently replaced. Loading tells its cases apart (`CacheManifestLoad`: missing, current, older, newer, unreadable). A missing manifest starts empty. Versions 1 and 2 hold no marks, so they're discarded and rebuilt. A manifest written by a newer Flowthru, or one that can't be read, is refused at pre-flight with FT3014 and never overwritten. The message says that deleting it drops the invalid marks too. A future schema bump must carry v3 marks forward rather than discard them. A later ADR moves the marks into a durable recorded-metadata item when that work lands. *(2026-12-11: amended by [0019](/src/core/docs/adr/0019-durable-state-apart-from-cache-and-migrated.md). Invalid marks now live in recorded metadata, and the manifest is v4 and pure cache. A v3 manifest still holding marks is refused until `flowthru migrate` moves them.)*
- **Items without fingerprints always re-run their checks.** Memory bindings and some direct adapters don't support `ISupportsFingerprint` ([ISupportsFingerprint.cs](/src/core/Flowthru.Core/Data/Storage/ISupportsFingerprint.cs)), the same way steps can be uncacheable ([CachePlanBuilder.cs](/src/core/Flowthru.Core/Caching/CachePlanBuilder.cs)).
- **`ttl:` covers checks whose result depends on more than the data,** such as `c => c.LaunchDate <= today`. A cached pass older than its TTL is re-evaluated even if the fingerprint hasn't changed. Resource checks ([0012](/src/core/docs/adr/0012-catalog-items-declare-checks.md)) have no fingerprint and always run unless given a `ttl:`.
- **`flowthru check --env <name> [--item …] [--force]`** evaluates checks against stored data through the selected environment's bindings (the `OnDemand` timing), honoring the cache and TTLs, and sets the exit code for cron or CI. Flowthru doesn't schedule; cron or CI does. A passing run can lift an invalid mark ([0013](/src/core/docs/adr/0013-check-timing.md)); the report lists the lifted marks (`OnDemandReport.LiftedInvalidMarks`). *(2026-12-11: amended. A check run never lifts a mark. It adds the Error failures it finds on an item a step writes to that item's mark, and the report lists the checked items still marked invalid (`OnDemandReport.InvalidItems`). See [0013](/src/core/docs/adr/0013-check-timing.md).)*
- **FUnit never reads or writes the check cache.** Item tests always evaluate fresh ([0015](/src/core/docs/adr/0015-funit-item-tests.md)).

## Public API surface (Flow / Catalog developer)

```csharp
.Check(
  condition: r => r.RowCount().MustBeGreaterThan(0),
  label: "should not be empty",
  ttl: TimeSpan.FromHours(6))
```

```
flowthru check --env Production                 # OnDemand checks, cached where valid
flowthru check --env Production --item Companies --force
```

## Core invariant (Core developer)

A cached outcome is valid only for the exact (definition hash, item fingerprint) pair it was recorded against, and only within its TTL. Anything else is a miss.

## Considered options

- **Hash the catalog assembly's version too.** Always correct, but any code change anywhere re-runs every check. Rejected in favor of the documented blind spot plus `--force`.
- **Let authors pin a definition version (`version:`).** Considered as an opt-in for helper code; dropped to keep the surface small. Revisit if the blind spot bites.
- **A separate check-results store.** Duplicates the item fingerprinting and concurrency handling `CacheManifest` already has.

## Consequences

- **Flow / Catalog developer**: checks get cheaper the more timings they're selected at. Adding a check to an existing pipeline evaluates only that check against cached data. Editing a helper that a condition calls requires `--force`.
- **Core developer**: the manifest schema bumps to 3, which discards existing v1 and v2 manifests once. From v3 on, the manifest can't be treated as a throwaway cache: a test fails on the next schema bump until the bump says how invalid marks survive it. *(2026-12-11: amended by [0019](/src/core/docs/adr/0019-durable-state-apart-from-cache-and-migrated.md). Invalid marks moved to the recorded metadata, and from v4 the manifest is a throwaway cache again.)* The cache plan consults check entries when deciding whether a reused item is still valid.
