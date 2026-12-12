---
status: accepted
contexts:
  - /src/core
  - /src/extensions
  - /tests/core
  - /tests/extensions
exemplars:
  - /tests/core/Flowthru.Core.Architecture.Tests/LawsKitCoverageTests.cs
  - /tests/helpers/Flowthru.Tests.Kits/LawsForAttribute.cs
  - /tests/helpers/Flowthru.Tests.Kits/Storage/ISupportsStagedWriteLaws.cs
  - /tests/extensions/Flowthru.Extensions.AWS.S3.Tests/Contract/S3GatewayLaws.cs
---

# Every extension surface has a laws kit

*(2026-12-11: moved here from Core's ADR directory, where it was number 24, because Core and the extensions decide it together. Core leaves that number unused.)*

[Extension interfaces carry obligations only](/docs/adr/0030-extension-interfaces-carry-obligations-only.md), so the compiler makes an implementer write every member. It can't say whether the members keep their promises: that a staged write stays invisible until it's published, that `Exists` agrees with `Load`, that a streamed read yields the rows a load does. Laws kits say that. Until now a kit existed only where someone had written one: about a dozen kits, each run by a few of the implementations it covers, beside some sixty public interfaces with members and no kit at all.

## Decided

- **Every public interface that declares a member has a laws kit.** A kit is an abstract `*Laws` test class (or, for a backend matrix, a class generic over its backends) marked `[LawsFor(typeof(TheInterface))]` once per interface it covers. Core's kits live in `Flowthru.Tests.Kits`; a kit for an extension's own interface lives in that extension's mirror test project.
- **The surfaces are derived from the kits.** `LawsKitCoverageTests` reads every `[LawsFor]` in the test assemblies the architecture tests reference and fails on any public interface of a runtime assembly that declares a member and that no kit names. It also fails a `[LawsFor]` that names something that isn't public surface, so a kit can't outlive its interface. There is no hand-kept list of surfaces.
- **An interface with no members of its own needs no kit.** A marker (`IStagingMedium`, `IInPlaceBinding`) or an interface that only combines others (`IFormatSerializer<TRow>`) adds no obligation. The kits of what it combines, or of the capability that requires it, cover it.
- **An interface only Core implements is internal, unless hosts need to name it.** `ICheckedItem`, `IHasResourceChecks`, `IHasBindingTraits` and `IInvalidItemRecorder` *(2026-12-11: `IInvalidItemRecorder` is deleted; a run's marks are read from its recorded metadata)* were public facets that only Core's own items implement and only Core reads; they are internal now, and `ItemChecking` exposes only its access path. Interfaces only Core implements but hosts and extensions name in signatures or may decorate (`IFlowthruService`, `IFlowthruBuilder`, `IEnvironmentCatalog`) keep a kit run against Core's implementation. `IHasBuiltinChecks` stays public with a kit, because a view outside Core forwards it.
- **Every in-repo implementation runs its kit**, internal implementations included: Core's in `Flowthru.Core.Tests`, each extension's in its mirror test project. An implementation that needs a live service runs through the backend matrix and its capability gate.

## Considered options

- **A hand-kept list of extension surfaces, checked against the kits.** Rejected: the list is one more thing to forget, and it drifts the way the kit coverage drifted.
- **Match kits to interfaces by name** (`IStorageAdapterLaws` covers `IStorageAdapter`). Rejected: one kit often covers several interfaces (a staged write and the write it hands back), and a name is easy to get subtly wrong. The attribute is explicit and checked.
- **Exempt interfaces that only Core implements.** Rejected: an exemption list is a hand-kept list. An interface is either extension surface, with a kit, or internal.
- **Gate that every implementation runs its kit.** Not done: mapping a kit subclass to the type it builds needs either a second attribute or kits generic over the implementation type. Coverage of implementations is a review concern for now. *(2026-12-11: done with a second attribute; see [every implementation runs its kits](/docs/adr/0037-every-implementation-runs-its-kits.md).)*

## Consequences

- **Extension developer:** implementing an interface means subclassing its kit; its abstract factories are what the compiler asks you for. Declaring a new public interface means writing its kit, or making it internal.
- **Core developer:** a new public interface fails the architecture tests until its kit exists. Adding a law to a kit reaches every implementation at once; adding a factory to a kit is a compile error in every subclass.
- **Architecture tests** reference `Flowthru.Tests.Kits` and the extension test projects that hold kits for their own interfaces.
