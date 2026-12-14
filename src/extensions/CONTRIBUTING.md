# Contributing to Flowthru Extensions

This document is for **Extension Developers** — adding new Catalog formats, Step types, or extensions to Flowthru's public interfaces. Extensions sit at the boundary between Core and the broader .NET ecosystem; they make Flowthru fit a team's stack without changing Core itself.

**Audience scope:** assumes familiarity with [examples/CONTRIBUTING.md](/examples/CONTRIBUTING.md) — Flow Developer and Catalog Developer vocabulary (Flow, Step, Schema, Catalog, Catalog Item, etc.). Terms defined here are the *additional* vocabulary specific to writing extensions.

See [/CONTRIBUTING.md](/CONTRIBUTING.md) for cross-cutting design rules (the three error phases, decision rules for where validation belongs).

## The Extension Pattern: Purpose → Coverage

Extensions follow a deliberate pattern. The starting question is always:

> What popular piece of a traditional ETL stack would fit well in Flowthru?

The answer (EFCore, Python, Parquet, GraphQL, Mermaid diagrams, etc.) becomes the extension's *purpose*. The follow-up question is the extension's *coverage*:

> With knowledge of how the target stack actually works, what maps onto Flowthru's [[Extension surface]], and how?

An extension is the bridge between those two questions: the target stack's mental model translated into Flowthru's extension points.

## The Three Extension Surfaces

Core exposes three primary surfaces for extension:

