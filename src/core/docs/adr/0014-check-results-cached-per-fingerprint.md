---
status: proposed
contexts:
  - /src/core
exemplars: []
---

# Check results are cached inside their item's cache entry, keyed by the item's fingerprint and the check's definition

Checks can be selected at several timings ([0013](/src/core/docs/adr/0013-check-timing.md)): after a write, before the next read, at pre-flight, on demand. Without caching, one unchanged dataset would be checked at each of them. Smart caching already skips a step whose output is up to date, which means the output is never written in that run, so its write-time checks never run. If a check was added or changed since that output was written, the cached data has never been held to it. And between a pre-flight check and the moment a step reads its input, the store can change.

`CacheManifest` ([CacheManifest.cs](/src/core/Flowthru.Core/Caching/CacheManifest.cs)) already records, per item label, the fingerprint its storage reported on the last successful run (`NodeFingerprint(Value, RecordedAt)`, [NodeFingerprint.cs](/src/core/Flowthru.Core/Caching/NodeFingerprint.cs)). Check results belong next to it.

## Decided

- **Check results nest inside their item's cache entry.** `CacheManifest` moves to schema version 3: `Items[label]` gains `Checks[id] = { DefinitionHash, ItemFingerprint, Outcome, RecordedAt }`. Ids are the derived or pinned check ids from [0012](/src/core/docs/adr/0012-catalog-items-declare-checks.md).
- **A check re-runs only when something it depends on changed:** its definition hash changed, the item's fingerprint changed, or its optional `ttl:` expired. A check added to an item whose cached data is otherwise up to date runs alone, against that cached data.
- **The definition hash is the label plus the condition's source text,** captured at the call site with `[CallerArgumentExpression]`. The compile spike confirmed it captures the lambda exactly (`r => r.DuplicateValues(c => c.Id).MustBe(0)`), so no generator is needed. Code the condition *calls* (a regex defined elsewhere, a helper method) isn't part of the hash; that blind spot is accepted and documented, and `flowthru check --force` re-runs everything.
- **The cache unifies the timings.** A check that passed against fingerprint F after the write doesn't re-run before the next read if the fingerprint is still F. A new fingerprint means the store changed since, and the check runs again. This is also how a change between pre-flight and load is caught.
- **Only passes are reused.** Failures are recorded, for reports and for the invalid-item state of [0013](/src/core/docs/adr/0013-check-timing.md), but always re-evaluated.
- **Items without fingerprints always re-run their checks.** Memory bindings and some direct adapters don't support `ISupportsFingerprint` ([ISupportsFingerprint.cs](/src/core/Flowthru.Core/Data/Storage/ISupportsFingerprint.cs)), the same way steps can be uncacheable ([CachePlanBuilder.cs](/src/core/Flowthru.Core/Caching/CachePlanBuilder.cs)).
- **`ttl:` covers checks whose result depends on more than the data,** such as `c => c.LaunchDate <= today`. A cached pass older than its TTL is re-evaluated even if the fingerprint hasn't changed. Resource checks ([0012](/src/core/docs/adr/0012-catalog-items-declare-checks.md)) have no fingerprint and always run unless given a `ttl:`.
- **`flowthru check --env <name> [--item …] [--force]`** evaluates checks against stored data through the selected environment's bindings (the `OnDemand` timing), honoring the cache and TTLs, and sets the exit code for cron or CI. Flowthru doesn't schedule; cron or CI does.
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
- **Core developer**: the manifest schema bumps to 3, which treats existing manifests as empty once (the intended v1 behavior, per [CacheManifest.cs](/src/core/Flowthru.Core/Caching/CacheManifest.cs)). The cache plan consults check entries when deciding whether a reused item is still valid.

## Anchor code

To be changed by the implementation:

- [src/core/Flowthru.Core/Caching/CacheManifest.cs](/src/core/Flowthru.Core/Caching/CacheManifest.cs) — schema v3, nested check entries
- [src/core/Flowthru.Core/Caching/NodeFingerprint.cs](/src/core/Flowthru.Core/Caching/NodeFingerprint.cs) — check entries alongside item fingerprints
- [src/core/Flowthru.Core/Caching/CachePlanBuilder.cs](/src/core/Flowthru.Core/Caching/CachePlanBuilder.cs) — check validity in the plan
- [src/core/Flowthru.Core/Data/Storage/ISupportsFingerprint.cs](/src/core/Flowthru.Core/Data/Storage/ISupportsFingerprint.cs) — the key check results are recorded against
