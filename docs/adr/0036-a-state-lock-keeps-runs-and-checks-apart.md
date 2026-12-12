---
status: accepted
contexts:
  - /src/core
  - /src/extensions
exemplars:
  - /src/core/Flowthru.Core/Data/Storage/ISupportsStateLock.cs
  - /src/core/Flowthru.Core/State/StateLocking.cs
  - /src/core/Flowthru.Core/State/StateLockSession.cs
  - /src/core/Flowthru.Core/State/StateLocks.cs
  - /src/core/Flowthru.Cli/CheckExitCodes.cs
  - /src/extensions/Flowthru.Extensions.AWS.S3/Data/Storage/S3/S3StorageMedium.cs
  - /src/extensions/Flowthru.Extensions.EFCore/Data/Storage/EFCore/Internal/EFCoreDocumentStore.cs
  - /tests/helpers/Flowthru.Tests.Kits/Storage/ISupportsStateLockLaws.cs
  - /tests/core/Flowthru.Core.Tests/State/StateLockFlowTests.cs
---

# A state lock keeps runs and `flowthru check` apart; `check` exits with the mark count

Recorded metadata ([core 0019](/src/core/docs/adr/0019-durable-state-apart-from-cache-and-migrated.md)) is saved by re-loading, merging entry by entry (last write wins by timestamp) and writing. Two things went wrong when operations overlapped. A `flowthru check` that judged an item while a step rewrote it saved its verdict on the old data later than the rewrite, putting back failures the rewrite had cleared. And two saves that interleaved their re-load and write lost one of them. Separately, `flowthru check` exited `0` or `1`, so cron couldn't tell how much was wrong, or tell a failing check from one that couldn't run.

## Decided