1. **New ways to bind Catalog items** — [[Binding (Extension Developer)|bindings]] (a format, a medium, or a store that is both), the [[Capability interface|capability interfaces]] their halves implement, and the format serializers, media and storage adapters they build. Most stack integrations land here (Csv, Excel, Parquet, Xml, EFCore, Http). See [Adding a data source](#adding-a-data-source).
2. **New ways to define Steps** — Step authoring patterns and runtime hosts (Python, GQL, source-generator-backed Step types).
3. **Public interfaces for cross-cutting concerns** — metadata providers, diagnostics sinks, schedulers. These don't add new ways to write a pipeline; they extend Flowthru's introspection or execution surface (Metadata.Json, Metadata.Mermaid, Metadata.Diagnostics).

The extension surface is broadcast through *open* (unclosed) polymorphic types — interfaces and abstract base classes Core exposes. An extension *closes* its slice of the surface by providing concrete implementations.

**Interfaces carry obligations only.** No public interface in Core or an extension has a default member, so implementing one means writing every member, even when the answer is `[]` or `null`. A convenience computed from those members is an extension method beside the interface (`ItemExtensions`, `CheckedItemExtensions`), never a defaulted member. An item reports what its live storage offers through its [[Storage facets]], so a view forwards them in one line. An architecture test fails any default member, and a new runtime project must be referenced from `Flowthru.Core.Architecture.Tests` so its interfaces are checked.

**`IItem` isn't an extension surface.** Core declares every item (`Item.Of<T>(…)…Bind(…)` in a catalog) and builds it from the binding the selected environment names. What an item can do comes only from its declaration's opt-ins, whose evidence its binding's halves build; Core never reads a capability off an item's own type or its adapter's. A class that implements `IItem<T>` together with `ISupportsStreamingSink<TRow>` or `ISupportsBulkImport` is never asked: no rung, view or sample finds it. A new data source is a binding.

**A step factory crosses a language boundary.** A Flow Developer writes a Step as a C# transform and wires it with `AddStep`, whatever engine runs it. An engine that runs C# Step logic, such as a query engine behind `IQueryable<T>`, plugs in behind `AddStep` through the container or view the Step consumes. It doesn't add an `Add<Extension>Step` of its own. An extension adds a step factory only when the Step's body is written in another language: Python source for `AddPythonStep`, SQL text for `AddDuckDbTransform`. A factory for any other reason splits Flow Developers' Steps by engine, so moving a Step to another engine means rewiring the Flow, not changing an Item's declaration.

## Adding a data source

A source of data, whether a new place for bytes, a new byte format or a new kind of store, is a binding. Never implement `IItem`.

1. **Pick the shape.** Bytes in existing formats at a new kind of place: a [[Medium]] (`Medium<TSelf>`) that any `FileFormat` goes on. A new byte format: a [[Format]] (`FileFormat<T, TSelf>`), which declares its `ByteEncoding` (a well-known one engines read natively, or `Opaque`) so an engine reading its items in place can check it. Something that owns both how and where (a database table, an API): a store (`StoreBinding<T, TSelf>`).
2. **Build the live object** in `CreateMedium` or `CreateAdapter(BindingContext)`: an `IStorageMedium` or an `IStorageAdapter<T>`. What its storage optionally offers (a fingerprint, an efficient count, staged-leftover cleanup, a storage kind) is an interface on that object, which [[Storage facets]] read.
3. **Declare every configuration key it reads.** Each value an operator may repoint without a rebuild is read in `WithValues` (a medium's, a store's) or `WithOptionValues` (a format's), keyed by its configuration key under `Flowthru:Catalog:<Label>`. `AcceptedKeys` (abstract on `Medium<TSelf>`, `FileFormat<T, TSelf>` and `StoreBinding<T, TSelf>`; a member of `IBinding<T>`) lists every one of them, set or not: `Path` for a local file, `Bucket` and `Key` for S3, `NullValues` for CSV (a list by its bare key), `[]` when nothing is configurable. A file binding accepts its medium's keys and its format's. Pre-flight fails any configured key the item's binding doesn't accept (FT3017), so a key you read but don't declare can never be overridden, and `IBindingLaws<T>` fails it: the kit records every key `WithValues` looks up and checks each is accepted.
4. **Offer each capability on the half that delivers it.** A Catalog Developer's [[Opt-in]] makes the compiler require a [[Capability interface]] on every environment's binding: `IStreamableBinding<TRow>` for `.Streamable()`, `IStreamingSinkBinding<TRow>` for `.StreamingSink()`, `IByteAddressableBinding` for `.ByteAddressable()`, `IBulkExportBinding` and `IBulkImportBinding` for `.BulkExportable()` and `.BulkImportable()`, `IDeletableBinding` for `.Transient()`, `IPersistentMedium` for `.Persistent()`, `IStageableBinding` for `.Staged()`. Say whether the half writes: a format that turns values into bytes implements `IWritableFormat`, a medium that can be written `IWritableMedium`, and a store that writes both. Without them a step can't write the item (FT1425 at build time, FT3013 at pre-flight). Core reads a few without an opt-in, because it picks what to do itself: internal staging (`IStagedWriteBinding<T>` over an `IStagingMedium`), and a [[Publish rung]] (`IInPlacePublishBinding`, `INativePublishBinding`, and the medium's bulk export and import).
5. **Add a builder member** that returns the binding: an extension on `BindingBuilder<T>`, on a format (`.OnS3(…)`), or on `ServiceBinding<T, TService>` after `b.Using<TService>()`.
6. **Run the kits** for every interface you implemented (below), and the binding's own (`IBindingLaws<T>`). A medium or format runs `IBindingLaws<T>` through a file binding that uses it.

A test that needs an item with given capabilities declares one too: `TestItems.Capable(…)` in `Flowthru.Tests.Kits` builds a declared item that opts into exactly the capabilities it's given.

## Laws Kits

Every extension surface has a [[Laws kit]]: an abstract `*Laws` test class that states what every implementation of an interface must do. The compiler checks that you wrote every member; the kit checks that each member keeps its promise (a staged write stays invisible until it's published, `Exists` agrees with `Load`, a streamed read yields the rows a load does). When you implement a surface, you run its kit.

1. **Find the kit.** Each kit names the interfaces it covers with `[LawsFor(typeof(…))]`. Core's kits live in `tests/helpers/Flowthru.Tests.Kits`, by area (`Catalog/`, `Storage/`, `Step/`, `Prelude/`, …): search for `LawsFor(typeof(IYourInterface` to find the one for your surface. An interface that only combines others (`IFormatSerializer<TRow>`) or a marker with no members (`IStagingMedium`) has no kit of its own; the kits of what it combines, or of the capability that requires it, cover it.
2. **Subclass it** in your extension's mirror test project, under `Laws/`, without the `I` prefix: `CsvBindingLaws : IBindingLaws<IEnumerable<Row>>`. The kit's abstract members are the factories it needs (a fresh adapter, sample rows, a missing source), so the compiler lists what your subclass must supply. Mark the subclass `[LawsSubject(typeof(TheImplementation))]` (an open generic for a generic type, once per implementation it covers). Every implementation must subclass the kits of every surface it implements, including internal ones (reach them through `InternalsVisibleTo` or the public factory that builds them) and decorators that only forward.
3. **Run it** with the project's tests. A kit that needs a live service uses the backend matrix and capability gates in [tests/extensions/CONTRIBUTING.md](/tests/extensions/CONTRIBUTING.md#backend-matrix), so it reports Inconclusive, not a failure, where the service is absent.

A failing law means the implementation is wrong or the kit is. Fix one of them; don't override the law for your implementation.

**A new implementation needs its kits in the same change.** `LawsKitCoverageTests` also finds every concrete type in a runtime assembly that implements a kit's interface, and fails unless a concrete laws subclass in the type's mirror test project runs that kit and names the type with `[LawsSubject]`. Naming a type also covers the types nested in it, and naming an abstract type covers the cases derived from it. The gate has an exemption list, empty today; an entry names the implementation and the surface and says why the laws can't run.

**A new interface needs a kit in the same change.** `LawsKitCoverageTests` (architecture tests) reads every `[LawsFor]` and fails on any public interface with members that no kit names. The kits are the list of extension surfaces; there's no hand-kept list to update. A kit for an interface your extension declares (a gateway, an engine) lives in your mirror test project, and that project gets a reference from `Flowthru.Core.Architecture.Tests` so the gate sees it. If only your own assembly implements an interface and nobody outside names it, make it `internal` instead: it isn't extension surface.

## Naming Convention

`Flowthru.Extensions.<Stack>`:

- For stack integrations, `<Stack>` is the integration partner: `EFCore`, `Python`, `Parquet`, `Excel`, `Xml`, `Http`, `GQL`.
- For cross-cutting extensions, `<Stack>` names the host concern the extension hooks into: `Metadata.Mermaid`, `Metadata.Json`, `Metadata.Diagnostics`.
- Sub-packages for variants on the same stack get a dotted suffix: `Flowthru.Extensions.EFCore.Npgsql` complements `Flowthru.Extensions.EFCore`. Use a sub-package when the variant has its own dependency footprint or audience.
- Source-generator companion packages use `.SourceGenerators`: `Flowthru.Extensions.Python.SourceGenerators` is the source-generator companion to `Flowthru.Extensions.Python`.

## Diagnostic ID Namespaces

Roslyn analyzer and source-generator diagnostic IDs are namespaced by extension. Bare `FT` (e.g. `FT1301`, `FT1303`) is reserved for Core; each extension under `src/extensions/` allocates its own short stable suffix and uses `FT<suffix>` for every `DiagnosticDescriptor.Id` it emits.

| Extension | Prefix | Example |
|-----------|--------|---------|
| `Flowthru.Extensions.Python` | `FTPY` | `FTPY1501` |
| `Flowthru.Extensions.DuckDB` | `FTDDB` | `FTDDB3001` |
| `Flowthru.Extensions.EFCore` | `FTEF` | `FTEF3001` |
| (future) `Flowthru.Extensions.SQL` | `FTSQL` | `FTSQL1501` |
| (future) `Flowthru.Extensions.Kafka` | `FTKFK` | `FTKFK1501` |

Mirrors the convention used elsewhere in the Roslyn ecosystem (`CS`, `CA`, `IDE`, `xUnit`): each owner controls a distinct namespace, so diagnostic provenance is obvious from the ID alone, version numbering is independent per owner, and there is no risk of an extension's diagnostic colliding with a future Core diagnostic.

Single spelling across code and docs — write `FTPY1501` in the `DiagnosticDescriptor.Id`, in error messages, and in prose. Never `FT-PY1501` (Roslyn IDs are alphanumeric-only; matching docs to the literal ID avoids confusion when readers grep for a diagnostic they saw in their build output).

Each extension's diagnostics ship with companion code fixes per Core's rule — see [src/core/CONTRIBUTING.md](/src/core/CONTRIBUTING.md#source-generators-and-code-fixes). A design-time-only error is a tax; a design-time error plus code fix is the feature.

## Quality Bar

Every extension must include:

1. **XML docs on public API**, written for the Flow/Catalog Developer audience. The same audience-scope rule as examples/ applies: if your XML doc requires Extension or Core context to understand, it's leaking. A Flow Developer reading IntelliSense should be able to use the extension without reading the source.
2. **A README per extension** explaining what stack the extension covers, what mental model the user should bring from that stack, and how to start using it. Diátaxis: this is reference + how-to-guide.
3. **Tests in `tests/extensions/<Extension>`** targeting **80% coverage**, including a [laws kit](#laws-kits) subclass for every extension surface the extension implements. See [tests/extensions/CONTRIBUTING.md](/tests/extensions/CONTRIBUTING.md) for the testing conventions and the `tests/helpers/` utilities.
4. **A worked example** in `examples/starter/` (for stack integrations that are entry-points for new users) or `examples/advanced/` (for compositions or production patterns). The worked example demonstrates the extension end-to-end in a runnable project — and is what downstream users will copy as a template.
5. **A skill shard** — `src/extensions/<Extension>/skill/SKILL.md`, the agent-facing companion to the README (see [The Skill Shard](#the-skill-shard)). Its frontmatter feeds the umbrella `flowthru` skill's generated extension index; its body is the deep skill a downstream agent pulls when a project uses the extension.

The Examples integration test exercises every worked example, which automatically exercises every extension. The [`FlowthruCoverage`](/examples/advanced/FlowthruCoverage/) advanced example then processes those coverage reports — extension coverage isn't a separate workflow. Tests in `tests/extensions/` cover the extension's *internals*; the worked example covers its *integration*.

## The Skill Shard

Every extension ships an agent [[Skill shard]] at `src/extensions/<Extension>/skill/SKILL.md`. It sits beside the README and serves the same audience the README's "Mental model" section does — a Flow/Catalog Developer meeting this stack — but written *for an agent working in a downstream project*, where a `README.md` isn't discoverable but a skill is. (The same convention extends to core packages that are optional add-ons from a Flow Developer's perspective — e.g. `src/core/Flowthru.FUnit/skill/SKILL.md` — the tooling scans `src/{extensions,core}/*/skill/SKILL.md`. The umbrella `flowthru` skill itself lives at `src/core/Flowthru.Core/skill/`.)

**The `skill/` subdir is mandatory, not cosmetic.** `npx skills add` copies the *entire directory* that contains the `SKILL.md` — its only exclusions are `metadata.json`, `.git`, and Python caches. A shard placed directly at `src/extensions/<Ext>/SKILL.md` would therefore drag the whole extension's `.cs` source and `.csproj` into the user's skills directory. Isolating each skill in its own `skill/` subdir (holding only skill markdown) is what keeps an install clean.

The shard is deliberately **not** `SKILL.md`'s default discovery target: it lives under `src/`, which no agent harness walks, so it never pollutes an in-repo session. It becomes discoverable two ways, both driven by the repo-root `.claude-plugin/marketplace.json` manifest that declares each `.../skill` dir:

1. **Aggregated** — its frontmatter is generated into the umbrella `flowthru` skill's `extensions.md` capability index (`scripts/generate-skill-extensions.mjs`), so an agent that has the umbrella skill can *discover* this extension and the command to pull it.
2. **Individually installable** — `npx skills add chaoticgoodcomputing/flowthru --skill flowthru-<ext>` installs the shard as a standalone deep skill.

This is the same **purpose → coverage** shape extensions already follow: the umbrella index is the purpose surface (what exists), the shard body is the coverage surface (how to use it).

### Format

```markdown
---
name: flowthru-<ext>                 # the `--skill` name; kebab-case, `flowthru-` prefixed
description: <what it does + "Use when …"> — shown by the skills CLI and Claude Code
metadata:
  flowthru:
    extension: Flowthru.Extensions.<Stack>   # the shippable package this shard documents
    surface: format | medium | database | engine | step | metadata
    capability: <one line — the umbrella index row; enough to recognize the capability>
    register: <the b.UseXxx() call, or a short note if none>
---

# flowthru-<ext>

<Deep skill body: mental model, register, wire/use, and the gotchas that produce
errors — distilled from the README, written imperatively for an agent. Not a copy
of the README; the README is human reference/how-to, the shard is agent how-to.>
```

The `metadata.flowthru` block is the machine-read contract. Keep `capability` to one line — it is the umbrella index entry, and the whole point is that an agent can scan fifteen of them at a glance. `surface` groups the extension in that index; use an existing value unless a genuinely new kind of surface appears (and if it does, extend the generator's group order in the same change).

### Code examples

A shard's code examples are transcribed from real example source, never hand-written: drop a `<!-- flowthru:snippet docs:<label> -->` sentinel and back it with a `#region docs:<label>` … `#endregion` range in a worked example (`scripts/generate-doc-snippets.mjs` / `sync-doc-snippets.mjs` — the same pipeline the docs use). The sync **auto-appends a `_(real source: …)_` provenance link inside each managed block** from the region's actual file path — do not hand-author attribution lines; the generated one is refreshed on every sync and can't point at the wrong file. Hand-authored source notes are appropriate only for a fenced block with no backing region (e.g. code quoted verbatim from a README because no worked example exercises the API yet) — mark those `_(source: … README)_` and treat the missing worked example as a Quality-Bar gap.

### Linking

Link to a specific repo project, example, or source file by its **absolute `https://github.com/chaoticgoodcomputing/flowthru/…` URL** — `/blob/main/<path>` for a file, `/tree/main/<path>` for a directory — never a repo-relative path like `examples/starter/…`. A shard (and the umbrella `flowthru` skill) is read from an *installed copy* in a downstream project, where a repo-relative path resolves to nothing: an absolute URL is clickable for a human and directly fetchable for an agent. The lone exception is a link to a sibling file *inside the same skill* (the umbrella's subdocs cross-reference each other with plain relative names), which must stay relative so it resolves against the installed copy rather than pulling the reader back to the repo.

### Freshness

`extensions.md` is a generated artifact under the documentation-honesty model recorded in [`docs/adr/`](/docs/adr): a `--check` freshness test (`nx affected -t test`) fails if a shard changed without regenerating, and CI's `git diff --exit-code` catches an un-regenerated commit. Editing a shard's frontmatter means regenerating the index in the same change — never hand-edit the generated block in `extensions.md`.

## Compiler-Enforced Coverage (Design Intent)

The extension surface is designed so that **changes to Core fail extensions at compile time, not at runtime.** When Core adds a method to an interface or a variant to a public abstract base, every extension that closes that slice of the surface should fail to compile until updated.

The intent: docs can't go stale because the compiler refuses to let them. If you discover a Core change that didn't surface as a compile-time signal in dependent extensions, treat that as a Core bug — file an issue against Flowthru.Core.

Two architecture tests keep this true. `InterfaceObligationTests` fails a public interface member with a body, so a new member is always a compile error in every implementer, never a silent default. `LawsKitCoverageTests` fails a public interface with no [laws kit](#laws-kits) and an implementation that runs none of its kits, and a kit's abstract factories are compile errors in every subclass until it supplies them, so adding a law or a factory to a kit reaches every implementation's tests.

## Glossary

### Roles

**Extension Developer**: The role that builds Flowthru extensions — adding new Catalog formats, Step types, or type-safety patterns that feel native to Flowthru's API surface. Works at the boundary between Core and the broader .NET ecosystem.

**Responsibilities:**
- Add Catalog formats (databases via EFCore, file formats like Parquet/Excel)
- Add Step types (Python and Spark steps)
- Add type-safety patterns (typed wrappers for Spark/ML.NET DataFrames)
- Honor the three error phases ([[Design-time error|design-time]], [[Pre-flight error|pre-flight]], [[Runtime error (phase)|runtime]]) — push validation as early as possible
- Meet the [Quality Bar](#quality-bar) for every extension

_Avoid_: plugin developer (Flowthru extensions are first-class citizens, not plug-ins)

### Extension Developer Vocabulary

**Binding (Extension Developer)**: An `IBinding<T>`, the description a format or store package returns from a member it adds to `BindingBuilder<T>` (or to `ServiceBinding<T, TService>` after `Using<TService>()`). Immutable, and pure: it declares its `ServiceDependencies`, `ResourceChecks`, `StructuralChecks` and `Traits` without I/O or services, rebuilds itself from configured values in `WithValues` and lists every key it reads there in `AcceptedKeys`, and builds the live storage adapter only in `CreateAdapter(BindingContext)`, which carries the item's label, its configuration, the directories of the host's roots and its services. A file binding is a [[Format]] half and a [[Medium]] half (`FileBinding<T, TFormat, TMedium>`); a store is both halves at once (`StoreBinding<T, TSelf>`). What the halves implement are its [[Capability interface|capability interfaces]].
_Avoid_: storage adapter (the live object it builds), item builder (the format-on-anchor chain bindings replaced)

**Capability interface**: An interface a binding's [[Format]] or [[Medium]] half implements to say what it can do, with a typed factory as its obligation: `IStreamableBinding<TRow>` builds a streaming read view, `IStagedWriteBinding<T>` a staged write, `IByteAddressableBinding` the bytes' location, `IStageableBinding` a staging item's binding, `INativePublishBinding` a store's own publish copy, `IDeletableBinding` the delete behind `.Transient()`. A Catalog Developer's [[Opt-in]] makes the compiler require it on every environment's binding, so a capability can't be claimed without being delivered. Formats derive from `FileFormat<T, TSelf>`, media from `Medium<TSelf>`, and a store that is both from `StoreBinding<T, TSelf>`.
_Avoid_: capability flag (the old runtime `SupportsStreaming`/`CanStage`/`IsAddressable` flags this replaces)

**Staged in-place capability**: A [[Capability interface]] that lets an engine's in-place write be staged, so the target's checks judge what the engine wrote before it is published. `IStagedBulkImportBinding<T>` on a medium half builds an `ISupportsStagedBulkImport<T>`, whose import channel stages instead of committing (Npgsql leaves the `COPY`'s transaction open); a format that is `IStagedWriteBinding<T>` over a medium that is both `IStagingMedium` and `IByteAddressableBinding` gives the engine a stage's location to write to (`ISupportsStagedByteLocation<T>`). Core drives the stage, the checks and the publish or discard; without one, a `BeforeWrite` check on an in-place write can't be honored.
_Avoid_: transactional import, two-phase write

**Internal staging**: The staging a binding does inside one store and one write, hidden from Catalog Developers: a format that is `IStagedWriteBinding<T>` over a medium that is `IStagingMedium` (a hidden file then a rename, a transaction then a commit). Core drives it (stage, check, publish or discard) for any item whose binding has it; there is no opt-in. An item with a staging item doesn't use it for a step's write: the explicit staging wins.
_Avoid_: implicit WAP, hidden staging item

**Staging derivation**: How a binding gives an item's staging item its binding when the Catalog Developer writes `.Staged()` with no argument: the medium half (or a store) implements `IStageableBinding`, whose `DeriveStaging<T>(StagingRequest<T>)` returns any `IBinding<T>` somewhere other than the item. Core has no opinion on where: the extension decides. A local file re-homes its format on a hidden `.staging` directory (`StagingRequest<T>.OnMedium`); an EF Core table returns its own binding pointed at a staging table in a derived schema; a binding may also stage in another medium, format or store entirely. Pure description: no I/O, no services. Without it `.Staged()` doesn't compile for that binding, and the Catalog Developer gives one with `.Staged(b => …)`.
_Avoid_: staging resolver, staging provider

**Environment invariant**: A fact about an item's binding that must be the same in every environment: an `EnvironmentInvariant` record that a binding description, or one of its halves, reports by implementing `IEnvironmentInvariantBinding`. Pre-flight evaluates every environment's arm of each declared item, not only the selected environment's, and fails an item whose arms report unequal invariants of one type, with the error that invariant's `Varies` builds; an arm that reports none of that type (a binding of another kind) doesn't take part. Reporting is pure description, like the binding: no I/O and no services, read from the arms as declared, before configuration overrides. A binding reports an invariant only for a choice it can make; one that can't make the choice reports nothing, so it has no opinion rather than a default that every other environment must match. Use one for a choice that changes how an item writes or what is checked, such as the bulk save of an EF Core table or query binding (FTEF3003), never for a value configuration may repoint.
_Avoid_: environment constraint (a constraint restricts how steps use an item), cross-environment check (a check judges data)

**Publish rung**: A way Core can publish a staging item to its item, chosen at pre-flight with no I/O and reported in the run log: *in-place commit* (both medium halves are `IInPlacePublishBinding`s whose `ISupportsInPlacePublish` stores pair, for local files a rename on one volume), *native copy* (the item's store copies the staging data itself, when both are `INativePublishBinding`s whose `ISupportsNativePublish` stores pair, like an `INSERT … SELECT` between two tables of one database; otherwise the staging item's bulk export into the item's bulk import), or *copy* through .NET from any readable staging item into any writable item. An extension offers the first two through capability interfaces, and they pair only when both sides offer them; it never decides when publishing happens. None possible is FT3022.
_Avoid_: promotion strategy, publish mode

**Step run**: The `StepRun` a scheduler passes to `IStepNode.Execute(run)`: the run's state for one step, which the step hands on to `StepInputs.Load(run, item)`, `StepOutputs.Save(run, …)` and an in-place view's `CheckBeforeRead(run)` and `WriteBytes(run, …)`. Loading and saving through it is what makes a step refuse marked items, record its checks and write staged items to their staging items; `item.Load()` and `item.Save(…)` run outside any run. A test executes a step alone with `StepRun.Detached(step)`.
_Avoid_: step context

**Provisioning (Extension Developer)**: A live store that can create where it writes implements `ISupportsProvisioning`. `Provision()` creates what is missing and only adds; it reports the [[Namespace]] and each table it created, with the provider's object ID for each, and Core records them. A store whose provider gives tables a stable identity (a PostgreSQL table's OID, a SQLite table's definition) reports `Table` and implements `IdentifyTable` and `DropTable(table, expectedObjectId)`; one whose provider gives namespaces one (a PostgreSQL schema's OID) also reports `Namespace` (a credential-free key and a display) and implements `IdentifyNamespace()`, `ListNamespace()` and `DropNamespace(expectedObjectId)`. Each drop checks the ID again in the same transaction, and never takes anything with it: no `CASCADE`, so a namespace that still holds something, or a table something depends on, fails and stays. Core decides when to provision, what to record, and what `flowthru clean` drops; the store never drops on its own. A store with no identity for either reports `null` and may still create tables.
_Avoid_: ephemeral resource, setup hook

**Storage facets**: The `StorageFacets` record every item returns from `IItem.StorageFacets`: the optional operations its live storage offers (fingerprint, efficient count, staged-leftover cleanup) and its storage kind. `StorageFacets.Of(adapter)` reads them off a storage adapter; a view returns its origin's. Callers read them through `ItemExtensions` (`item.TryGetFingerprint()`, `item.StorageKind()`), never off the record by hand. A capability a Catalog Developer opts into (a bulk export, a streaming read) isn't a facet: it is evidence the declaration's binding builds.
_Avoid_: capabilities (an item's [[Capability|capabilities]] are what its declaration opts into; facets are what its live storage offers), storage traits (`BindingTraits` are fixed facts about a binding)

**Medium factory**: The `IStorageMediumFactory<TMedium>` a remote [[Medium]]'s package registers in its `UseX()`, which builds the live medium for one description. It holds what a description mustn't: clients, gateways, caches, concurrency caps. The medium record finds it in the host's services by its own type, so there is no scheme dispatch, and a host swaps it (a test `HttpClient`, an offline gateway) without changing any binding.
_Avoid_: storage-medium provider, resolver (the scheme-keyed dispatch this replaces)

**Extension surface**: The set of open (unclosed) polymorphic types in Core that Extension Developers implement to add new capability. Three primary surfaces: new Catalog entry types, new Step types, and public interfaces for cross-cutting concerns (metadata, diagnostics). An extension *closes* its slice of the surface by providing concrete implementations of the relevant interfaces or abstract base classes. Every public interface on it has a [[Laws kit]], and the kits are its list: `LawsKitCoverageTests` derives the surfaces from them.
_Avoid_: plugin API, extension point (too generic — Flowthru's surface is type-shaped, not callback-shaped)

**Document upgrader**: An `IDocumentUpgrader` an extension registers (`RegisterDocumentUpgrader`) to take a versioned document it persists — durable state such as a local store's data, offered to `flowthru migrate` as an `IVersionedDocument` (`RegisterVersionedDocument`) — from one schema version to the next. It works on the document's raw JSON, never on the current C# types, so a document written by an older build stays readable after the types change. The migrator chains upgraders in version order and stamps each new version.
_Avoid_: migration (the whole run of upgraders is the migration), converter

**Skill shard**: The agent-facing `SKILL.md` an extension ships at `src/extensions/<Extension>/skill/SKILL.md` — the companion to its README, written for an agent working in a downstream project. The `skill/` subdirectory is load-bearing, not cosmetic: `npx skills add` copies the whole directory containing a `SKILL.md`, so a shard placed directly in the package directory would drag the extension's `.cs` and `.csproj` files into a user's skills directory. Its `metadata.flowthru` frontmatter (`extension`, `surface`, `capability`, `register`) is generated into the umbrella `flowthru` skill's `extensions.md` capability index; its body is a standalone deep skill installable via `npx skills add … --skill flowthru-<ext>`. See [The Skill Shard](#the-skill-shard).
_Avoid_: skill file (ambiguous with the umbrella skill), extension skill doc (the shard is a skill, not documentation about one)

**Wide vs narrow transform (Extension Developer)**: Spark's dependency vocabulary, adopted to classify step logic by whether it can stream. A *narrow* transform (map, filter) emits each output row from bounded per-row context, so it runs in O(batch) memory over a streaming source; a *wide* transform (global sort, dedup, aggregate, join) must consume its entire input before emitting any output, so it can never stream — it either materializes the eager view or delegates to an engine that executes it outside the CLR. Flowthru is single-node, so the operative property here is "cannot stream," not Spark's "requires a shuffle." The Flow Developer entry, [[Wide vs narrow transform (Flow Developer)]], classifies the same split by what a Step *author* can see — all of its input before emitting — rather than by streamability; the two agree on which transforms are wide.
_Avoid_: pipeline breaker, blocking operator (the database-literature synonyms — "pipeline" is on the core DAG entry's avoid list, and "blocking" reads as thread semantics in .NET), batch operation ("batch" in Flowthru means a stream *chunk* — `BatchSize`, O(batch) — so the phrase would invert its meaning), barrier / breaker ("breaker" reads as the circuit-breaker resilience pattern)
