---
status: accepted
contexts:
  - /src/core
exemplars:
  - /src/core/Flowthru.Core/State/RecordedMetadata.cs
  - /src/core/Flowthru.Core/Caching/InvalidItemMark.cs
  - /src/core/Flowthru.Core/State/RecordedMetadataLoad.cs
  - /src/core/Flowthru.Core/State/IDocumentUpgrader.cs
  - /src/core/Flowthru.Core/State/StateMigrator.cs
  - /src/core/Flowthru.Core/Caching/CacheManifestLoad.cs
  - /src/core/Flowthru.Core/State/StateStores.cs
  - /src/core/Flowthru.Core/Hosting/RecordedMetadataStorage.cs
---

# Durable state lives apart from the cache, in versioned recorded metadata that is migrated, never discarded

The cache manifest held two kinds of state. Fingerprints and cached check outcomes can be rebuilt by a run, so the manifest was thrown away whenever its schema changed. Since version 3 it also held invalid-item marks ([0013](/src/core/docs/adr/0013-check-timing.md)), which no run can rebuild: a schema bump, a downgrade or a corrupt file silently turned invalid data valid. Precedent splits the same way: tools discard caches on a version change (dbt's partial-parse file, Gradle's per-version caches) and upgrade or refuse durable state (Terraform state, dbt's `manifest.json` under `--state`).

## Decided

- **Durable state and cache are separate documents.** The cache manifest is pure cache from version 4: an older one is discarded, a newer or unreadable one is refused and never written over. Invalid-item marks move to the **recorded metadata**.
- **Recorded metadata is a versioned, bindable item, per catalog.** It defaults to `.flowthru/metadata.json` (the host's document, rebound with `UseRecordedMetadataStorage`); a Catalog Developer rebinds their catalog's by overriding `CatalogAbstract.BindRecordedMetadata`. Catalogs may share a document: entries are keyed by item label and saves merge entry by entry, last write wins by timestamp. *(2026-12-11: amended. Last write wins only among saves the document's state lock already serializes. Runs hold the lock shared and take its writer slot for each save, while `flowthru check`, `migrate --apply` and `clean --apply` hold it alone. So a check can't put back failures a concurrent rewrite cleared, and interleaved saves no longer lose one another. See [ADR-0036](/docs/adr/0036-a-state-lock-keeps-runs-and-checks-apart.md).)* An item no registered catalog declares uses the host's document. Each kind of durable state is a typed section; invalid marks are the first, leaving room for ownership records and recorded table metadata. *(2026-12-11: amended. Version 2 also holds ownership records (`OwnedNamespaces`) for the namespaces runs provisioned, which `flowthru clean` checks before dropping; a version 1 document migrates by adding the empty section. See [ADR-0034](/docs/adr/0034-runs-only-add-clean-drops-what-runs-created.md).)* *(2026-12-11: amended. Version 4 adds ownership records for the tables runs provisioned (`OwnedTables`); a version 3 document migrates by adding the empty section and marking each namespace a run created as holding tables it didn't record, never by discarding a record. See [ADR-0034](/docs/adr/0034-runs-only-add-clean-drops-what-runs-created.md).)*
- **A mark records each check it failed, so a changed check could re-judge it later.** *(2026-12-11: added.)* Version 3 keys each mark's entries by check id (`InvalidItemMark.Failures`). Each entry (`MarkedFailure`) holds the check's label, its definition hash, the fingerprint of the stored data it judged, the timing it ran at, what it found, and when. Marks clear only on a rewrite ([0013](/src/core/docs/adr/0013-check-timing.md)). The upgrade from version 2 turns each mark into one entry for the check it named, with an empty definition hash and no fingerprint, because version 2 didn't record them.
- **Re-validation is a seam, not a feature.** *(2026-12-11: added.)* A check may later be softened so that stored data would pass it. Nothing re-judges marked data against a changed check yet, the way Postgres's `ALTER TABLE … VALIDATE CONSTRAINT` re-checks a `NOT VALID` constraint. Each entry holds what an explicit re-validation command would need: for an entry whose check's current definition hash differs from the recorded one while the item's fingerprint still equals the recorded one, run the changed check on the stored data, and remove the entry if it passes. Every other entry stays until a rewrite: one whose definition is unchanged would fail the same way again, one whose fingerprint differs judged other data, and one with an empty definition hash (migrated from version 2, or a discarded staging item) has nothing to compare.
- **Recorded metadata is only ever bound to a store that persists.** *(2026-12-11: added.)* It holds what no run can regenerate, so memory can't hold it. The binding overloads take `IBinding<RecordedMetadata, object, IPersistentMedium>` (the host's `UseRecordedMetadataStorage(b => …)` and the catalog's `BindRecordedMetadata`), so a memory binding is a compile error. The item overload's item must be declared `.Persistent()`: an analyzer reports one that isn't where it can read the declaration (FT1419), and pre-flight refuses it otherwise (FT3033), a dry run included. A store may also refuse to keep state in a host from its configuration alone (`ISupportsStateStoreCheck`, FT3034), as the EF Core document store does for a model without its table or the InMemory provider. The cache manifest is exempt: it can be rebuilt, so it may be kept in memory. A test that needs recorded metadata without a file uses a test-only persistent fake that nothing ships.
- **The load policy is a closed sum** (`RecordedMetadataLoad`): missing and current load; older is a pre-flight error naming `flowthru migrate` (FT3020); newer or unreadable is a pre-flight error (FT3021). None of the refused cases is ever written over. A version 3 cache manifest still holding marks is its own case (`CacheManifestLoad.HoldsInvalidMarks`, FT3020); one without marks is discarded like any older cache.
- **One document, one version.** A document's `SchemaVersion` is the record of what ran; there is no history table. *(2026-12-11: version 4 adds the tables runs created, `OwnedTables`, beside the namespaces they created ([ADR-0034](/docs/adr/0034-runs-only-add-clean-drops-what-runs-created.md)). Its upgrader keeps every version 3 record, adds an empty section, and marks each namespace a run created as holding tables it never recorded.)*
- **Upgraders run one version step at a time on raw JSON** (`IDocumentUpgrader`), never on the current C# types, so old shapes stay readable after the types change. The migrator chains them in version order and stamps each new version. Core registers its own; extensions register upgraders for documents they persist (`IVersionedDocument`) through the builder. A gap or a duplicate in the chain blocks that document.
- **`flowthru migrate` shows the plan by default** (each document, from → to, steps) and writes with `--apply`, holding every document's state lock alone while it writes *(2026-12-11: added)*. It is idempotent, per catalog (`--catalog`), with `--all` for the whole project, which also covers the cache manifest's version bump, the host's document for undeclared items, and extension documents. With one catalog, `migrate` covers the project.
- **No backup files.** Each document is written whole through its binding's staged write when it has one, else its atomic save. Durable state is written to its new home before it leaves the old one, and nothing is written while any document is blocked.
- **Code migrations stay with the analyzers** (`dotnet format analyzers --diagnostics …`): `flowthru migrate` runs inside the user's `Main`, so it can't fix code that doesn't compile.

## Amendment (2026-12-11): marks are kept in a ledger of their own

- **A run's marks don't depend on the cache manifest.** The check cache used to hold the run's invalid marks beside its cached outcomes, and was built only when the manifest loaded. So a run whose manifest was lost, or refused with validation off, read no marks and recorded none: marked data was read as valid, and data that failed a check went unrecorded, the failure this ADR exists to prevent. The marks now live in a mark ledger built from the recorded metadata alone, whatever became of the manifest; the check cache only caches. The two are saved independently, under the operation's lock, so a manifest that can't be written costs only cached passes.
- **The ledger and the cache travel in the run's state**, which the host builds once for a run or `flowthru check` and passes to every step, load and save, rather than in ambient context a caller had to remember to set.
- **Clearing a mark records a change only when there was one.** Rewriting an item that wasn't marked leaves its document untouched.

## Public API surface (Flow / Catalog developer)

```csharp
// The host's document, for every catalog that doesn't bind its own:
flowthru.UseRecordedMetadataStorage(b => b.Json().OnLocal(LocalRoot.Data).At("state/metadata.json"));

// One catalog's document:
protected override IBinding<RecordedMetadata>? BindRecordedMetadata(
  BindingBuilder<RecordedMetadata> b
) => b.Json().OnLocal(LocalRoot.Data).At("state/spaceflights-metadata.json");
```

```bash
dotnet run -- migrate                       # plan
dotnet run -- migrate --apply               # write
dotnet run -- migrate --catalog Spaceflights --apply
dotnet run -- migrate --all --apply
```

## Extension surface

```csharp
public interface IDocumentUpgrader
{
  string Document { get; }
  int FromVersion { get; }
  string Description { get; }
  JsonObject Upgrade(JsonObject document);
}

public interface IVersionedDocument
{
  string Document { get; }
  string Location { get; }
  int CurrentVersion { get; }
  Task<JsonObject?> ReadAsync(CancellationToken cancellationToken);
  Task WriteAsync(JsonObject document, CancellationToken cancellationToken);
}
```

Registered with `RegisterDocumentUpgrader` and `RegisterVersionedDocument`. Both carry obligations only. Their laws kits are `IDocumentUpgraderLaws` and `IVersionedDocumentLaws`.

## Core invariant (Core developer)

No code path writes over a durable document that isn't at the current version, and a schema bump of the cache manifest must never carry durable state with it (`CacheManifestSchemaTests` guards both the version and the absence of mark fields).

## Considered options

- **Make the whole cache manifest durable state** (refuse older versions instead of discarding them). Rejected: every cache change would need a migration, and caches gain nothing from one.
- **Timestamped backup on `--apply`.** Rejected in favor of the binding's staged write: a document is published atomically or not at all, and no stray copies accumulate.
- **One project-wide metadata document.** Rejected: teams bind catalogs to different stores, and a catalog's durable state belongs with it.
- **Upgraders over C# types.** Rejected: the types describe only the newest shape.

## Consequences

- **Flow / Catalog developer**: `.flowthru/` is regenerable cache again; durable state should be bound somewhere that isn't gitignored. After an upgrade that changes recorded state, runs fail pre-flight until `flowthru migrate --apply`.
- **Extension developer**: a document an extension persists gets versioned upgrades by registering it and its upgraders.
- **Core developer**: the first migration moves marks out of a version 3 manifest into recorded metadata version 1 and rewrites the manifest at version 4, keeping its cached results. ~~`CheckCache` keeps invalid marks apart from cache entries and reports changes for the recorded metadata.~~ *(2026-12-11: amended. The mark ledger holds invalid marks and reports changes for the recorded metadata; `CheckCache` holds only cache entries. See the amendment above.)*

## Anchor code

- [src/core/Flowthru.Core/State/RecordedMetadata.cs](/src/core/Flowthru.Core/State/RecordedMetadata.cs): the document and its version
- [src/core/Flowthru.Core/State/RecordedMetadataLoad.cs](/src/core/Flowthru.Core/State/RecordedMetadataLoad.cs): the load policy
- [src/core/Flowthru.Core/Caching/InvalidItemMark.cs](/src/core/Flowthru.Core/Caching/InvalidItemMark.cs): a mark and its failed checks
- [src/core/Flowthru.Core/State/RecordedMetadataMarkFailuresUpgrader.cs](/src/core/Flowthru.Core/State/RecordedMetadataMarkFailuresUpgrader.cs): the version 2 to 3 step
- [src/core/Flowthru.Core/State/RecordedMetadataRouting.cs](/src/core/Flowthru.Core/State/RecordedMetadataRouting.cs): which catalog's document holds each item
- [src/core/Flowthru.Core/State/StateMigrator.cs](/src/core/Flowthru.Core/State/StateMigrator.cs): planning and applying migrations
- [src/core/Flowthru.Core/Caching/CacheManifestUpgrader.cs](/src/core/Flowthru.Core/Caching/CacheManifestUpgrader.cs): the first migration's manifest step
- [src/core/Flowthru.Cli/FlowthruCli.cs](/src/core/Flowthru.Cli/FlowthruCli.cs): `flowthru migrate`