- **One lock per recorded-metadata document,** not per item or per catalog. The conflict is between whole operations, and catalogs that share a document share its writes. An operation locks every document it uses, all or nothing, in location order, releasing what it took before waiting again so two operations can't deadlock.
- **Two modes and a writer slot.** A run that writes holds the lock *shared*, so runs overlap as before. `flowthru check`, `migrate --apply` and `clean --apply` / `clean adopt` hold it *exclusively*. A dry run, a plan, `catalog list` and `catalog checks` take none. Each save by a shared holder also takes the document's *writer slot*, a short mutex inside the same record held only around the re-load, merge and write. That makes the save atomic, so overlapping runs lose none of each other's saves.
- **The store's obligation is a conditionally written record; Core owns the protocol.** `ISupportsStateLock` has three members: `LockLocation`, `ReadLock()` (content and an opaque version, or none), and `WriteLock(content, expectedVersion)`, a compare-and-set that writes only at the expected version (or only when there is no record) and otherwise returns `false`. Modes, leases, the writer slot, expiry and breaking are Core's, so every backend behaves the same. Its laws kit is `ISupportsStateLockLaws`.
  - A local file keeps `<path>.lock`, compared and set under an exclusive operating-system lock on the file.
  - S3 keeps the object `<key>.lock`, written with `If-None-Match: *` and `If-Match: <etag>`.
  - ~~Memory keeps it in the adapter.~~ *(2026-12-11: amended. Memory holds no lock: recorded metadata can't be bound to memory at all, since it must persist ([core 0019](/src/core/docs/adr/0019-durable-state-apart-from-cache-and-migrated.md)). Tests use a test-only persistent fake that holds one.)*
  - ~~No Postgres state store exists.~~ *(2026-12-11: amended.)* An EF Core database keeps a document as a row of the state table the context maps with `modelBuilder.AddFlowthruState()` (`Key`, `Content`, `Version`), bound with `b.Json().Using<TContext>().EFCoreDocument(key)`, and its lock record as the sibling row `<key>.lock`. Creating the record is an `INSERT` the primary key lets one writer win; replacing it is an `UPDATE` whose `WHERE` names the version read, the `Version` column being EF Core's concurrency token, so a stale writer updates no row and loses. The record is a row of its own, not columns of the document's row, so the lease renewals every 10 seconds never contend with the document's saves on one concurrency token, and the lock exists before the document does. The laws run on SQLite and PostgreSQL, concurrency included.
- **The lock is required.** Recorded metadata bound to a store without it is refused with FT3031. There's no unlocked fallback. *(2026-12-11: amended. Every save of a state document now names the lock it goes under. Writing without one is an explicit choice (`StateWriteLock.Unlocked`), made only by a run with validation off whose lock was refused, which warns; it used to happen to any save made where no lock was in ambient scope.)*
- **Leases expire.** A holder's entry expires 30 seconds after it was last renewed, and a background loop renews it every 10 seconds. *(2026-12-11: amended below. The lease is a host setting, 30 seconds by default, renewed every third of it.)* The next operation to write the record drops an expired entry, so a crashed holder blocks the store for at most one lease. A holder whose entry is gone (it expired and was dropped, or it was broken) has *lost* the lock. It still saves its state, because a lost invalid mark is worse than the race, then fails with FT4011. Every operation reads its locks once more before it reports. Releasing a lock rewrites the record without the holder and never deletes it: a conditional delete isn't available everywhere, and a delete-then-recreate race could drop another holder.
- **Refuse by default; `--wait` waits.** An operation that finds the lock held is refused at once with FT3030, which names every holder (Terraform's `-lock-timeout=0s`). `--wait <timeout>` (`ExecutionOptions.StateLockWait`, or the `stateLockWait` parameters) polls for up to that long. With validation off, a refused run is warned and goes ahead unlocked, like the other state refusals.
- **`flowthru unlock` breaks a stale lock by holder id** (Terraform's `force-unlock`). It lists holders by default, removes the named ones with `--apply`, and `--all --apply` resets every record, an unreadable one included. Naming the holder guards against breaking a lock someone took a moment ago. *(2026-12-11: amended. `--apply` keeps a holder whose lease is still live, names it and what it's doing, and exits 1; `--force` removes it anyway. A save renews its writer slot along with its lease, so a save that outlives one lease keeps the slot. Taking the lock releases whatever it took if it's cancelled or fails part-way. A run's sweep of staged leftovers spares anything written after the earliest start of another live holder, less one lease, so overlapping runs keep each other's staging.)*
- **The lock record isn't migrated.** It describes only operations running now. A record from a newer Flowthru, or one that isn't valid JSON, is refused with FT3032. Upgrading while a lock is held isn't supported.
- **`flowthru check` exits with the number of checked items marked invalid**, counting marks that were already there, capped at 125 (exit codes wrap at 256, and the shell reserves 126 and above). It exits 255 when it couldn't judge everything it was asked to: a bad argument, an unknown item, flows that don't build, refused state, a lock held or lost, an item that couldn't load, ~~or a failed Error resource check~~. *(2026-12-11: amended. A failed Error resource check is a failed check, not a check that couldn't run: it is added to the mark of every checked item a step writes through the resource, and counted.)* 255 wins over a count, which would undercount. An Error failure on an input no step writes is printed but not counted, because nothing marks or refuses that input. The codes live in `CheckExitCodes`.
- **A rewrite replaces the mark of every output whose new data stands.** When one of a step's outputs fails its `AfterWrite` checks, or a later output fails to publish, a sibling written in place, or staged and already published, that passed its own checks has its outcomes recorded and its mark cleared. A sibling whose staged write was discarded keeps its old data and its old mark.

### Amendment (2026-12-11): the cache manifest's saves, stores that ignore conditional writes, and clock skew

- **The cache manifest's saves take a writer slot too.** The manifest is saved by re-loading, merging and writing, like recorded metadata, so two runs saving at once lost each other's cached passes. Its store's lock record (`cache.json.lock` beside a local file, `<key>.lock` on S3, the sibling row in EF Core) is held *shared* by every operation that saves the manifest, a run or `flowthru check`, whatever mode that operation holds its recorded metadata in, and each save takes its writer slot. Held only shared, it never refuses or delays an operation, so a check over one host's metadata never blocks a run of another host that shares the cache. A record of its own rather than the recorded metadata's slot, because the cache may live in another store than the metadata, and hosts with different metadata may share one cache. A manifest in memory, or in a store without a lock record, is saved without one as before; so is one whose record can't be taken, since a lost cache entry costs only a re-run. `migrate --apply` writes the manifest under its exclusive hold on the recorded metadata, which already keeps that host's runs out.
- **A store that ignores conditional writes is refused (FT3040).** The first time an operation takes a lock record in a process, Core probes it through the obligation's own members: it writes the content it just read back with a version the record isn't at, then as a create over the record that exists. A store that lets either through ignores `If-Match` or `If-None-Match`, and the operation is refused, its locks released. Refused, not warned: the lock is required, and one that doesn't exclude looks safe while it isn't. With validation off a run is warned and goes ahead unlocked, like the other state refusals. The probe writes back only what it read, so it leaves nothing behind, and needs no new member on `ISupportsStateLock`. It can't show that a store applies the condition atomically under concurrent writers (S3Mock checks it, then writes); that stays with the laws kit's concurrency laws. A lock record saved alongside (the cache manifest's) that fails the probe is left out.
- **The lease is configurable; expiry stays on each writer's clock.** `ExecutionDefaults.StateLockLease` (default 30 seconds, at least 3) sets the lease for every operation a host runs, and `--lease <timeout>` sets it for one command; the holder renews every third of it. Each holder stamps its expiry with its own clock, and a renewed entry always has two thirds of the lease left, so a writer whose clock runs ahead by less than that never drops a live holder: set the lease to at least one and a half times the largest clock difference between hosts sharing a store. On the host, not per run in `ExecutionOptions`, because `check`, `migrate` and `clean` share it and it describes the deployment, not one run.
- **Expiry isn't judged against the store's clock.** Considered and rejected for now: a local file has no clock of its own; S3's `Last-Modified` has one-second resolution and reflects the last write, not now, so judging expiry by it needs an extra request per decision; an EF Core server clock needs a provider-specific query; and each would need a new obligation (a store clock) on every backend, with its own laws. A configurable lease removes the skew failure with one setting for every store.

### Amendment (2026-12-11): the lock is passed, not found, and its waits run on its clock

- **Saves name the lock they go under.** A run's or check's state lock used to reach the saves of recorded metadata and the cache manifest through ambient context, and a save that found none wrote unlocked. Now the host opens the lock once, puts it in the run's state, and passes it to every save (`StateWriteLock`): held, or `Unlocked` by explicit choice. A run and `flowthru check` open their state through one prologue, so the lock, the refusals and the marks are read the same way for both.
- **Every wait on the lock path uses the lock's clock**: the jitter before retrying a contended record, the pause before retrying a busy writer slot, and the timestamp of a state store's provisioning record taken under the lock, as the lease and its renewals already did. Tests of leases run on a fake clock instead of sleeping.
- **A failed Error resource check is counted, not "couldn't check".** See the amended exit-code bullet above.

## Public API surface (Flow / Catalog developer)

```bash
dotnet run -- check --env Production --wait 5m   # exit: 0–125 marked items, 255 couldn't check
dotnet run -- --wait 30s                         # a run waits for a check
dotnet run -- unlock                             # who holds each lock
dotnet run -- unlock 3f9c1a2b7d4e --apply        # break one holder's lock
dotnet run -- unlock --all --apply               # reset every lock record
```

```csharp
var report = await flowthru.CheckAsync(items, force, stateLockWait: TimeSpan.FromMinutes(5), ct);
var exit = CheckExitCodes.For(report);
await flowthru.RunAsync(options: ExecutionOptions.Default with { StateLockWait = TimeSpan.FromSeconds(30) });
```

## Extension surface

```csharp
public interface ISupportsStateLock
{
  string LockLocation { get; }
  FlowIO<StateLockRecord?> ReadLock();
  FlowIO<bool> WriteLock(string content, string? expectedVersion);
}
public sealed record StateLockRecord(string Content, string Version);
```

A store that holds recorded metadata implements it on its binding's storage, the item's adapter or its byte medium, and passes `ISupportsStateLockLaws`. `IS3Gateway` gains `ReadObjectVersion` and `PutObjectIfVersion` for the S3 medium's record.

## Considered options

- **An exclusive lock for runs too.** Rejected: runs into one store overlap today, and the writer slot already makes their saves atomic.
- **Per-item locks.** Rejected: more records and more remote round trips, for a conflict between whole operations.
- **Verifying instead of locking** (a check re-reads each item's fingerprint before it saves its mark). Rejected: it narrows the race but leaves a window between the fingerprint read and the write, and doesn't fix lost updates between runs.
- **Store-native locks** (a DynamoDB table, Postgres advisory locks). Rejected as the obligation: every backend would need a different mechanism with different failure modes. A conditional write on the store that already holds the document is available on every backend that holds recorded metadata today.
- **Counting failed checks in the exit code.** Rejected: one item failing three checks reads as three, and a count of items is what "how many are refused" asks.
