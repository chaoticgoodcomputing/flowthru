---
status: accepted
contexts:
  - /src/core
  - /src/extensions
exemplars:
  - /tests/core/Flowthru.Core.Architecture.Tests/InterfaceObligationTests.cs
  - /src/core/Flowthru.Core/Data/Catalog/ItemExtensions.cs
  - /src/core/Flowthru.Core/Data/Storage/StorageFacets.cs
---

# Extension interfaces carry obligations only

*(2026-12-11: moved here from Core's ADR directory, where it was number 22, because Core and the extensions decide it together. Core leaves that number unused.)*

Flowthru's public interfaces are what an Extension Developer implements: `IItem`, `IBinding<T>`, `IStorageMedium`, `IStepNode`, `IFlowSink<T>`, the pre-flight hooks, the Python executor and launcher. Many of them grew default members: a property that returned `[]`, a probe that passed, a convenience that read a facet off the item. A default member is a promise nobody has to keep. An implementer never sees it, a wrapper forgets to forward it, and the default answers for them. `RelabelledView` reported no fingerprint because `IItem.TryGetFingerprint` defaulted to `null`. A laws kit can't cover a member the implementer never wrote.

## Decided

- **A public interface in a Flowthru assembly declares only members without a body.** No default members, no static members with a body, no fields. Static abstract members are obligations and stay. An architecture test reflects over every runtime assembly under `src/` and fails on any public interface member with a body, and on any runtime project the test doesn't load. *(2026-12-11: amended. The test also reflects over the test assemblies the architecture project references, `Flowthru.Tests.Kits` and the offline gateway backends among them, so test-only interfaces such as `ISheetsGatewayBackend` and `IS3GatewayBackend` carry obligations only too.)*
- **What an implementer must decide is an obligation.** A member whose old default was a real answer (`ServiceDependencies`, `MinimumDepth`, `ProbeWriteTarget`, `DeclaredUncacheableReason`, the binding's checks and traits, the launcher's `Identity`) is now abstract. Implementers write the answer, even when it's `[]` or `null`.
- **What a caller derives is an extension method.** A convenience computed from obligations lives in a static class next to the interface: `ItemExtensions` (`TryGetFingerprint`, `HasEfficientCount`, `GetCountAsync`, `StorageKind`, `Metadata`), ~~`CheckedItemExtensions.RunChecksAt`~~ *(2026-12-11: removed. Checks run against the run's state, which the caller passes.)*. They are methods, not properties, so `item.StorageKind()` and `item.Metadata()` take parentheses.
- **An item's storage capabilities are one obligation.** `IItem.StorageFacets` returns a `StorageFacets` record (fingerprint, count, bulk export, bulk import, leftover cleanup, storage kind) that `StorageFacets.Of(adapter)` reads off an adapter by type test. A view forwards its origin's record in one line, and a view that hides a capability says so with `with { BulkImport = null }`. This replaces six defaulted `TryGet*` members, which each view had to remember to forward. *(2026-12-11: amended. `StorageFacets` no longer has `BulkExport` or `BulkImport`, and `TryGetBulkExport`/`TryGetBulkImport` are gone: a bulk export or import is a capability the declaration opts into (`.BulkExportable()`, `.BulkImportable()`), and only its evidence is read. Facets keep what the live storage optionally offers with no opt-in: a fingerprint, an efficient count, staged-leftover cleanup and the storage kind. `IItem` isn't an extension surface: a new data source is a binding. See the amendment in [ADR-0020](/src/core/docs/adr/0020-binding-capabilities.md).)*
- **A stream sink fails as a value.** `IFlowSink<T>` is `Open()`, `WriteBatch(batch)` and `Complete()`, each a `FlowIO<FlowUnit>`. `FlowSource.Into` stops pulling at the first failure and returns it unchanged, so a sink's typed error (a failed check) needs no exception to carry it.
- **Untyped access is gone.** `IItem.LoadUntyped` and `SaveUntyped` had no callers in `src/`.

## Considered options

- **Keep the defaults and add laws kits.** Rejected: a kit tests what an implementer wrote, and a default is exactly what they didn't write.
- **C# 14 extension properties.** Rejected for now: the repository's formatter can't parse extension blocks yet. Extension methods carry the same split, and the call sites change by a pair of parentheses.
- **Keep `TryGet*` as separate abstract members.** Rejected: six forwarding members per view, and a forgotten one is silently wrong. One record forwards in one line.
- **Ship a code fix for the call-site changes.** Not needed: every change is a compile error with an obvious fix (add the member, add parentheses), and the upgrade guide lists them.

## Consequences

- **Extension developer:** implementing an interface means writing every member. The compiler lists what's missing, and nothing answers silently for you. A new storage capability goes in `StorageFacets` and `StorageFacets.Of`, not on `IItem`.
- **Core developer:** a convenience goes in an extension class. The architecture test fails a default member and names it. Adding an interface member breaks every implementer, which is intended: alpha releases break interfaces rather than paper over them.
- **Laws kits** cover each interface's whole surface, because the whole surface is what the implementer wrote.
