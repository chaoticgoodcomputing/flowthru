---
status: accepted
contexts:
  - /src/core
  - /src/extensions
exemplars:
  - /src/core/Flowthru.Core/Data/Storage/IHasSingleWriterStore.cs
  - /src/core/Flowthru.Core/Validation/PreFlight/SingleWriterStorePreFlight.cs
  - /src/extensions/Flowthru.Extensions.EFCore/Data/Storage/EFCore/Internal/EFCoreStaging.cs
  - /tests/core/Flowthru.Core.Tests/Validation/SingleWriterStorePreFlightTests.cs
  - /tests/extensions/Flowthru.Extensions.EFCore.Tests/EFCoreStagedWriteTests.cs
---

# A step stages every write into a single-writer store, or none

An item with an `AfterWrite` check stages its write: an EF Core table runs it in a transaction, and publishes it once the checks pass ([core 0013](/src/core/docs/adr/0013-check-timing.md)). SQLite admits one writer at a time, so a step's staged writes into one file share one transaction, which holds the database's only write lock until it is published. A write the same step made directly into that file would wait on that lock. The EF Core extension held such a write back until the transaction ended instead. That let the write land after its own `AfterWrite` checks read the store, commit when the staged write's audit failed, or fail after the staged data was published; a lazy sequence was read at publish time, not write time.

## Decided

- **A step may stage all of its writes into a single-writer store, or none.** Pre-flight refuses a step that stages some and writes others directly (FT3025), from the bindings with no I/O, at every depth. It counts a step's outputs, and a publish step's writes on the rungs negotiation chose. Writes into stores that admit concurrent writers, or into different databases, may mix. *(2026-12-11: amended. It also counts writes through views: an in-place view or a bulk transfer's target writes its item's store, and stages only when the item's binding can stage that write and a check judges it at write; a streamed transfer writes directly. Core resolves the view to its item, so no new extension surface is needed. A sink given to `AddBulkLoad` belongs to no item and names no store.)*
- **Pre-flight, not design time.** Which database an item writes comes from the host's configuration and services, and which items one step writes together is decided when the flow is built; neither is known when the catalog compiles.
- **A store says it admits one writer at a time** through `IHasSingleWriterStore`, naming the store with no I/O; `IHasSingleWriterStoreLaws` holds what that promises. The EF Core table, query and entity adapters name their SQLite database, and no store on any other provider.
- **No hold-back.** An unstaged save writes when it is asked to. Run without pre-flight, the EF Core adapters refuse the mix in either order, naming FT3025, rather than wait out the busy timeout.

## Considered options

- **Keep holding the direct write back.** Rejected: it breaks what the write's own checks and the staged write's audit promise, as above.
- **Stage the direct write too.** Rejected: an item without `AfterWrite` checks has nothing to audit, and staging it silently ties its fate to another item's checks.
- **Serialize the step's writes, staged ones last.** Rejected: the direct writes would commit before the staged writes' audit, so a failed audit leaves half the step's output published.
- **Refuse by provider name in Core.** Rejected: Core knows no providers. The store says what it is.

## Consequences

- **Catalog Developer:** on SQLite, give every item one step writes into a file an `AfterWrite` check or none, or keep them in separate files. PostgreSQL is unaffected.
- **Flow Developer:** a step that trips FT3025 can be split so its staged items and its direct items are written by separate steps.
- **Extension Developer:** a store whose staged writes hold its only write lock implements `IHasSingleWriterStore` and runs its kit.
