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
- **`AtPath` is local only.** A path with a scheme (`s3://`, `https://`) fails pre-flight with a message pointing at the medium's own method. Remote locations get typed media (`OnS3(bucket).At(…)`), whose types carry their capabilities. Direct item factories keep parsing schemes. *(2026-12-11: amended by [ADR-0032](/docs/adr/0032-typed-media-built-by-a-factory-keyed-by-type.md). The scheme resolver is gone, and the direct item factories open local files only.)*
- **The Catalog Developer opts in on the anchor, and every arm is compiler-checked.** `.Streamable()`, `.StreamingSink()`, `.Staged()` and `.ByteAddressable()` wrap the requirement on the matching half in the Prelude's covariant intersection `IAnd<A, B>`. The anchor's `Bind` then accepts only bindings whose halves convert to the requirement, so each arm of an environment `switch` that lacks a capability is a compile error (CS0029) at the declaration. Opt-ins come before `Bind`, in any order.
- **Item properties stay `IItem<T>`; views are extension methods, guarded by an analyzer.** `Declare` keeps the evidence the opt-ins built for the selected environment's binding (after configuration overrides, which change values, never the binding's type). `.AsStream()` reads that evidence. FT1414 flags a view on an item whose declaration doesn't opt in, reading the declaration from source in the same project and from `DeclaredCapabilitiesAttribute`s that the generator writes on a catalog's assembly for other projects. Its code fix adds the opt-in.
- **Core reasons with access paths and honoring.** `IItem.Checking` (required, no default, implemented explicitly) gives an item's declared checks and the access path of this use: `InMemory`, `Streamed` or `InPlace`. Views give their origin's checks. One resolver, `CheckHonoring.Resolve(kind, timing, path, staged)`, says how a check at a timing is carried out: `Inline`, `SeparateRead`, `Staged` or `Unsupported(reason)`. Extensions never change timings; they only declare capabilities.
- **A dataset check at `BeforeRead` on a streamed read needs the reading step's outputs staged.** Its verdict arrives after the step has seen every row, so only staged outputs can still be discarded. Asked for explicitly otherwise, pre-flight fails (FT3015); left to `Auto`, the timing narrows. `flowthru catalog list` marks the narrowing and the view's path, and `--dry-run` lists each view's separate reads, staged commits and skipped checks.

### Amendment (2026-12-11): in-place views

- **`.InPlace()` is the in-place view, and each operation demands the capability it uses.** `item.InPlace()` returns `InPlaceView<T>`, available when the declaration opts into any in-place capability: `.ByteAddressable()`, or the new `.BulkExportable()` and `.BulkImportable()` on the medium half. `LocateBytes()` and `WriteBytes(…)` demand byte-addressability; a bulk transfer's source demands bulk export and its target bulk import. Operations mark the capability each parameter needs with `[DemandsCapability]`, and FT1414 reads it, so a view passed straight to an operation needs that operation's opt-in at build time. An item built directly from an adapter takes its capabilities from the adapter's types, as `.AsStream()` does.
- **The runtime flags are gone.** `ISupportsByteLocation.IsAddressable`, the item-level `LocateBytes()` extension, `BindingTraits.StagesWrites` and `FileFormat.StagesWrites` are removed. Only a medium locates bytes. Whether an item stages is evidence from its binding's halves: a format that is `IStagedWriteBinding<T>` on a medium that is `IStagingMedium` stages, whether or not the declaration says `.Staged()`, which makes the compiler check it in every environment. `ISupportsStagedWrite<T>.CanStage` stays, as the store's own refusal after the evidence (an EF Core context whose provider can't hold a transaction).
- **An engine's in-place write is honored like any write, through stages its binding offers.** `IStagedBulkImportBinding<T>` (a staged native import) and a medium that is both staging and byte-addressable (a stage file the engine writes to) let the checks judge what the engine wrote before it is published: `BeforeWrite` and `AfterWrite` both run on the stage. Without one, `BeforeWrite` is `Unsupported`: asked for explicitly, pre-flight fails (FT3015); left to `Auto`, it narrows, and only `AfterWrite` runs, on a separate read. A read in place runs `BeforeRead` on a separate read first. `catalog list` and `--dry-run` show in-place writes as well as reads.

### Amendment (2026-12-11): `.Staged()` means a staging item

- **`.Staged()` no longer opts into internal staged writes.** It gives the item a staging item ([ADR-0033](/docs/adr/0033-write-audit-publish.md)), and requires every arm's medium half to be an `IStageableBinding<TSelf>` that derives the staging binding. *(2026-12-11: now the non-generic `IStageableBinding`, whose derivation returns any binding; see the amendment in [ADR-0033](/docs/adr/0033-write-audit-publish.md).)* `.Staged(b => …)` gives the staging binding explicitly and requires nothing. Internal staging (`IStagedWriteBinding<T>` on an `IStagingMedium`) has no opt-in: it is evidence from the halves, hidden from Catalog Developers. `CapabilityEvidence.Staged` now carries the stageable half. The view is `.Staging()`, gated by FT1414 like `.AsStream()` and `.InPlace()`.

### Amendment (2026-12-11): requirements on storage are opt-ins, and negotiation reads only the evidence

- **`.Persistent()` is an opt-in on the medium half.** It requires every arm's medium half to be an `IPersistentMedium`, a marker with no members, so a `Bind` arm that keeps the item in memory is CS0029 at the declaration. Core's `LocalMedium` and `DirectoryBinding`, and the S3, HTTP, EF Core and Google Sheets bindings, persist. It replaces `.Constrain(t => t with { IsPersistent = true })`, which pre-flight compared against the selected environment's adapter; see the amendment in [ADR-0011](/src/core/docs/adr/0011-items-bound-in-place-per-environment.md). Restrictions on use (`.ReadOnly()`, `.WriteOnly()`, `.MaxWriters(n)`, `.MaxReaders(n)`) are not capabilities: any binding satisfies them, so they ask nothing of the halves. `DeclaredCapabilitiesAttribute` carries them as `Restrictions`, so FT1102 and FT1415 judge a step's use of an item declared in another project.
- **A bulk transfer's streaming rung reads the evidence, not the adapter.** The source streams when it is declared `.Streamable()` and the target sinks when it is declared `.StreamingSink()` (and isn't `.ReadOnly()`). The negotiator used to fall back to the selected environment's adapter, so a rung could exist in one environment and not another without the declaration saying so. The native rung still reads the adapters' facets; that is the next step.

## Considered options

- **Keeping `RequireNative` beside in-place views** (2026-12-11). Rejected: the in-place view already says "this transfer runs natively", and an option on the verb would be a second way to say it, checked only at pre-flight.
- **A `.Staged()` opt-in required for any staging** (2026-12-11). Rejected: ordinary bindings already stage implicitly through their halves, and the WAP ruling keeps that invisible staging; `.Staged()` stays the way to make the compiler require it.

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
