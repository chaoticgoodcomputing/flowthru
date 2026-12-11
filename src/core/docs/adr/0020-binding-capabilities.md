---
status: accepted
contexts:
  - /src/core
exemplars:
  - /src/core/Flowthru.Core/Prelude/IAnd.cs
  - /src/core/Flowthru.Core/Data/Catalog/FileFormat.cs
  - /src/core/Flowthru.Core/Data/Catalog/CapableItemAnchor.cs
  - /src/core/Flowthru.Core/Data/Quality/CheckHonoring.cs
  - /src/core/Flowthru.Core.SourceGenerators/Catalog/ViewWithoutOptInAnalyzer.cs
---

# What a binding can do is a typed capability, checked at its declaration

A binding decides more than where an item lives. It decides whether the item can be read as a stream, written as a stream, staged before it is published, or handed to an engine in place. Before this decision a binding said so with runtime flags (`SupportsStreaming`, `CanStage`, `IsAddressable`), so `.AsStream()` on an item whose production binding can't stream failed when the run reached it. Checks had the same problem the other way round: a view such as `.AsStream()` didn't carry its item's checks, and nothing said which timings a view could honor.

## Decided

- **A capability is an interface on a binding description, and its obligation is a typed factory.** `IStreamableBinding<TRow>` builds a streaming read view, `IStreamingSinkBinding<TRow>` a streaming sink, `IStagedWriteBinding<T>` a staged write, `IByteAddressableBinding` the bytes' location. `IInPlaceBinding` is a marker extended by `IBulkExportBinding`, `IBulkImportBinding` and `IByteAddressableBinding`. Each factory takes the `BindingContext`, so the compiler, not a flag, guarantees that a binding claiming a capability produces something that has it.
- **A binding has two halves: a format and a medium.** `IBinding<T, TFormat, TMedium>` names them. A file binding is `FileBinding<T, TFormat, TMedium>`, joining a `FileFormat<T, TSelf>` (Json, Csv, Parquet, …) with a `Medium<TSelf>` (Core's `LocalMedium`, from `AtPath`). A store that is both, such as a database table, derives from `StoreBinding<T, TSelf>` and fills both halves itself. A capability lives on the half that provides it: a format streams; a medium stages or knows where its bytes are.
- **`AtPath` is local only.** A path with a scheme (`s3://`, `https://`) fails pre-flight with a message pointing at the medium's own method. Remote locations get typed media (`OnS3(bucket).At(…)`), whose types carry their capabilities. Direct item factories keep parsing schemes. *(2026-12-11: amended by [0021](/src/core/docs/adr/0021-typed-media-built-by-a-factory-keyed-by-type.md). The scheme resolver is gone, and the direct item factories open local files only.)*
- **The Catalog Developer opts in on the anchor, and every arm is compiler-checked.** `.Streamable()`, `.StreamingSink()`, `.Staged()` and `.ByteAddressable()` wrap the requirement on the matching half in the Prelude's covariant intersection `IAnd<A, B>`. The anchor's `Bind` then accepts only bindings whose halves convert to the requirement, so each arm of an environment `switch` that lacks a capability is a compile error (CS0029) at the declaration. Opt-ins come before `Bind`, in any order.
- **Item properties stay `IItem<T>`; views are extension methods, guarded by an analyzer.** `Declare` keeps the evidence the opt-ins built for the selected environment's binding (after configuration overrides, which change values, never the binding's type). `.AsStream()` reads that evidence. FT1414 flags a view on an item whose declaration doesn't opt in, reading the declaration from source in the same project and from `DeclaredCapabilitiesAttribute`s that the generator writes on a catalog's assembly for other projects. Its code fix adds the opt-in.
- **Core reasons with access paths and honoring.** `IItem.Checking` (required, no default, implemented explicitly) gives an item's declared checks and the access path of this use: `InMemory`, `Streamed` or `InPlace`. Views give their origin's checks. One resolver, `CheckHonoring.Resolve(kind, timing, path, staged)`, says how a check at a timing is carried out: `Inline`, `SeparateRead`, `Staged` or `Unsupported(reason)`. Extensions never change timings; they only declare capabilities.
- **A dataset check at `BeforeRead` on a streamed read needs the reading step's outputs staged.** Its verdict arrives after the step has seen every row, so only staged outputs can still be discarded. Asked for explicitly otherwise, pre-flight fails (FT3015); left to `Auto`, the timing narrows. `flowthru catalog list` marks the narrowing and the view's path, and `--dry-run` lists each view's separate reads, staged commits and skipped checks.

## Considered options

- **Runtime capability flags** (`SupportsStreaming`, `CanStage`). Rejected: they fail at the call site, at run time, in the one environment that lacks the capability.
- **An item type per capability** (`IStreamableItem<TRow>`, `.AsStream()` defined only there). Rejected in favor of the analyzer: property types would grow with every combination of capabilities, and their type arguments would follow the order of the opt-ins.
- **One opt-in per capability plus named combinations.** Rejected once diagonal covariance (`IAnd`) let opt-ins accumulate on one anchor in any order.
- **Putting the protocol in the location string** (`AtPath("s3://…")`). Rejected: the binding's static type then can't say what the medium can do.
- **C# unions.** A union is a sum, not an intersection, and needs the .NET 11 runtime.

## Consequences

- **Catalog developer:** opt in where a view or a stage is needed; the build points at every environment whose binding can't. Remote files move from `AtPath` to a medium's method.
- **Flow developer:** `.AsStream()` on an item not declared streamable is a build error with a fix. A streamed read can't promise dataset checks before the step runs unless the step's outputs stage.
- **Extension developer:** formats derive from `FileFormat<T, TSelf>` and implement capability interfaces; media derive from `Medium<TSelf>`; stores derive from `StoreBinding<T, TSelf>`. No default interface members: conveniences are extension methods. Arm errors print the nested `IAnd<…>` type, and an anchor's capabilities are capped by the arity Core declares.
- **Core developer:** every `IItem` implementation decides `Checking`. The four places that tested `is ICheckedItem` read `item.Checking.Declared`, so views carry their origin's checks into pre-flight, on-demand runs and the cache.
