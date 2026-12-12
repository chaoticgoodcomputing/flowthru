---
status: accepted
contexts:
  - /src/core
  - /src/extensions
  - /tests/core
  - /tests/extensions
exemplars:
  - /tests/core/Flowthru.Core.Architecture.Tests/LawsKitCoverageTests.cs
  - /tests/helpers/Flowthru.Tests.Kits/LawsSubjectAttribute.cs
  - /tests/helpers/Flowthru.Tests.Kits/Catalog/IBindingLaws.cs
  - /tests/extensions/Flowthru.Extensions.EFCore.Npgsql.Tests/Laws/FingerprintingNpgsqlCopyLaws.cs
---

# Every implementation runs its kits, and a binding's kit checks the adapter it builds

[Every extension surface has a laws kit](/docs/adr/0031-every-extension-surface-has-a-laws-kit.md), but whether an implementation ran its kit was left to review. Review missed it: `S3Medium` publishes in place and ran no in-place publish laws, the fingerprinting adapters and the migration-owned document store ran none at all, and `IBindingLaws` checked only that a binding builds without I/O, never that the adapter it builds can do what the binding's halves say.

## Decided

- **A laws subclass names what it covers.** `[LawsSubject(typeof(TheImplementation))]` marks a concrete laws subclass (or a backend-matrix class) once per implementation it runs; an open generic names a generic type. Naming a type covers the types nested in it, and naming an abstract type covers the cases derived from it, so a closed family of records is named once.
- **The gate pairs implementations with surfaces.** `LawsKitCoverageTests` finds every concrete type in a runtime assembly that implements, or derives from, a type some kit names. Each pair passes only if a laws subclass in the type's mirror test project (`<Assembly>.Tests`) has that surface in its kit chain and names the type. A pair the laws can't reach goes on an exemption list that says why; the gate fails an entry the pair no longer needs. The list is empty.
- **A binding's kit builds the adapter.** `IBindingLaws<T>` builds the adapter in the subclass's `Context`, and asserts that the markers (`IWritableFormat` and `IWritableMedium`, or `ReadOnlyReason` for a store) agree with the adapter's `StorageTraits.CanWrite`. Where the binding is writable it saves and loads each of the subclass's `SampleValues`. A binding whose adapter needs a live store gives the round trip its own context through `RoundTripContextAsync`, so the build law still runs offline.
- **A medium's kit covers the edges.** `IStorageMediumLaws` also requires that an overwrite with a shorter payload truncates, an empty payload round-trips, a write reads from a stream that can't seek, and a read of something missing fails as a value, not a throw.

## Considered options

- **Kits generic over the implementation type** (`IStorageAdapterLaws<TAdapter, T>`). Rejected: every kit and subclass changes shape, and a decorator's laws would name the type they test only through a type argument the gate still has to read.
- **Infer the implementation from the kit's factories** (the type a subclass's `CreateAdapter` returns). Rejected: factories return the interface, and a binding's laws build the implementation indirectly through the catalog, so the real type is known only at run time.
- **Exempt forwarding decorators.** Rejected: a decorator that forgets a capability, or forwards one to the wrong member, is the kind of bug the laws catch, and running them costs one more fixture.

## Consequences

- **Extension developer:** a new implementation fails the architecture tests until a laws subclass in its mirror test project names it. A binding's laws supply `SampleValues` when the binding is writable, and override `Context` when building the adapter needs services.
- **Architecture tests** reference every mirror test project that holds laws subclasses, not just the ones holding kits.
