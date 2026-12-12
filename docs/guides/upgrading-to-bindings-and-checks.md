---
title: Upgrading to Bindings and Checks
description: Release notes for the catalog bindings, checks, item tests and observations release. Lists every breaking and user-visible change, with what to do about each.
review: draft
---

This release changes how a catalog item is declared. An item now names its storage with `.Bind(b => …)` and declares the data-quality rules it promises. Checks run at timings you choose, their results are cached, FUnit can test them against fixture files, and `.Observe` records values every run.

`CHANGELOG.md` is generated from commit subjects when a release is cut, so it lists *what* changed. This page says what you have to *do*: breaking changes first, then behaviour that changed without breaking the build, then what's new.

## Breaking changes

### Items bind in place; the builder chain is gone

The format-on-anchor chain and `.Build()` are removed (`Item.Of<T>("x").Json().AtPath(…).Build()`), along with `CatalogAbstract.CreateItem(…)`, the per-item `.WithResolver(…)`, and the format builders the extensions added to the item anchor. Declare an item with `.Bind`:

```csharp
public IItem<IEnumerable<Company>> Companies =>
  Declare(Item.Of<IEnumerable<Company>>("Companies").Bind(b => b.Csv().OnLocal(LocalRoot.Data).At("raw/companies.csv")));
```

- A local file names its root (`.OnLocal(LocalRoot.Data).At(…)`), and `Flowthru:Catalog:<Label>:<Key>` configuration overrides any binding value (for example `Flowthru:Catalog:Companies:Path`). A catalog no longer takes a base path or a storage-medium resolver in its constructor: the host binds the roots (see "Local bindings name their root" below), and remote media are typed.
- Service-backed items name their service with `Using<TService>()`: `b.Using<SpaceflightsDbContext>().EFCoreTable(…)` (or `EFCoreQuery`, `EFCoreEntity`; `NpgsqlTable` for PostgreSQL) for EF Core, `b.Using<TClient>().Gql(…)` for GraphQL, `b.Using<ISheetsGateway>().GoogleSheets(…)` for Google Sheets.
- Options records bind with `b.FromConfiguration().AtSection("Flowthru:…")` instead of `CreateItem(() => … .FromConfiguration(_configuration) …)`. The catalog no longer takes `IConfiguration`; register it on the host with `UseConfiguration(…)`.
- The cache manifest is declared with `UseCacheStorage(b => b.Json().AtPath(…))`, or `UseCacheStorage(sp => …)` with a catalog item when its place differs per environment (see "State stores take a binding or a catalog item" below).
- A `DirectoryOf<T>` item binds with `.Bind(b => b.Directory(f => f.Json()).OnLocal(LocalRoot.Data).At("reports/"))` instead of `.Directory(f => f.Json())` on the anchor. `FilePattern` and the format's options are configurable under the item's label too.
- A catalog built outside DI binds with `catalog.WithBindingContext(…)`. There are no standalone items any more: see the next section.

### `ItemFactory` is retired: every item is declared in a catalog

An item is built one way: a catalog property that returns `Declare(Item.Of<T>("label")…Bind(…))`. The ways to build an item outside a catalog are removed:

- `ItemFactory`, with `ItemFactory.Enumerable`, `ItemFactory.Singleton`, `ItemFactory.Directory` and `ItemFactory.Bind(anchor, context)`.
- The constructors the extensions added to it: `CsvItemFactoryExtensions`, `ExcelItemFactoryExtensions`, `ParquetItemFactoryExtensions`, `XmlItemFactoryExtensions`, `EFCoreItemFactoryExtensions` and `GoogleSheetsItemFactoryExtensions`. The Sheets binding entry, `b.Using<ISheetsGateway>().GoogleSheets(…)`, moves to `GoogleSheetsExtensions`, so the call doesn't change.
- `new Item<T>(label, adapter, structuralChecks, bindingTraits)`. `Item<T>`'s constructors are internal.
- `item.WithChecks(c => …)`. Declare checks on the anchor instead.

| Was | Now |
|---|---|
| `ItemFactory.Enumerable.Csv<Row>("Rows", path)` | `Declare(Item.Of<IEnumerable<Row>>("Rows").Bind(b => b.Csv().OnLocal(root).At(path)))`, or `.AtPath(path)` when `path` is absolute |
| `ItemFactory.Enumerable.Json<Row>(…)`, `.Parquet<Row>(…, options)`, `.Excel<Row>(…, sheetName)` | `b.Json().OnLocal(root).At(…)`, `b.Parquet().WithOptions(options).OnLocal(root).At(…)`, `b.Excel().WithSheet(sheetName).OnLocal(root).At(…)` |
| `ItemFactory.Singleton.Json<T>(…)`, `ItemFactory.Singleton.Xml<T>(…)` | `Item.Of<T>(…).Bind(b => b.Json().OnLocal(root).At(…))`, `b.Xml().OnLocal(root).At(…)` |
| `ItemFactory.Directory.Csv<Row>("Reports", dir, "*.csv")` | `Item.Of<DirectoryOf<IEnumerable<Row>>>("Reports").Bind(b => b.Directory(f => f.Csv()).OnLocal(root).At(dir).WithFilePattern("*.csv"))` |
| `ItemFactory.Enumerable.Memory<Row>("Rows")`, `ItemFactory.Singleton.Memory<T>(…)` | `Declare(Item.Of<IEnumerable<Row>>("Rows"))`, since an item with no `.Bind` lives in memory, or `.Bind(b => b.Memory())` |
| `ItemFactory.Enumerable.EFCore<E, Db>("Rows", factory, allowEmptyData: true, queryCustomizer: q, saveFunc: s)` | `.Bind(b => b.Using<Db>().EFCoreTable().AllowEmpty().WithQuery(q).WithSave(s))`, with `IDbContextFactory<Db>` registered on the host (`AddDbContextFactory<Db>(…)`) |
| `ItemFactory.Enumerable.EFCoreQuery<E, Db>(…)`, `ItemFactory.Singleton.EFCore<E, Db>(…)` | `b.Using<Db>().EFCoreQuery()`, `b.Using<Db>().EFCoreEntity()` |
| `ItemFactory.Enumerable.GoogleSheets<Row>("Rows", id, table, gateway, saveFunc)` | `.Bind(b => b.Using<ISheetsGateway>().GoogleSheets(id, table).WithSave(saveFunc))`, with the gateway registered by `AddGoogleSheets(…)` |
| `ItemFactory.Bind(anchor, context)` | Declare the anchor in a catalog and give a hand-built catalog its context with `catalog.WithBindingContext(context)` |
| `ItemFactory.Enumerable.Csv<Row>(…).WithChecks(c => c.CheckExists())` | `Item.Of<IEnumerable<Row>>(…).CheckExists().Bind(…)` |
| `UseCacheStorage(_ => ItemFactory.Singleton.Json<CacheManifest>("flowthru.cache", path))` | `UseCacheStorage(b => b.Json().AtPath(path))`; `UseRecordedMetadataStorage(b => …)` likewise |

What changes when you move an item:

- **Relative paths sit under a root.** A factory item opened a relative path against the working directory; a declared item names a root, and its path resolves under the directory the host binds to that root, or the one `WithBindingContext` gives a hand-built catalog.
- **Live objects come from services.** The EF Core and Sheets constructors took a context factory or a gateway; a binding resolves its service from the host when the item binds, so register it there (or put it in the `BindingContext` of a hand-built catalog).
- **Views need their opt-in.** A factory item streamed or moved in place whenever its storage could, so `.AsStream()` and `.InPlace()` worked without asking. A declared item has only the capabilities its declaration opts into: declare `.Streamable()` before calling `.AsStream()`, and `.ByteAddressable()`, `.BulkExportable()` or `.BulkImportable()` before calling `.InPlace()`.
- **A custom adapter needs a binding.** An item over your own `IStorageAdapter<T>` is declared through a `StoreBinding<T, TSelf>` whose `CreateAdapter` returns it. An EF Core table fingerprinted with the adapter's `WithFingerprintColumn(…)` declares the column on its binding instead: `b.Using<Db>().EFCoreTable().WithFingerprintColumn(e => e.UpdatedAt)`.

There is no automatic fix. The deleted names no longer bind, so an analyzer can't see what a call meant; the replacement is a catalog member, not an expression, so the declaration's shape changes; and a mechanical rewrite would move relative paths from the working directory to a root without telling you.

### Remote files bind through a typed medium; format options come first

- `AtPath` takes a local path only. Bind a remote file through its medium's method, after `UseS3()` or `UseHttp()` on the host:

  ```csharp
  .Bind(b => b.Parquet().OnS3("lake").At("raw/orders.parquet"))      // was AtPath("s3://lake/raw/orders.parquet")
  .Bind(b => b.Csv().OnHttp("https://example.org/data/").At("rates.csv")) // was AtPath("https://example.org/data/rates.csv")
  ```

  Their configuration keys are `Bucket` and `Key` (S3) and `BaseUri` and `Path` (HTTP), under `Flowthru:Catalog:<Label>`. A remote path is never resolved against the data root.
- A format's options come before its location: `b.Excel().WithSheet("Sheet1").AtPath(…)`, `b.Parquet().WithOptions(…).AtPath(…)`, `b.Csv().WithNullValues(…).AtPath(…)`.
- The file formats are renamed `CsvFormat<TRow>`, `ParquetFormat<TRow>`, `ExcelFormat<TRow>` and `XmlFormat<T>`. A bound file is a `FileBinding<T, TFormat, TMedium>`. XML now works on any medium.
- The storage-medium resolver is removed: `IStorageMediumProvider`, `IStorageMediumResolver`, `StorageMediumResolver`, `FileStorageMediumProvider`, `S3StorageMediumProvider`, `HttpStorageMediumProvider`, `BindingContext.Resolver`, `CatalogAbstract.Resolver` and its resolver constructors, `AtUri` and `UriMedium`. A custom remote medium is a `Medium<TSelf>` record with an entry method on `FileFormat<T, TFormat>` and an `IStorageMediumFactory<TMedium>` registered on the host. To give HTTP your own `HttpClient`, register a `HttpMediumFactory`.
- The EF Core, GraphQL and Google Sheets bindings derive from `StoreBinding<T, TSelf>`, and their `WithValues` returns the binding's own type.

### Capabilities are opted into on the declaration

What an item can do beyond load and save is now asked for on its declaration, before `.Bind`, and the compiler checks that every environment's binding can do it. A view or an operation that needs a capability on an item that doesn't opt in is [FT1414](/docs/diagnostics/FT1414.md), a build error.

- **`.AsStream()` needs `.Streamable()`.** `Item.Of<IEnumerable<Order>>("Orders").Streamable().Bind(…)`. FT1414's code fix adds it.
- **DuckDB transforms take in-place views.** Pass `catalog.Orders.InPlace()` to `DuckDbInputRelation.From(…)` and as the `output:` of `AddDuckDbTransform`, and declare each of those items `.ByteAddressable()`. `DuckDbTransformStep<T>.Output` is the view.
- **`BulkTransferOptions` is removed.** `AddBulkTransfer(source, target, new BulkTransferOptions { RequireNative = true })` becomes `AddBulkTransfer(source.InPlace(), target.InPlace())`, with the source declared `.BulkExportable()` and the target `.BulkImportable()`: a transfer between in-place views runs natively or fails pre-flight. `AddBulkTransfer(source, target)` on the items still falls back to streaming. `BulkTransferNegotiation.Negotiate` and `FUnitContext.NegotiateTransfer` lose their `options` parameter.
- **The runtime capability flags are removed.** `ISupportsStreamingView<T>.SupportsStreaming` and `ISupportsByteLocation.IsAddressable` (with their implementations on `ComposedStorageAdapter`, `FileStorageMedium` and `S3StorageMedium`) are gone: implementing the interface is the claim. The item-level `LocateBytes()` and `ComposedStorageAdapter.LocateBytes()` are gone too; call `item.InPlace().LocateBytes()` on a `.ByteAddressable()` item.

### Capabilities come only from declarations

An item can do something beyond load and save only when its declaration opts in. Flowthru no longer reads a capability off an item's own type or its storage adapter's, and `IItem` isn't something to implement: a new data source is a binding (see [Adding a data source](https://github.com/chaoticgoodcomputing/flowthru/blob/main/src/extensions/CONTRIBUTING.md#adding-a-data-source)).

- **A bulk transfer's native rung needs `.BulkExportable()` on the source and `.BulkImportable()` on the target.** `AddBulkTransfer(source, target)` between two items whose stores could copy natively but that don't opt in now streams (or fails pre-flight, if they can't stream either). Pre-flight and `--dry-run` say which opt-in is missing.
- **A declared bulk import is withheld only by `.ReadOnly()`,** no longer by the adapter's own `Traits.CanWrite`.
- **The streaming rung reads only `.Streamable()` and `.StreamingSink()`.** An item class that implements `ISupportsStreamingView<T>` or `ISupportsStreamingSink<T>` itself is no longer a streaming source or sink.
- **The pre-flight sample tier streams only a `.Streamable()` item.** An item whose adapter could stream but that doesn't opt in is loaded whole for its sample checks.
- **`.InPlace()` works only on a catalog item** that opts into `.ByteAddressable()`, `.BulkExportable()` or `.BulkImportable()`. On any other `IItem` it throws.
- **Removed API:** `ItemExtensions.TryGetBulkExport` and `TryGetBulkImport`, `StorageFacets.BulkExport` and `StorageFacets.BulkImport`, `StreamingViews` and `IStreamsReads`. Read a capability through the declared item (`item.InPlace()`, `item.AsStream()`).
- **Tests:** a test double that implemented `IItem` plus a capability interface becomes a declared item. `TestItems.Capable(label, adapter, streaming:, sink:, bulkExport:, bulkImport:)` in `Flowthru.Tests.Kits` declares one that opts into exactly the capabilities it's given.

Publishing a staging item still picks its own rung: the native bulk copy between a staging item and its item reads the binding's medium half, with no opt-in.

### `.Transient()` is an opt-in that needs a store that deletes

`.Transient()` is now a capability opt-in, like `.Persistent()`:

- **It comes before `.Bind`.** After `.Bind` it fails the build with [FT1417](/docs/diagnostics/FT1417.md); `dotnet format analyzers --diagnostics FT1417` moves it.
- **Every environment's binding must delete.** Its medium half (or store) implements `IDeletableBinding`, whose `CreateDelete(context)` builds the delete Core runs; an arm that doesn't is a compile error on that arm. Local files and EF Core tables (including `NpgsqlTable()`) do.
- **An in-memory item can't be transient.** It needs no clearing: drop `.Transient()`.
- **A custom store** that supported `.Transient()` by implementing `ISupportsDelete` on its adapter implements `IDeletableBinding` on its binding as well, and passes `IDeletableBindingLaws<T>`.
- [FT3023](/docs/diagnostics/FT3023.md) now reports only a delete that declines in the selected environment.

### A step may write only a binding whose halves can be written

Whether a binding can be written is now in its types. A format half that writes implements `IWritableFormat`; a medium half that writes implements `IWritableMedium`; a store implements both. A step whose output's binding, in any environment, has a half that can only be read fails the build with [FT1425](/docs/diagnostics/FT1425.md), and hermetic pre-flight refuses what the build couldn't see with [FT3013](/docs/diagnostics/FT3013.md).

- **Excel, HTTP and GraphQL queries only read.** A flow that wrote one failed when the step saved; it now fails to build. Write the step's result to another item.
- **`GqlSingle(…).WithMutation(…)` returns `GqlWritableSingleBinding<TResult, T, TClient>`**, the only GraphQL binding a step may write. Code that named `GqlSingleBinding<…>` for a binding with a mutation names the new type. `GqlSingleBinding.Mutation` is gone; the writable binding's `Mutation` is never null.
- **A directory of a format that only reads** (`b.Directory(f => f.Excel())`) fails pre-flight when a step writes it.
- **A custom format, medium or store that writes** implements `IWritableFormat` (format half) or `IWritableMedium` (medium half), or both (a store); otherwise steps can't write its items. A format that implements `IStagedWriteBinding<T>` or `IStreamingSinkBinding<TRow>` is already an `IWritableFormat`, and a medium that is an `IStagingMedium` is already an `IWritableMedium`. Neither marker has members, so there is no laws kit to run.
- **`DeclaredCapabilitiesAttribute`** gains `Unwritable`, which the source generator fills in.

### `StorageTraits` says only `CanRead` and `CanWrite`

`StorageTraits.IsPersistent`, `CanStream`, `CanAppend` and `IsTransactional` are removed. Nothing read them: persistence is `IPersistentMedium`, streaming is `IStreamableBinding<TRow>` (and a format's `IFormatStreamReader<TRow>`), the write mode is `BindingTraits.WriteMode`, and an all-or-nothing write is staging. An adapter, medium or format that set one is [FT1418](/docs/diagnostics/FT1418.md); `dotnet format analyzers --diagnostics FT1418` deletes the assignments.

- [FT1201](/docs/diagnostics/FT1201.md) now reports a format that implements `IFormatStreamReader<TRow>` and materialises its input, with no flag to compare.
- `IFormatSerializerLaws` and `IFormatRowReaderLaws` lose `TraitsAgreeWithMarkerInterfacesLaw`.

### State stores take a binding or a catalog item

`UseCacheStorage` and `UseRecordedMetadataStorage` each take a binding (`b => b.Json().AtPath(…)`, the same place in every environment) or a catalog item (`sp => sp.GetRequiredService<StateCatalog>().Cache`, a place that differs per environment, declared with `.Bind((env, b) => env switch { … })`). Both are extension methods now: `IFlowthruBuilder.UseCacheStorage(Func<IServiceProvider, IItem<CacheManifest>>)` is removed from the interface, so a custom `IFlowthruBuilder` drops it; call sites are unchanged.

### Recorded metadata never lives in memory

Recorded metadata holds what no run can regenerate, so it is only ever bound to a store that keeps its data past the run. Memory is refused at every phase it can be:

- **`UseRecordedMetadataStorage(m => m.Memory())` doesn't compile.** The binding overload takes `IBinding<RecordedMetadata, object, IPersistentMedium>`: a local file (`m.Json().AtPath(…)`), an S3 object (`m.Json().OnS3(bucket).At(key)`) or an EF Core document (`m.Json().Using<MyDb>().EFCoreDocument("metadata")`). Bind one of those.
- **`CatalogAbstract.BindRecordedMetadata` returns `IBinding<RecordedMetadata, object, IPersistentMedium>?`.** An override with the old `IBinding<RecordedMetadata>?` return type is a compile error; [FT1420](/docs/diagnostics/FT1420.md)'s fix rewrites it. If the body binds memory, it then doesn't compile either.
- **An item handed to `UseRecordedMetadataStorage(sp => …)` must be declared `.Persistent()`.** [FT1419](/docs/diagnostics/FT1419.md) reports it at build time, and its fix adds the opt-in; where the analyzer can't read the declaration, pre-flight refuses with [FT3033](/docs/diagnostics/FT3033.md), a dry run included.
- **The in-memory store no longer holds a state lock.** `MemoryStorageAdapter<T>` doesn't implement `ISupportsStateLock`, so recorded metadata in memory is refused (FT3033, or FT3031 for a store that persists but can't lock).
- **The cache manifest is exempt:** it can be rebuilt by running again, so `UseCacheStorage(c => c.Memory())` still works.
- **`PreFlightError` has two new cases,** `RecordedMetadataNotPersistent` (FT3033) and `StateStoreUnusable` (FT3034), so an exhaustive `switch` over it gains two arms ([FT0001](/docs/diagnostics/FT0001.md) reports the missing ones).

Migrate a solution with:

```bash
dotnet format analyzers --diagnostics FT1419 FT1420 --severity error
```

Tests that kept recorded metadata in memory move it to a temporary file, or, in this repository's own tests, to the test-only `PersistentMemoryMedium` in `Flowthru.Tests.Kits` (`m.Json().InPersistentMemory()`), which nothing ships.

A store can now refuse to keep Flowthru's state in a host before anything connects, by implementing `ISupportsStateStoreCheck` ([FT3034](/docs/diagnostics/FT3034.md)); its laws kit is `ISupportsStateStoreCheckLaws`. A store that provisions (`ISupportsProvisioning`) is provisioned before the first lock write of an operation that takes the state lock, and a namespace it creates is recorded in its document, so `flowthru clean --apply` drops it, after the namespaces whose records it holds.

### `[JsonItem]` paths are on `LocalRoot.Data`

A `[JsonItem]` property now generates `Declare(Item.Of<T>("Name").Bind(b => b.Json().OnLocal(LocalRoot.Data).At("path")))` for a relative path (an absolute one keeps `.AtPath("path")`). Its path resolves under the directory the host binds to `LocalRoot.Data` (not a catalog base path), and `Flowthru:Catalog:<Name>:Path` overrides it.

### Local bindings name their root; `UseDataRoot` is removed

A local file names the root it is under, the way an S3 object names its bucket, and the host binds each root to a directory. `UseDataRoot(…)` and the single data root it set are gone:

```csharp
// Before
.Bind(b => b.Csv().AtPath("_01_Raw/companies.csv"))
flowthru.UseDataRoot(Path.Combine(basePath, "Data"));

// After
.Bind(b => b.Csv().OnLocal(LocalRoot.Data).At("_01_Raw/companies.csv"))
flowthru.BindRoot(LocalRoot.Data, Path.Combine(basePath, "Data"));
```

`LocalRoot.Data` is the migration target; declare others with `LocalRoot.Named("Raw")` (a static class of roots, like `Roots.Raw`, reads best). Two code fixes do the migration:

```sh
dotnet format analyzers --diagnostics FT1421 FT1422 --severity error
```

[FT1421](/docs/diagnostics/FT1421.md) moves a relative `.AtPath(…)` literal onto `LocalRoot.Data`; [FT1422](/docs/diagnostics/FT1422.md) rewrites `UseDataRoot(x)` to `BindRoot(LocalRoot.Data, x)` and `new BindingContext(dataRoot: x)` to `new BindingContext().WithRoot(LocalRoot.Data, x)`. A project without Flowthru's analyzers (a host that only references other projects) needs those edits by hand.

What else changes:

- **`.AtPath(…)` takes only an absolute path.** A relative path the compiler can't read (built at run time) fails when its item binds (FT3011). So does an absolute path under a root, or a relative `Flowthru:Catalog:<Label>:Path` on an `.AtPath(…)` item.
- **A root no host binds fails pre-flight** ([FT3019](/docs/diagnostics/FT3019.md)), naming the root and its items. Before, a missing `UseDataRoot` left relative paths resolving against the working directory.
- **A `Flowthru:Roots:<Name>` that names no root in use fails pre-flight** ([FT3018](/docs/diagnostics/FT3018.md)), suggesting the closest root. A root is in use when the host binds it, an item of a registered catalog is on it, or Flowthru's state is.
- **A root's directory is absolute.** `BindRoot` throws on a relative directory, and so does a relative `Flowthru:Roots:<Name>` when an item binds.
- **Binding a root twice to different directories throws**; binding it twice to the same directory is allowed. Move a root per environment with `Flowthru:Roots:<Name>`, which wins over `BindRoot`.
- **Item overrides:** `Flowthru:Catalog:<Label>:Path` stays relative to the item's root, and `Flowthru:Catalog:<Label>:Root` moves the item to another root.
- **`BindingContext`:** the `dataRoot:` constructor parameter, `DataRoot` and `ResolvePath(string)` are removed. Use `WithRoot(root, directory)`, `DirectoryOf(root)` and `ResolvePath(root, path)`.
- **`LocalMedium`'s values** include `Root` for an item on a root, so `catalog list` and `BindingListing.Values` show it; `BindingListing.Root` gives the root's name, its directory and the configuration key that set it.
- **`IMediumPart` is removed.** A medium that used it to opt out of data-root resolution has nothing to replace: no path is resolved against a root unless its binding names one.
- **State store bindings resolve against the host's roots.** `UseCacheStorage(b => b.Json().OnLocal(root).At(…))` resolves under the root the host binds. The defaults stay in the working directory's `.flowthru/`.

### Environments are a closed type, not catalog subclasses

A catalog that varies by environment derives from `CatalogAbstract<TEnv>`, where `TEnv` is a closed environment type (an abstract record with a private constructor and nested case records). Items that differ bind per case with `.Bind((env, b) => env switch { … })`. Select the environment with `RegisterCatalog<T>().SelectEnvironment(name)`. The CLI owns `--env`: `RunStandaloneAsync(args, (services, environment) => …)` hands the host the resolved name, so hosts no longer call `FlowthruEnvironment.Resolve(args)`. A name that matches no case fails hermetic pre-flight with [FT3012](/docs/diagnostics/FT3012.md) instead of throwing when the catalog is resolved.

### `.Constrain` is replaced by constraints and opt-ins

`IItem<T>.Constrain(…)`, the `ConstrainedStorageAdapter` behind it, and the anchor's `.Constrain(Func<StorageTraits, StorageTraits>)` are removed. An item's constraints are declared values now, judged from the declaration rather than from the adapter the selected environment builds:

| Was | Now |
|---|---|
| `.Constrain(t => t with { CanWrite = false })` | `.ReadOnly()` |
| `.Constrain(t => t with { CanRead = false })` | `.WriteOnly()` |
| `.Constrain(t => t with { WriteCapacity = n })` | `.MaxWriters(n)` |
| `.Constrain(t => t with { ReadCapacity = n })` | `.MaxReaders(n)` |
| `.Constrain(t => t with { IsPersistent = true })` | `.Persistent()`, before `.Bind` |
| `.Constrain(t => t with { CanStream = true })` | `.Streamable()`, before `.Bind` |
| `CanAppend = true`, `IsTransactional = true` | No replacement: the binding decides how it writes, and `.Staged()` keeps a write out of sight until its checks pass |

[FT1416](/docs/diagnostics/FT1416.md) reports each leftover call, and its code fix rewrites the mechanical ones across a solution: `dotnet format analyzers --diagnostics FT1416 --severity error`.

- **Constraints are checked earlier.** A step that writes a `.ReadOnly()` item, or reads a `.WriteOnly()` one, is a build error ([FT1102](/docs/diagnostics/FT1102.md), [FT1415](/docs/diagnostics/FT1415.md)). Hermetic pre-flight ([FT3010](/docs/diagnostics/FT3010.md)) reports only what the analyzers can't see, and no longer reads the adapter's traits.
- **Requirements on the storage are typed.** `.Persistent()` is an opt-in: every `Bind` arm's binding must implement `IPersistentMedium` on its medium half, or the arm doesn't compile. Files, directories, S3, HTTP, EF Core and Google Sheets do; memory and configuration don't. Pre-flight no longer fails a "raised" trait, and a ceiling above the store's capacity is simply no ceiling.
- **Declaring both `.ReadOnly()` and `.WriteOnly()` throws** when the item is declared, as does a ceiling below 1.
- **API.** `ItemConstraints` is a record of `ReadOnly`, `WriteOnly`, `MaxWriters` and `MaxReaders`; `Apply`, `Unsatisfied` and `Then` are removed. `IConstrainedItem.AdapterTraits` is removed. `PreFlightError.ConstraintUnsatisfied.Trait` and `RuntimeError.ConstraintViolated.TraitName` are renamed `Constraint`, and hold the constraint's name (`"ReadOnly"`, `"WriteOnly"`). `StorageTraits.WriteCapacity` and `ReadCapacity` are removed: a store's capacity is its service dependency's, and an item's ceiling is `.MaxWriters`/`.MaxReaders`.

### `Inspect*` is replaced by opt-in built-in checks

- `IItem.InspectShallow`, `InspectDeep` and `InspectTarget` are removed. Adapter probes are renamed `ProbeSample`, `ProbeAllRows` and `ProbeWriteTarget`.
- "Should exist" is **on by default** (see [Every item checks that it exists](#every-item-checks-that-it-exists)). The other built-ins are **opt-in**: declare the ones an item needs on its anchor, `.CheckConformsToSchema()`, `.CheckEveryRowDeserializes()` and `.CheckWriteTarget()`, each with an optional `at:`. `--validation-depth` selects which tiers run.
- `IItem<T>.WithMaxInspectionLevel`, `IItem.MaxInspectionLevel`, `InspectionCappedItem` and `InspectionLevel.Target` are removed. Declare only the built-ins an item should run instead of capping it. `IHasBuiltinChecks.RunBuiltinChecks` takes a `BuiltinProbe`.

### Every item checks that it exists

Every catalog item now runs the built-in "should exist" check without declaring it. An item a run reads but doesn't write (a source file, a table another system fills, a configuration section, an output an earlier run left) fails pre-flight with FT3003 when it isn't there, instead of failing the step that reads it. An item the run writes derives no timing for it, and an item with no `.Bind` (memory for the run) doesn't run it.

- **Remove `.CheckExists()`.** Without `at:` (or with `at: CheckAt.Auto`) it restates the default, and [FT1427](/docs/diagnostics/FT1427.md) warns. Its code fix removes the call and keeps any comment above it: `dotnet format analyzers --diagnostics FT1427`. `.CheckExists(at: …)` with other timings still replaces the default's.
- **Opt out with `.WithoutCheckExists()`** for an input that is legitimately absent at pre-flight (another system writes it after the run starts) or whose probe shouldn't run before every run. Declaring both throws when the item is declared.
- **`BuiltinCheckSet`.** An anchor's `Builtins` holds the default, marked `BuiltinCheck.IsDefault`, until the item declares or opts out of it; `BuiltinCheckSet.Defaults` is the starting set and `OptedOut` lists what an item opted out of. `catalog list` shows a default row only where it runs.
- **FUnit item tests run it too**, like every check the item runs. A missing fixture now fails "should exist" before the load: a test that expected it with `[FailsToLoad]` declares `[Fails(label: BuiltinChecks.ShouldExist)]` instead, as the test failure says.
- "Should conform to the schema" stays opt-in.

### A missing configuration section fails

A configuration item whose section isn't in the bound `IConfiguration` fails pre-flight ("should exist", from `--validation-depth hermetic` up, since the values are already in the process). Loading it at run time fails too. It used to bind a default instance (`new T()`) silently. Add the section, or give its values defaults in `appsettings.json`.

### Duplicate item labels fail pre-flight

Two catalog items that share a label, in one catalog or across the registered ones, fail pre-flight with [FT3007](/docs/diagnostics/FT3007.md), which names every `Catalog.Property` that declares it. Labels key the dependency graph, configuration overrides and recorded state, so the two used to merge into one node that only one of them described. Every item property of a registered catalog counts, used by a flow or not; an environment catalog counts its selected environment's declarations. Two properties that return the same item are one declaration. `PreFlightError.DuplicateLabel` has the scope `"item"` and a `Declarations` list.

### A configuration override that reaches nothing fails pre-flight

A `Flowthru:Catalog:<Label>` section whose label names no item, or a `Flowthru:Catalog:<Label>:<Key>` whose key the item's binding doesn't read, fails pre-flight with [FT3017](/docs/diagnostics/FT3017.md), naming the key, the keys the binding reads, and the closest label or key when one is close. Both used to be ignored, so the item stayed where the code put it. A host whose `appsettings.json`, environment variables (`Flowthru__Catalog__…`) or command line carry such a key now fails every run, `--dry-run` included:

- **A typo** in a label or key (`Flowthru:Catalog:Ordres:Path`, `Flowthru:Catalog:Orders:Pth`).
- **A key of another medium.** An item on S3 reads `Bucket` and `Key`, not `Path`; an item on HTTP reads `BaseUri` and `Path`; a store reads its own keys (`AllowEmpty`, `StagingSchema`, …).
- **A key only another environment's binding reads.** Only the selected environment's binding counts: a `Path` for an item that is a file in Development but an EF Core table in Production fails a Production run. Move it to that environment's configuration (`appsettings.Development.json`).
- **A key a binding reports but never reads.** EF Core's `FingerprintColumn` and `Staging` appear in `catalog list` but were always ignored; configuring them now fails.
- **A label of an item no catalog registers**, or of a catalog's own recorded metadata (`flowthru.metadata.<Catalog>`) when the catalog doesn't bind one.

Labels and keys compare ignoring case. Every item of a registered catalog counts, used by a flow or not, with its staging item and Flowthru's state items (`flowthru.cache`, `flowthru.metadata`). `flowthru catalog list` marks each such key and label with `⚠`, and its `⚠` line now reads `… reaches nothing: the binding reads …`. `BindingListing` gains `AcceptedKeys` before `IgnoredConfigurationKeys`, which now lists the configured keys the binding doesn't read (it used to list those matching none of its values). `CatalogInspector.UnknownLabels()` gives the sections that name no item.

### Bindings declare the configuration keys they read

`IBinding<T>` has a new member, `IReadOnlyList<string> AcceptedKeys`: every key `WithValues` reads, set or not, a list option once by its bare key. It's abstract on `Medium<TSelf>` and `FileFormat<T, TSelf>` (a format's option keys) and on `StoreBinding<T, TSelf>`, so a custom binding doesn't compile until it declares them; a `FileBinding` accepts its medium's keys and its format's. Write `[]` for one with nothing to configure. A derived EF Core or GraphQL binding that reads its own options in `WithOptionValues` overrides `OptionKeys()` too. `IBindingLaws<T>` checks that every key `WithValues` looks up is accepted, as is every key of `ChangedValues()`, and that each accepted key is named once with no `:`. The stock keys:

| Binding | Accepted keys |
|---|---|
| local file (`OnLocal(…).At(…)`, `AtPath`) | `Root`, `Path`, plus the format's |
| S3 (`OnS3(…).At(…)`) | `Bucket`, `Key`, plus the format's |
| HTTP (`OnHttp(…).At(…)`) | `BaseUri`, `Path`, plus the format's |
| EF Core document (`EFCoreDocument(…)`) | `Key`, plus the format's |
| CSV | `NullValues` |
| Excel | `Sheet`, `NullValues` |
| Parquet | `RowGroupSize`, `CompressionMethod`, `CompressionLevel`, `UseDictionaryEncoding`, `DictionaryEncodingThreshold`, `UseDeltaBinaryPackedEncoding`, `UseDateOnlyForDates`, `UseTimeOnlyForTimeMillis`, `UseTimeOnlyForTimeMicros`, `UseBigDecimal`, `MaximumSmallPoolFreeBytes`, `MaximumLargePoolFreeBytes` |
| JSON, text, binary, XML | none |
| directory (`Directory(…)`) | `Root`, `Path`, `FilePattern`, plus the file format's |
| configuration (`FromConfiguration()`) | `Section` |
| EF Core table, query, entity | `AllowEmpty`, `StagingSchema` |
| Npgsql table | `AllowEmpty`, `StagingSchema`, `ImportMode`, `StreamingBatchSize` |
| GraphQL single, deferred | `AllowEmpty`, `Endpoint`, `MaxConcurrency` |
| GraphQL collection (paged) | `AllowEmpty`, `Endpoint`, `MaxConcurrency`, `PageSize` |
| Google Sheets | `SpreadsheetId`, `TableName` |
| memory | none |

### `CheckAt.Auto` is a flag that combines with others

`CheckAt.Auto` was `0`, so `CheckAt.Auto | CheckAt.OnDemand` meant only `OnDemand`. It's now a flag of its own (`1 << 6`), and it means the same everywhere: the timings the engine derives from the item's role and binding, never `OnDemand`. Combining it adds timings: `at: CheckAt.Auto | CheckAt.OnDemand` runs at the derived timings and in `flowthru check`.

- **Observations no longer run on demand by default.** An observation without `at:` used to report in `flowthru check`; give it `at: CheckAt.Auto | CheckAt.OnDemand` to keep that.
- **Built-in checks on an item the run writes** derive no timing. `.CheckConformsToSchema()` or `.CheckEveryRowDeserializes()` without `at:` on an output used to run on demand; give it `at: CheckAt.Auto | CheckAt.OnDemand` to keep that. The write target still derives the pre-flight sample.
- **A set without `Auto` is exactly what it names**, and `0` is no timing at all. Code that wrote `CheckAt.Auto` to mean "no flags" (comparing `ResolvedTimings.Unhonored` against it, say) compares against `CheckTimings.None`. `CheckTimings.Derives` and `CheckTimings.Explicit` split a set into its two halves.
- **Groups.** A check in a `CheckGroup` runs at what its own `at:` and the group's share. When only one of them holds `Auto` and the other names a timing outside it, which timings they share depends on the item's role, so declaring it throws; [FT1409](/docs/diagnostics/FT1409.md) reports it at build time.
- **A hand-written copy of the derived set** (`at: CheckAt.PreFlightFull | CheckAt.BeforeRead | CheckAt.OnDemand` on a dataset check of a `.ReadOnly()` item) gets the suggestion [FT1428](/docs/diagnostics/FT1428.md), whose fix writes `CheckAt.Auto | CheckAt.OnDemand`: `dotnet format analyzers --diagnostics FT1428 --severity info`.

### Extension interfaces have no default members

Flowthru's public interfaces now carry obligations only, so nothing answers silently for an implementer that forgot a member. If you implement one, write every member; the compiler lists what's missing. Conveniences moved to extension methods, so a few call sites gain parentheses.

- **Calls that became extension methods.** Add `using Flowthru.Data.Catalog;` where needed.
  - `item.Metadata` becomes `item.Metadata()`, `item.StorageKind` becomes `item.StorageKind()`, and `item.HasEfficientCount` becomes `item.HasEfficientCount()`.
  - `item.GetCountAsync()` and `item.TryGetFingerprint()` and `TryGetStagedLeftoverCleanup()` keep their spelling but are extension methods on `IItem` (`ItemExtensions`). `GetCountAsync()` fails on an item with no efficient count. `TryGetBulkExport()` and `TryGetBulkImport()` are removed (see "Capabilities come only from declarations" below).
- **`IItem`.** An item implements `DataType`, `Exists()`, `Checking`, `ServiceDependencies` and `StorageFacets`, and `IItem<T>` adds only `Load()` and `Save(…)`.
  - `StorageFacets` replaces the six `TryGet*`/`StorageKind`/`HasEfficientCount` members. Return `StorageFacets.Of(adapter)` for an item over a storage adapter, your origin's `StorageFacets` for a view, or `StorageFacets.None`. It has no `BulkExport` or `BulkImport`.
  - `LoadUntyped()` and `SaveUntyped(…)` are removed.
- **`Item<T>`.** Its constructors are internal: a catalog builds the item for each declaration. Its public `HasEfficientCount`, `GetCountAsync`, `TryGet*`, `StorageKind` and `RunChecksAt` members are gone; call the extension methods.
- **`IFlowSink<T>`.** `OpenAsync`, `WriteBatchAsync` and `CompleteAsync` become `Open()`, `WriteBatch(batch)` and `Complete()`, each returning `FlowIO<FlowUnit>`. Wrap an async body in `FlowIO.LiftAsync(async ct => { …; return FlowUnit.Default; })`, and return `FlowIO.Fail<FlowUnit>(error)` to refuse. `FlowSource.Into` stops at the first failed call and returns its error unchanged.
- **Members that are now abstract.** Write the old default where it was right:

  | Interface | Member | Old default |
  |---|---|---|
  | `INode` | `ServiceDependencies` | `[]` |
  | `IBinding<T>` | `ServiceDependencies`, `ResourceChecks`, `StructuralChecks`, `Traits` | `[]`, `[]`, `StructuralChecks<T>.Standard`, `BindingTraits.Default` |
  | `IStorageMedium` | `ServiceDependencies`, `ProbeWriteTarget()` | `[]`, success |
  | `ISupportsBulkExport` | `SupportsBulkExport` | new: `true`, or `false` when the exporter declines (a filtered read) |
  | `IStepNode` | `FlowLabel`, `OnAddedToFlow(…)`, `CodeVersion`, `DeclaredUncacheableReason`, `DeclaredCacheIdentity`, `SourceLanguage` | `null`, no-op, `null`, `null`, `null`, `null` |
  | `IFlowValidationHook`, `IRegistrationValidationHook` | `MinimumDepth` | `ValidationDepth.Shallow` |
  | `IFlowthruService` | `ResolveCheckTimings()`, `CheckAsync(…)` | `[]`, an empty report |
  | `IPythonExecutor` | `GetInterpreterVersion()`, `MaxConcurrency` | `null`, `1` |
  | `IPythonLauncher` | `Identity`, `Probe(…)`, `Requirements` | the type's full name, success, `[]` |

### Interfaces only Flowthru implements are internal

Every public interface is now something you can implement, and each has a laws kit you run against your implementation (see the extension guide). Interfaces only Flowthru's own items implement are internal:

- `ICheckedItem`, `IHasResourceChecks` and `IHasBindingTraits`. `CheckedItemExtensions` and `IInvalidItemRecorder` are removed: a run records its invalid marks in recorded metadata, so read them there. To read an item's binding traits, resource checks or declared checks in a test, cast to `Item<T>`, whose `BindingTraits`, `ResourceChecks`, `BindingDependencies` and `RunChecks()` stay public.
- `ItemChecking` keeps `Path` and `None`, but its constructor and `Declared` are internal. A view returns its origin's `Checking`, or `origin.Checking with { Path = new AccessPath.Streamed() }` to change the access path.
- `CheckRunScope` is removed: see "A run's state is passed explicitly" below.
- In the Python extension, `IInstalledPackageProbe`, `IPythonConfigurationFlattener`, `SubprocessPythonExecutor` and `PythonRequirementsValidationHook` are internal. Register Python with `UsePython(…)` and resolve `IPythonExecutor`.
- In `Flowthru.Misc.DataFrames`, the unused `IFrameMemberTranslator` and `IFrameMethodTranslator` are removed.

### Laws kits check the implementation they run against

These change the kits in `Flowthru.Tests.Kits`, so they affect your extension's tests, not your flows:

- **Mark every laws subclass with `[LawsSubject(typeof(TheImplementation))]`.** The architecture tests fail an implementation of a kit's interface that no subclass in its mirror test project names, so a custom implementation in this repository needs the attribute on each of its laws subclasses. Outside this repository nothing checks it, but the attribute documents what a subclass covers.
- **`IBindingLaws<T>` builds the adapter.** It checks that the binding's writability markers agree with the adapter's `StorageTraits.CanWrite`, and saves and loads a writable binding's values. A writable binding's subclass overrides `SampleValues()` (the law fails on an empty list) and, when the values don't compare with `Equals`, `AssertSameValue`. A binding whose adapter resolves services overrides `Context`; one whose round trip needs a live store overrides `RoundTripContextAsync()`.
- **`IStorageMediumLaws` has five more laws:** an overwrite with a shorter payload truncates, an empty payload round-trips, a write accepts a stream that can't seek, a read of a missing place fails as a value rather than a throw, and binary bytes (every byte value, NUL included) either read back exactly or are refused as a failed write that leaves what the medium held. Every writable medium must keep NUL-free UTF-8 text; a medium that can't keep other bytes refuses them rather than storing something else.

### Other removed or renamed API

- `ServiceDependency.ObservationOnly` is now `ServiceDependency.CacheNeutral` (same behaviour), and `ServiceUsage.IsObservationOnly` is `ServiceUsage.IsCacheNeutral`.
- `CacheManifestStore.LoadAsync` returns a `CacheManifestLoad` (`Missing`, `Current`, `Older`, `HoldsInvalidMarks`, `Newer` or `Unreadable`) instead of a manifest that was empty whenever it was missing, older or unreadable. `CacheManifest` gains a `Resources` map for resource-check results.
- `CatalogAbstract.Resource` is removed: a catalog holds no connections. Flow resources come from `IFlowResourceProvider` services.
- `IItem<T>.WithGqlConcurrency` and the GQL `ItemFactory` constructors are removed. Use the binding's `WithConcurrency`.
- `Flowthru.Data.Catalog.Configuration.ConfigurationItem<T>` is internal. Bind configuration with `b.FromConfiguration().AtSection(…)`.
- `IPythonLauncher.Probe()` is `Probe(string pyExe)`: it receives the interpreter `Build` receives, so a launcher checks the binary it would start (the venv's `torchrun` or `accelerate`, not whichever one is on `PATH`).
- `CacheManifestStore.UpsertEntriesAsync` and `CheckCache.SaveAsync` return `Task<RuntimeError?>`: the failure to save, or `null`. They used to swallow it.
- `AtomicFileWrite` is public, for an extension that writes a file through a hidden staging name and swaps it in.
- `S3ReadDependency` takes a `WriteCapacity` too, and `ClampTo` lowers both capacities.
- `VerifyEFCoreConnection` is obsolete: every EF Core binding contributes a "database should be reachable" resource check. `VerifyEFCoreConfiguration` stays.

### Bulk saves carry their write mode

`BulkSave.Insert`, `TruncateAndInsert`, `InsertOrUpdate` and `InsertOrUpdateOrDelete` return an `EFCoreSave<TContext, IEnumerable<T>>` instead of a bare `Func<TContext, IEnumerable<T>, CancellationToken, Task>`. It carries the save's write mode, and `.WithSave(save)` reports it, so `.WithSave(BulkSave.Insert<…>())` now reports `WriteMode.Append` and `InsertOrUpdate` reports `WriteMode.Merge`, where both used to report `WriteMode.Overwrite` unless a mode was passed. `Auto` checks on such an item now also run after the write.

- **A mode passed beside a bulk save** (`.WithSave(BulkSave.Insert<…>(), WriteMode.Append)`) no longer compiles (CS1503): delete the second argument. There is no code fix: the old call doesn't bind, and a fix would have to live in Core's analyzers and name an EF Core type.
- **A bulk save kept in a `Func<…>` field or variable** becomes an `EFCoreSave<TContext, IEnumerable<T>>`, and a direct call `save(db, rows, ct)` becomes `save.Write(db, rows, ct)`.
- A hand-written save keeps `.WithSave(func, writeMode)`; to carry its mode with it, wrap it: `new EFCoreSave<TContext, T>(func, WriteMode.Merge)`.

The CS1503 is a deliberate break while Flowthru is in alpha (0.x), with no code fix: the bulk save now knows its own mode, so a second argument could only repeat it or contradict it. Rewrite each call by deleting the mode:

```csharp
// Before
.Bind(b => b.Using<ShopDbContext>().EFCoreTable()
  .WithSave(BulkSave.InsertOrUpdate<Order, ShopDbContext>(), WriteMode.Merge))

// After
.Bind(b => b.Using<ShopDbContext>().EFCoreTable()
  .WithSave(BulkSave.InsertOrUpdate<Order, ShopDbContext>()))
```

If the mode you passed disagreed with the save (`BulkSave.Insert` with `WriteMode.Overwrite`, say), the item now reports the save's own mode, `Append`, and its `Auto` checks also run after the write.

### Every EF Core item can be fingerprinted

`.WithFingerprintColumn(…)` moved from `EFCoreTableBinding` to the base `EFCoreBinding`, so `EFCoreQuery()`, `EFCoreEntity()` and `NpgsqlTable()` have it too (calls on `EFCoreTable()` are unchanged). The fingerprint query is public as `EFCoreFingerprint.ComputeAsync` (and the selector check as `EFCoreFingerprint.ColumnOf`). `EFCoreFingerprintingStorageAdapter<T>.Inner` is now an `IStorageAdapter<IEnumerable<T>>`, since it wraps a query adapter as well as a table adapter.

### A staging derivation returns any binding

For Extension Developers whose binding derives a staging item for `.Staged()`. `IStageableBinding<TSelf>`, whose `DeriveStaging()` returned the same medium type elsewhere, is replaced by the non-generic `IStageableBinding`:

```csharp
public IBinding<T> DeriveStaging<T>(StagingRequest<T> item) where T : notnull;
```

It returns the staging item's whole binding, which may be another medium, format or store. To keep the item's format on a staging medium, return `item.OnMedium(stagingMedium)`; a store returns `(item.Binding as TSelf)! with { … }`. Core no longer chooses where staging goes, and refuses a derivation that lands at the item's own place. `LocalMedium.DeriveStaging()` is now `LocalMedium.StagingMedium()`.

A store that can copy a staging store's data itself implements `INativePublishBinding` on its binding, which builds an `ISupportsNativePublish`. Pre-flight picks it as the native publish rung when both stores pair, ahead of a bulk export into a bulk import.

### A failure stops only the steps that depend on it

When a step fails, every step that depends on it, directly or through other steps, now **fails** without running, with [FT4008](/docs/diagnostics/FT4008.md) (`RuntimeError.UpstreamFailed`) naming the failed steps. It used to be reported Skipped. Every other step runs to completion, so one run shows every independent failure.

- `ExecutionOptions.StopOnFirstError` keeps its meaning (start no step after the first failure) but now defaults to `false`. Set it to `true` for the old fail-fast run. Under it, a failure's dependents still fail with FT4008, and the other steps that didn't start are Skipped ("The run stopped after step 'X' failed").
- The CLI's `--continue-on-error` is removed: it is the default. Pass `--stop-on-first-error` to stop at the first failure. `--continue-on-error` now fails argument parsing with a message naming the new flag.
- `FlowResult.FirstFailure` is still the first step that failed on its own; the steps after it that failed through it follow it in `StepResults`.
- JSON run metadata reports such a step as `"status": "failed"` with `failedUpstream` naming the failed steps, no `durationSeconds`, and `cache.ran: false`. Mermaid labels it `(failed upstream)` and fills it with the skipped-step colour. The run summary counts it as failed.
- `RuntimeError` gains the `UpstreamFailed` case, so an exhaustive `switch` over `RuntimeError` needs a new arm (FT0001 reports where).

### A step can't mix staged and direct writes on one SQLite database

A staged write into SQLite holds the database's only write lock until it is published. A step that stages some of its writes into one SQLite file (items with `AfterWrite` checks) and writes others to it directly (items without, or through a context that can't stage) now fails hermetic pre-flight with [FT3025](/docs/diagnostics/FT3025.md). It used to hold the direct write back until the staged transaction ended, which let it land after its own checks read the store, and commit or fail apart from the staged write. Give every item the step writes into that file an `AfterWrite` check or none, write them from separate steps, or use separate files. PostgreSQL, SQL Server and writes to different databases are unaffected.

- Run without pre-flight (`BuiltFlow.RunAsync`, `--validation-depth none`), the mix fails the step at once, naming FT3025, instead of waiting out SQLite's busy timeout.
- A store says it admits one writer at a time through the new `IHasSingleWriterStore` (`string? SingleWriterStore`), which has a laws kit, `IHasSingleWriterStoreLaws<T>`. The EF Core table, query and entity adapters implement it.
- `PreFlightError` gains the `StagedWriteMix` case, so an exhaustive `switch` over `PreFlightError` needs a new arm.
- Writes through a view count too. An engine writing an item in place (`catalog.Orders.InPlace()`) or a bulk transfer into an item writes that item's database, so a step that does so beside a staged write into the same SQLite file also fails FT3025. Such a write stages only when the item's binding can stage it and a check judges it at write; a streamed transfer writes directly.

### Check parameters: `at:` comes before `severity:`

`Check`, `CheckEach` and the dataset checks take `(condition, label, at, severity, id, ttl)`. Code written against an earlier prerelease or an ADR draft that passed `severity` before `at` positionally must swap them (or name both).

### The JSON run metadata format changed

- `services[].observation` is now `services[].cacheNeutral`.
- The run file carries `observations`, the pre-flight check reports and resource checks, and item descriptions, custom properties and field definitions.
- A publish step's entry in `steps` carries `publishes`: one `{ staging, item, rung, reason }` per staging item it publishes, where `rung` is `inPlace`, `native` or `copy`. Other steps omit it.

### The cache manifest is schema v4, and invalid marks are recorded metadata

Check outcomes are cached in each item's manifest entry. The manifest is pure cache: a v1 or v2 manifest loads as empty **once**, so the first run after upgrading re-runs every step.

Invalid-item marks are different: no run can regenerate them. They live in each catalog's **recorded metadata**, `.flowthru/metadata.json` unless the host's `UseRecordedMetadataStorage` or the catalog's `BindRecordedMetadata` says otherwise. A v3 manifest that still holds marks fails pre-flight with [FT3020](/docs/diagnostics/FT3020.md) until you move them with `flowthru migrate` (below). A v3 manifest without marks is discarded like any older cache.

An older Flowthru never writes over a newer manifest or a newer recorded-metadata document: either fails pre-flight ([FT3014](/docs/diagnostics/FT3014.md), [FT3021](/docs/diagnostics/FT3021.md)) and is left as it is.

### EF Core's ephemeral databases and schemas are removed

`UseEphemeralDatabase<TContext>(…)`, `UseEphemeralSchema<TContext>(…)`, `EFCoreLifecycleExtensions`, `EphemeralDatabaseOptions`, `EphemeralSchemaOptions` and `PreserveOnFailure` are gone. They dropped a database or schema at the end of every run, `--dry-run` included, whether or not the run had created it. There is no code fix: remove the call, and

- declare the tables you staged in it as staging items: `.Staged()` on the production item stages it in the same table in `{schema}_staging`, so the second `DbContext` that mapped the staging schema can go (`.WithStagingSchema("staging")` keeps the schema's old name), and write the production item as usual ([write-audit-publish](/docs/guides/write-audit-publish.md));
- drop `EnsureCreated()` calls that only existed for the ephemeral schema: a run creates the schemas and tables its items write when they are missing;
- run `flowthru clean` to drop the schemas runs created, instead of relying on the end of a run.

Runs never drop anything. See [SpaceflightsStagingSchema](/examples/advanced/SpaceflightsStagingSchema/) for a worked migration.

### Recorded metadata is version 4

Version 2 adds the ownership records of the schemas runs created. Version 3 keys each invalid mark by every check the stored data failed (below). Version 4 adds the ownership records of the tables runs created ([`clean` owns tables](#flowthru-clean-owns-tables-not-just-schemas)). A version 1, 2 or 3 document fails pre-flight with [FT3020](/docs/diagnostics/FT3020.md) until `flowthru migrate --apply` upgrades it. Every invalid mark is kept: a version 2 mark becomes a mark with one entry, for the check it named, with an empty definition hash and no fingerprint, since version 2 didn't record them.

### `flowthru check` no longer lifts invalid marks

An item marked invalid stays marked until a step rewrites it and its checks pass. Data that failed a check is treated like missing data, which only a rewrite brings back. `flowthru check` used to lift a mark when the check that set it passed on what's stored; now nothing but a rewrite clears one, so data fixed by hand stays refused until the step that writes it runs again. A cached run re-runs that step on its own, because its output is marked.

`flowthru check` also adds to marks now. An Error check that fails on demand on an item a step writes adds its failure to the item's mark, and marks the item invalid if it wasn't. Readers refuse it from the next run, and the step that writes it re-runs. An input no step writes is never marked, since no rewrite could clear it. Its failures are printed, but they don't count toward the exit code (below).

A mark now lists every Error check the stored data failed, like a test report, not only the first:

- **A step's write replaces the mark** with that write's results: the `AfterWrite` checks it failed, or no mark when they pass.
- **`flowthru check` adds the failures it finds** and never removes an entry. A failure replaces the earlier entry of the same check.
- **Each entry records** the check's label, its definition hash, the fingerprint of the data it judged, the timing it ran at (`AfterWrite` or `OnDemand`), what it found, and when.

The API changes with it:

- `OnDemandReport.LiftedInvalidMarks` is gone. `OnDemandReport.InvalidItems` lists the checked items that are marked invalid once the check is done, and `flowthru check` prints each as `⊘ <item>: marked invalid; readers refuse it until a step rewrites it`.
- `InvalidItemMark` is `(Failures, RecordedAt)`: `Failures` maps each failed check's id to a `MarkedFailure(CheckLabel, DefinitionHash, ItemFingerprint, Timing, Detail, RecordedAt)`. Read what used to be `mark.CheckId` and `mark.CheckLabel` from `mark.Earliest()` (its `Key` and `Value.CheckLabel`), or describe them all with `mark.Describe()`.
- `CheckCache.MarkInvalid(itemLabel, checkId, checkLabel, detail)` is `MarkInvalid(itemLabel, failures)`, which replaces the mark, and `CheckCache.AddToMark(itemLabel, failures)` adds to it.
- `CheckAt`'s members have serialized names (`after-write`, `on-demand`, …), so a single timing can be stored.
- A read refused for an invalid mark names every failed check in its message, and its `CheckFailed.Timing` is the timing of the earliest entry.

### `flowthru check` exits with the number of items marked invalid

`flowthru check` used to exit `0` or `1`, and `2` for an unknown `--item`. It now exits with the number of items in the checked scope (every item, or the `--item` selection) that are marked invalid when it finishes, so cron can tell how much is wrong and `0` still means nothing is refused:

| Exit code | Meaning |
|---|---|
| `0` to `125` | That many checked items are marked invalid, counting marks already there. It counts items, not failed checks, and stops at 125 (exit codes wrap at 256, and the shell reserves 126 and above). |
| `255` | It couldn't check: a bad argument, an `--item` no flow uses, flows that don't build, recorded state a run would refuse, the state lock held or lost, or an item whose stored data couldn't be loaded. It wins over a count. |

An Error resource check that fails counts as a failed check on every item in scope that a step writes through the resource: it is added to each one's mark, so the exit code counts them. It used to exit `255`. `OnDemandReport.Incomplete` no longer counts a failed resource check.

What to change:

- a script that tests for `1` tests for non-zero, and treats `255` apart if "couldn't check" should alert differently;
- an Error failure on an input no step writes no longer fails the command, since nothing marks or refuses that input. Watch it with an `AfterWrite` check on the item its producer writes, or read `OnDemandReport.Items` from code;
- a script that expected `0` after a passing check now gets the count of items that were already marked. Only a step rewriting an item clears its mark.

The codes are constants in `Flowthru.Cli.CheckExitCodes`, and `CheckExitCodes.For(report)` maps an `OnDemandReport` to its code. `OnDemandReport.Incomplete` says whether the check judged everything it was asked to.

### Runs and `flowthru check` hold a state lock

A run that writes, `flowthru check`, `flowthru migrate --apply` and `flowthru clean --apply` / `clean adopt` now take a lock on each recorded-metadata document they use. Runs share it with each other; check, migrate and clean hold it alone. So a check never judges an item while a step rewrites it, and two operations never lose each other's saves.

- **Overlapping a run with a check now refuses one of them** with [FT3030](/docs/diagnostics/FT3030.md), which names the holder. Pass `--wait <timeout>` (or `ExecutionOptions.StateLockWait`) to wait instead. A crashed holder frees the lock within 30 seconds, and `flowthru unlock <id> --apply --force` breaks it sooner. A lock lost while running fails the operation with [FT4011](/docs/diagnostics/FT4011.md), after it saves its state.
- **Recorded metadata must be bound to a store that can hold the lock:** a local file, S3 or an EF Core document. Any other store (an HTTP source) is refused with [FT3031](/docs/diagnostics/FT3031.md). A custom state store implements `ISupportsStateLock` and passes `ISupportsStateLockLaws`.
- **A lock record sits beside each document,** `metadata.json.lock` (or `<key>.lock` on S3, and the row keyed `<key>.lock` in an EF Core state table). It describes only the operations running now, so keep it out of version control. Releasing the lock rewrites the record rather than deleting it, so the file stays.
- **Upgrade only while nothing holds the lock.** The lock record isn't migrated; a record from a newer Flowthru is refused with [FT3032](/docs/diagnostics/FT3032.md) until its operations finish (or `flowthru unlock --all --apply`).
- **API:** `IFlowthruService.CheckAsync(items, force, stateLockWait, ct)`, `StateMigrator.ApplyAsync(scope, stateLockWait, ct)`, `NamespaceCleaner.ApplyAsync(catalogs, stateLockWait, ct)` and `NamespaceCleaner.AdoptAsync(items, stateLockWait, ct)` take the wait before the cancellation token: pass the token by name or add `TimeSpan.Zero`. `StateMigrator` and `NamespaceCleaner` throw `PreFlightFailedException` carrying FT3030–FT3032 when they can't take the lock.
- **A custom `IS3Gateway`** implements three new members: `ReadObjectVersion` (an object's bytes and ETag), `PutObjectIfVersion` (a write conditional on the ETag, or on no object) and `CopyObject` (a copy inside the store, for publishing a staging object in place). The S3 store needs `s3:GetObject` and `s3:PutObject` on `<key>.lock`, and conditional writes that are atomic: AWS S3 and MinIO are.
- **A store that ignores conditional writes is refused** with [FT3040](/docs/diagnostics/FT3040.md). The first time an operation takes a lock, Flowthru writes the record back unchanged with a version it isn't at, and as a create over it; a store that accepts either (an S3-compatible store ignoring `If-Match` or `If-None-Match`) can't keep operations apart. Use a store that applies them.
- **The cache manifest has a lock record too,** `cache.json.lock` (or `<key>.lock`) beside it, held shared by runs and checks so their cache saves take turns. It never refuses an operation. Keep it out of version control with the others.
- **The lease is a host setting.** `ExecutionDefaults.StateLockLease` (default 30 seconds, at least 3; `ConfigureExecution(o => o.StateLockLease = …)` or `Flowthru:Execution:StateLockLease`) or `--lease <timeout>` for one command; holders renew every third of it. Hosts sharing a store whose clocks differ by more than two thirds of the lease drop each other's live entries ([FT4011](/docs/diagnostics/FT4011.md)): lengthen the lease to at least one and a half times the difference. The internal `StateLocking` built with a lease and no renewal now renews every third of that lease, not every 10 seconds.

### A run's state is passed explicitly

A run's invalid marks, check cache, state lock, clock and observations used to reach steps and items through ambient context (`AsyncLocal`s) that the host set and anything could read. Now the host builds one `RunState` per run or `flowthru check` and passes it down: the scheduler gives each step a `StepRun`, and the step loads and saves through it. Nothing works differently for a step declared with `AddStep` or a generated Python step; a hand-written step, scheduler or test changes:

- **`IStepNode.Execute()` is `Execute(StepRun run)`.** Load inputs with `StepInputs.Load(run, item)` and save outputs with `StepOutputs.Save(run, StepOutputs.Of(item, value), …)`. A step that calls `item.Load()` or `item.Save(…)` itself runs outside the run: marks aren't refused or recorded, cached passes aren't used, and a write to a staged item isn't redirected to its staging item. The same goes for an item view you write that forwards `Load()` to a Flowthru view such as `AsStream()`: pass Flowthru's view to the step instead.
- **`Step<TIn, TOut>`'s `loadInputs` and `saveOutputs`** take the run: `run => StepInputs.Load(run, input)` and `(run, output) => StepOutputs.Save(run, StepOutputs.Of(item, output))`. So do `PythonStep`'s.
- **`IFlowScheduler.ExecuteAsync(flow, run, options, ct)`** takes the run, and runs each step with `step.Execute(run.For(step))`. `scheduler.ExecuteAsync(flow, options, ct)` stays, as an extension method that runs against `RunState.Detached(flow)`: no cache, no marks, no lock, as `BuiltFlow.RunAsync` does. In a test, execute a step alone with `step.Execute(StepRun.Detached(step))`.
- **`StepInputs.Load` and `StepOutputs.Save`** take the `StepRun` first. **`InPlaceView.CheckBeforeRead(run)`** and **`InPlaceView.WriteBytes(run, write)`** take it too; an engine step calls them in `Execute`.
- **Removed:** `CheckRunScope`, `CheckCache.Current` and `CheckCache.Use`, `ObservationLog.Current` and `ObservationLog.Use`, and the internal ambient lock session. `CheckCache` only caches now: `MarkInvalid`, `AddToMark`, `InvalidMark`, `ClearInvalid` and `InvalidityChanges` are gone, since marks no longer live in it, and its constructor is `CheckCache(manifest, clock, force)`.
- **Saves of state documents name their lock.** `CacheManifestStore.UpsertEntriesAsync(…, recordedAt, writeLock, ct)`, `CheckCache.SaveAsync(item, writeLock, ct)` and `RecordedMetadataStore.SaveAsync(item, changes, writeLock, ct)` / `SaveOwnershipAsync(…)` take a `StateWriteLock`. Pass `StateWriteLock.Unlocked` from a tool or test that knows nothing else writes the document; Flowthru's own operations save under the lock they hold, and write without one only where a run with validation off went ahead without it, which warns.
- **`StagedWriteSession.Open()` and `CloseAsync()`** are `StagedWriteSession.Begin(logger)` and `DisposeAsync()`. The session stays ambient for the storage adapters inside a save (`StagedWriteSession.Current`), since adapters are called without the run; a test of a store that shares a connection across staged writes opens one with `await using var session = StagedWriteSession.Begin();`.
- **Generated Python steps** load through `StepInputs.Load` and save all their outputs through one `StepOutputs.Save`: they now refuse inputs marked invalid, run `BeforeRead` checks, and judge every output's `BeforeWrite` checks before saving any, as C# steps always did.
- **Marks don't need the cache manifest.** A run whose cache manifest is lost or refused (with validation off) still refuses every marked item and records the marks it finds; it used to skip both.
- **The lock's clock.** `StateLocking`'s clock now also times the pause before retrying a contended lock record or a busy writer slot, so a test on a fake clock must move it for those to proceed.
- **Diagnostics through `ILogger`.** A failed cleanup of a staged leftover, a failed observation and a failed close of a staged-write session log a warning through the run's logger instead of `System.Diagnostics.Trace`.

### `flowthru unlock --apply` keeps live holders

`flowthru unlock <id> --apply` and `unlock --all --apply` remove only holders whose lease lapsed. A live holder is kept and named with what it is doing, and `unlock` exits `1`; add `--force` to remove it anyway. `--force` without `--apply` is a usage error. In code, `StateLocks.BreakAsync(holderIds, all, force, ct)` takes `force` before the cancellation token, and `StateLockStatus.Refused` lists the holders kept.

### Each CLI command takes only its own flags

A flag another command takes is a usage error (exit `2`, `255` for `check`) naming the flag and the command, where it used to be ignored: `clean --apply --dry-run` used to drop schemas, and `check --only X` checked every item. `check` selects items with `--item`; `--only` selects steps and belongs to runs. `catalog list` and `catalog checks` take only `--env`. `--env` given to a host whose catalogs select no environment (the one-argument `RunStandaloneAsync` callback) is a usage error too, since it would change nothing, and so is a `--flow` no flow is registered under, which lists the registered flows instead of throwing.

### `flowthru catalog list` lists the catalog; the check matrix is `catalog checks`

`catalog list` used to print the check-timing matrix. It now prints the catalog itself: every registered catalog's items with their bindings in the environment (see the CLI README). Run `flowthru catalog checks --env <name>` for the matrix; its output is unchanged. `catalog list` doesn't build the flows, so a flow that fails pre-flight no longer fails it, and an item whose binding can't be built is listed with the reason and makes it exit `1`. `catalog` with any other subcommand, or none, is a usage error (exit `2`).

### `flowthru clean` owns tables, not just schemas

A run now records each table it creates, wherever it lives: a schema it created, an adopted schema, `public`, or a SQLite file. `clean --apply` drops exactly those tables, then each recorded schema left empty. Nothing goes with `CASCADE`: a table no run created survives, and keeps its schema. Run `clean` without `--apply` first; the plan lists each table and schema it would drop.

- **`clean` now drops tables in `public`** that a run created, production tables included, and Flowthru's own EF Core state table when a run created it (last, and only once its records are settled). A table that existed before the run is never dropped. If a run created a table you want to keep, drop its record: it is under `OwnedTables` in the recorded metadata.
- **A schema `clean` owns is dropped only once it is empty.** One holding a table no run created is kept, with its record, and the plan names what it still holds. `clean adopt` claims a schema, never the tables in it.
- **Recorded metadata is version 4** ([FT3020](/docs/diagnostics/FT3020.md) until `flowthru migrate --apply`). The migration keeps every namespace record and adds an empty `OwnedTables` section. A schema a run created before this version is marked `TablesUnrecorded`, since its tables were never recorded: `clean` treats the table of each declared item in it as Flowthru's while the schema's object ID still matches, and keeps every other table in it. An adopted schema isn't marked.
- **SQLite tables are owned too.** A SQLite table has no object ID, so its identity is the SHA-256 of its definition: one recreated with the same definition can't be told apart.
- **API:** `ISupportsProvisioning` has four new members, `Table`, `ListNamespace()`, `IdentifyTable(table)` and `DropTable(table, expectedObjectId)`, and `DropNamespace` must refuse a namespace that isn't empty rather than cascade; `ISupportsProvisioningLaws` checks all of it. `ProvisionResult.CreatedTables` lists the tables `Provision()` created (`WithTables(…)` sets them), and `NothingCreated` now means nothing at all. `CleanPlan` is `CleanPlan(Tables, Namespaces)`, with `TableCleanup` entries; `CleanAction.Forget` also covers a table recreated outside Flowthru. `RecordedMetadata.OwnedTables` holds `TableOwnershipRecord`s, `OwnershipRecord.TablesUnrecorded` marks a migrated schema, and `RecordedMetadataStore.SaveOwnershipAsync` takes table changes (`TableOwnershipChange`) beside namespace changes.

### A slice that matches nothing fails pre-flight

A `--from`, `--to`, `--only` or `--exclude` pattern that matches no step or item label, a `flows:` label no step's flow carries, and an unknown flow label fail pre-flight with [FT3016](/docs/diagnostics/FT3016.md), with the closest label when one is close. They used to run fewer steps than asked, or none, and succeed. `IFlowthruService.RunAsync("unknown")` returns that pre-flight failure instead of throwing `InvalidOperationException`, and `BuiltFlow.RunSliceAsync` fails the same way for a label it can't find.

### `.Bind(…)` twice throws

An item declaration that calls `.Bind(…)` twice (plain or per environment, in any order) throws when the catalog is built, as `.Staged(…)` twice does: the second binding used to replace the first silently. [FT1426](/docs/diagnostics/FT1426.md) reports it at build time when the declaration chain shows it.

### The staged-leftover sweep takes a cutoff

`ISupportsStagedLeftoverCleanup.RemoveStagedLeftovers()` is `RemoveStagedLeftovers(DateTimeOffset writtenBefore)`: remove only leftovers last written before the cutoff, since a newer one may be another run's write in progress. An implementation reads each leftover's last-write time and skips the newer ones; `ISupportsStagedLeftoverCleanupLaws` checks it. `StagedLeftoverCleanupHook` takes the cutoff in its constructor.

### Upgrading recorded state with `flowthru migrate`

`flowthru migrate` upgrades the durable state Flowthru recorded to the versions this Flowthru reads. It runs inside your program, like every other command, so it sees the bindings your host and catalogs declare:

```bash
dotnet run -- migrate                      # show the plan: each document, from → to, and its steps
dotnet run -- migrate --apply              # make it
dotnet run -- migrate --catalog Spaceflights --apply   # one catalog's recorded metadata
dotnet run -- migrate --all --apply        # every catalog in the project
```

- **The plan comes first.** Without `--apply` nothing is written. The plan lists each document, its stored version, the version it's written at, and each step.
- **Per catalog.** Each catalog's recorded metadata is migrated with that catalog. With one catalog, `migrate` covers the whole project; with several, name them with `--catalog` or pass `--all`. The cache manifest is upgraded once no catalog's marks remain in it.
- **No backup files.** Each document is written whole through its binding's staged write when it has one, so it's replaced atomically or not at all. Durable state is written to its new home before it leaves the old one, and nothing is written while any document is blocked (newer, unreadable, or missing an upgrader).
- **Safe to repeat.** At the current versions it reports "Nothing to migrate".

The first migration moves each invalid mark out of a v3 manifest into the recorded metadata of the catalog that declares the item (the host's document for an item no catalog declares), then rewrites the manifest at v4 with its cached results intact.

Code changes aren't migrated by `flowthru migrate`: apply the analyzers' code fixes with `dotnet format analyzers --diagnostics <ids>`.

### Stricter analyzers

These diagnostics fail builds that compiled before. Every one that has a code fix can be fixed across a whole solution from the command line, for example:

```sh
dotnet format analyzers --diagnostics FT0001 FT1005 FT1405 FT1416 FT1417 FT1418 FT1421 FT1422
```

`dotnet format analyzers` applies a diagnostic's code fix everywhere the diagnostic is reported. Run it once per batch of diagnostics, rebuild, and review the diff. FT1006's fix keeps the last `Definition` of each NewType (by file path, then position) and removes the others, so check that the one kept is the one you want.

- **FT0001** (a switch over a closed sum misses a case) is now an **Error**, not a Warning. It also fires behind a `_` arm that produces a value. Its code fix adds the missing arms.
- **FT1005** (a mutable item schema) reports a `set` accessor (fix: `init`) and mutable collection types: `List<T>`, `T[]`, dictionaries and the other list shapes. The fix turns them into `IReadOnlyList<T>` or `IReadOnlyDictionary<TKey, TValue>`. Sets get no fix (see FT2010).
- **FT1405**: a check or observation label must be passed as `label:`, not positionally.
- **FT1406**: an item label must be a configuration key segment (no `:`, no `__`, no surrounding whitespace), or no `Flowthru:Catalog:<Label>` override could reach it.
- **FT1102** also flags a configuration-bound item, or an item declared `.ReadOnly()`, used as a step output. **FT1415** flags an item declared `.WriteOnly()` used as a step input. **FT1425** flags a step output whose binding can only be read (see [A step may write only a binding whose halves can be written](#a-step-may-write-only-a-binding-whose-halves-can-be-written)).
- **The catalog analyzers read helper-built declarations.** FT1102, FT1414, FT1415, FT1417, FT1419 and FT1425 now follow an anchor built by a helper in the same project whose body is the chain itself (an expression-bodied method or property, or a single `return`), and the source generator records such declarations for other projects. An item that a helper declares `.ReadOnly()`, or that a helper builds without `.Streamable()`, can now fail the build where it used to fail at pre-flight or when the view ran. FT1414 and FT1417 offer no fix when the place to change is inside the helper. See [Declarations the analyzers read](/docs/diagnostics/README.md#declarations-the-analyzers-read) for where the line is.
- **FT1416**: a leftover `.Constrain(…)`. Its code fix rewrites it into constraints and opt-ins.
- **FT1421**: a relative `.AtPath(…)`. **FT1422**: `UseDataRoot(…)` or `new BindingContext(dataRoot: …)`. Their code fixes move the item onto `LocalRoot.Data` and bind it (see "Local bindings name their root").
- **FT1426**: `.Bind(…)` called twice in one declaration. It has no fix: keep the binding you meant.
- **FT1427** (Warning): a `.CheckExists()` that restates the default. Its code fix removes it. **FT1428** (Info): an explicit `at:` that spells out what `Auto` derives. Its code fix writes `CheckAt.Auto`. **FT1409** also reports a grouped check whose `at:` and its group's meet only depending on the item's role.
- **FT1417**: a capability opt-in (`.Transient()`, `.Streamable()`, …) after `.Bind`. Its code fix moves it before `.Bind`.
- **FT1418**: an assignment to a removed `StorageTraits` member. Its code fix deletes it.
- **FT1410**: in a strict catalog (`RequireExplicitBindings => true`), an item without `.Bind` is a build error.
- New check-timing and declaration errors: FT1006, FT1401–FT1404 and FT1407–FT1409. FT1411 warns about a malformed item doc comment. FT1412 reports an environment case the host can't create because it has no public parameterless constructor. FT1413 warns about an environment case that isn't `sealed`, and FT0001 now counts unsealed and class cases too. See the [diagnostics reference](/docs/diagnostics/README.md).

### Rows must have their required members

The JSON, Excel, XML and Google Sheets readers now fail a row that omits a C# `required` member. They used to load it with a default value. The "every row should deserialize" built-in check catches this at pre-flight.

### EF Core rejects collection shapes it would drop

When an EF Core adapter is built, it now rejects these shapes (`EFCoreCollectionShapeGuard`):

- a non-owned navigation the item's query doesn't `Include` (it used to read back empty);
- `ImmutableArray<T>` (EF Core can't snapshot or materialize it);
- an owned collection with a fixed-size initializer, such as `= []` on an `IReadOnlyList<T>`. Every load would throw. Give it no initializer (mark it `required`) or `new List<T>()`.

### A directory save refuses keys its load can't read back

A `DirectoryOf<T>` save (`b.Directory(…)`) fails, before it writes anything, when an entry's key names a file the directory's load would never read: a file in a subdirectory (load reads the directory's top level only), or a name the file pattern doesn't match (`notes.md` under `*.json`). The failure names the key and why. Saves used to write such files, and the next load silently left them out. Key each entry by a file name directly inside the directory that matches the pattern, or bind a pattern that matches your names (`.WithFilePattern("*.svg")`).

### The EF Core document store refuses bytes it can't keep as text

A document in Flowthru's state table (`.EFCoreDocument(key)`) is kept as UTF-8 text. A write whose bytes aren't valid UTF-8, or contain NUL, now fails before anything is stored, naming the document. Such a write used to succeed and read back mangled or empty. Bind a text format such as `b.Json()` to the document, or keep binary data in a file. A document that starts with a UTF-8 byte-order mark now keeps it, so it reads back byte for byte.

## Changed behaviour

- **`InvalidValues` doesn't count nulls by default.** A null is missing, not invalid (as in ODCS and Soda). Pass `countNulls: true` for the old count. Percent thresholds (`MustBe`, `MustNotBe`) now compare within the precision a failure shows.
- **A failed pre-flight still emits run metadata.** Pre-run and post-run providers run after every pre-flight failure, including an unknown environment, a failed registration check and an invalid merged DAG, so the JSON run file is always written. Unless it's a dry run, the check results pre-flight judged are saved too, so the next run reuses them. `FlowResult.PreFlightFailed` marks such a run. The diagnostics `OutputExistenceProvider` and `RowCountProvider` say "not run" instead of reporting every output missing or probing the stores.
- **`flowthru check` load failures.** When an item's stored data can't be loaded, `flowthru check` prints the load failure on stderr and exits 255, also for an item that only observes. It used to report a synthetic "should exist" result. The item's report says so itself (`ItemReport.Loaded`, `ItemReport.LoadError`).
- **`catalog checks` and `check` print pre-flight errors with their FT codes** and exit 1 (`check`: 255) when the flows don't build. `ResolveCheckTimings` and `CheckAsync` throw `PreFlightFailedException`, which carries the errors.
- **An unbound item the run only reads fails hermetic pre-flight.** The implicit in-memory binding is for intermediates only.
- **A binding failure** (a missing service, a malformed override) is pre-flight error FT3011, reported for every unbindable item.
- **Staged writes** use a hidden `.{name}.flowthru-staged-*` name, and pre-flight sweeps leftovers from a crash. Directory saves are staged and swapped in once every entry is written. The sweep removes only leftovers older than every live run that shares the state lock, less one lease, so it never deletes another run's write in progress; without a state lock it removes those older than one lease. A fresh leftover from a crash goes at a later run.
- **Ctrl-C keeps the state consistent.** A cancelled run still discards its staged writes and saves its cached check results and invalid marks, each bounded by 30 seconds, then reports the cancellation. A save outlasting the lease keeps its writer slot, and cancelling while taking the state lock releases what was taken.
- **The CLI prints `✓ step (cached)`** for a step skipped because its cached result was reused.
- **EF Core saves stage as a transaction** when the item has `AfterWrite` checks. A failed check rolls the write back, where it used to stay committed and marked invalid. A custom `WithSave` runs inside that transaction, so it must not begin its own. Inside a transaction on SQLite, `BulkSave.TruncateAndInsert` empties the table with `DELETE`, because SQLite's truncate runs `VACUUM`. On PostgreSQL, a save that truncates (`BulkSave.TruncateAndInsert`, or a custom `WithSave` running `TRUNCATE`) now holds the table's `ACCESS EXCLUSIVE` lock until the `AfterWrite` checks pass and the transaction commits, so other readers of that table wait through the checks.
- **A hermetic dry run doesn't read the cache manifest.**
- **EF Core read probes** warn, rather than fail, on facet-only column-type drift (`numeric(18,6)` against `numeric`), like write probes (#153).
- **The EF Core fused `INSERT … SELECT` save** falls back to the materialised save for client-computed projections and inside a caller's open transaction.
- **The FT1005 code fix** spells out a target-typed `new()` as `new List<T>()` rather than `[]`, which EF Core owned collections reject on load.
- **The FT1406 code fix** rewrites a constant the label reads only when item labels are its only users. A constant shared with anything else may be a real configuration path, so the fix inlines the repaired label instead.
- **`.Observe`, `.ReadOnly`, `.WriteOnly`, `.MaxWriters`, `.MaxReaders`, `.Bind`, `.Staged` or `.Transient` inside a `CheckGroup` throws** when the item is declared. A group keeps only checks, and the rest used to vanish. Declare them on the item, outside the group.
- **Mermaid** draws configuration-bound items as hexagons, and labels a publish step's edge into its item with the rung it publishes on (`-->|in-place|`, `-->|native|`, `-->|copy|`).
- **A bulk transfer's streaming rung needs the opt-ins.** `AddBulkTransfer` streams only from a source declared `.Streamable()` into a target declared `.StreamingSink()`. It used to fall back to whatever the selected environment's adapter could do, so a rung could appear in one environment and vanish in another. Without the opt-ins, the transfer negotiates its other rungs, and fails pre-flight with FT3008 when none is left.
- **A run creates what its items write.** Before a run that isn't a dry run writes an EF Core item, Flowthru creates its schema and table, and the tables its foreign keys reference, when they are missing. It only adds; a failure is pre-flight error [FT3024](/docs/diagnostics/FT3024.md). A dry run creates nothing, and its write-target probe passes for a table a run would create.
- **A step downstream of a failed step never runs** over whatever an earlier run left in its inputs: it fails with FT4008 (see [A failure stops only the steps that depend on it](#a-failure-stops-only-the-steps-that-depend-on-it)).
- **A configuration item's fingerprint** is a full lowercase SHA-256 digest, like every other item's, so cached check results for configuration items miss once.
- **A GraphQL query item's `Exists()`** asks the endpoint and is `false` when it answers with no data, as its sample probe already reported.
- **Parquet** reads a file that lacks only optional columns, with those properties null. So does **CSV**, and a CSV header mismatch names every missing required column, not only the first.
- **A configuration item's "should conform to the schema" check binds the section** to the item's type: a value that doesn't convert fails it. It used to check only that the section existed.
- **A streamed view of an item constrained to `CanRead = false` refuses to load**, like the item itself, and carries its constraints.
- **A list binding option set to a single configuration value** (`Flowthru:Catalog:Item:Key=value` for an option the code sets as a list) is a one-element list, and a configured scalar replaces a code list instead of merging with it.
- **`RegisterCatalog` refuses a catalog that already has a binding context** from `WithBindingContext(…)`: the host's context used to replace it silently. A registered catalog binds against the host's configuration, data root and services.
- **`ReplaceBinding` (and FUnit fixtures) bind the replacement with the catalog's services** and stage it like the item's own binding.
- **A cached step that re-runs says why** at Information level (`↻ step re-runs: output 'X' fails check '…'`), when an output is marked invalid or fails a check added since it was written. `CachePlan.StaleReasons` carries the same reasons.
- **A rewritten output keeps no stale mark when a sibling fails.** When one of a step's outputs fails its `AfterWrite` checks, or a later one fails to publish, a sibling output whose new data stands in its store and passed its own checks has its mark replaced, as a successful step would. It used to keep its old mark until the whole step succeeded. A sibling whose staged write was discarded keeps its old data and its old mark.
- **A staged write whose discard fails is logged** as a warning naming the item, where the failure used to be dropped.
- **A `.flowthru-staged-*` name is used by every Flowthru file writer**, including the local S3 gateway, the HTTP cache and the JSON and Mermaid metadata files, so pre-flight's sweep covers their leftovers too.
- **Python pre-flight runs the launcher's probe**, which nothing called before: a missing `torchrun` or `accelerate`, too few GPUs or a missing accelerate config file now fails pre-flight. A flow without a Python step skips the Python requirements check, so a host that registers Python can run its C#-only flows without a venv.
- **`InProcessDuckDbEngine`** reports the rows its `COPY` wrote (it reported 0), and **Google Sheets** keeps whole seconds on a date-time read from a serial number.

## New features

- **Checks**: `.CheckEach` for rows, `.Check` for single values and datasets, ODCS-named dataset metrics (`DuplicateValues`, `InvalidValues`, `RowCount`, …), severities, ids, and a prerequisite chain that skips later checks when a built-in fails.
- **Check timings**: `at:` with `CheckAt.PreFlightSample`, `PreFlightFull`, `BeforeWrite`, `AfterWrite`, `BeforeRead` and `OnDemand`. `Auto` resolves from the item's role and binding. `.CheckGroup(at:, group:)` shares one set of timings. Streamed paths run the timings the eager path runs.
- **Cached check results**: a pass is reused while the check's definition and the item's fingerprint are unchanged (within `ttl:`). An item whose Error check failed is marked invalid, with every check it failed, and refused until a step rewrites it and its checks pass.
- **`flowthru check`** evaluates `OnDemand` checks against stored data (`--item`, `--force`), and **`flowthru catalog checks`** prints each check's resolved timings, observations and resource checks.
- **`flowthru catalog list`** prints every registered catalog's items, state catalogs included: type, description and custom doc elements, the environment's binding with each value and the configuration key that set it, ignored configuration keys, constraints and opt-ins. Secrets are redacted. `CatalogInspector` (resolved from the host's services) gives the same listing as data.
- **FUnit item tests**: test an item's checks against fixture files with `[JsonFixture]`, `[CsvFixture]`, `[ExcelFixture]`, `[ParquetFixture]` and `[XmlFixture]`, with build-time analyzers FU200–FU207 and their code fixes. A fixture that doesn't load fails its test unless the test declares `[FailsToLoad]`.
- **Catalog metadata**: item descriptions and owners lifted from XML doc comments, and `Definition` on `[FlowthruColumn]`.
- **Observations**: `.Observe(metric:, label:)` records a value every run, cached next to check results, printed by runs and `flowthru check`, and asserted in item tests with `report.Observed<T>`.
- **Cacheable EF Core items**: `b.Using<Db>().EFCoreTable().WithFingerprintColumn(e => e.UpdatedAt)` fingerprints the table by its row count and the column's latest value, so the cache plan can reuse the steps that read it while it is unchanged. `EFCoreQuery()`, `EFCoreEntity()` and `NpgsqlTable()` take it too, and a query's fingerprint covers only the rows its filter shows.
- **Transient EF Core tables**: `.Transient()` on an EF Core or Npgsql item deletes its rows after a run that succeeds, leaving the table.
- **Write-audit-publish for EF Core tables**: `.Staged()` on an EF Core or Npgsql table stages it in the same table in `{schema}_staging` (`{table}_staging` on SQLite), audits it there, and publishes it with one `INSERT … SELECT` inside the database ([write-audit-publish](/docs/guides/write-audit-publish.md)).
- **Flowthru's state in an EF Core database**: `modelBuilder.AddFlowthruState()` maps one table into your context, and `b.Json().Using<MyDb>().EFCoreDocument("metadata")` keeps recorded metadata (or the cache manifest) in a row of it, with its state lock in a sibling row. The table is part of your model, so your migrations include it; a context without migrations gets it from Flowthru. A model without it, or the InMemory provider, is refused before the run ([FT3034](/docs/diagnostics/FT3034.md)). `FileFormat.Using<TService>()` names the service a medium reads through, for medium packages to build on.
- **`flowthru unlock`** shows who holds each recorded-metadata document's state lock, and with `--apply` removes holders by id whose lease lapsed (`--all` removes every lapsed holder and resets an unreadable record; `--force` removes live ones too). **`--wait <timeout>`** waits for the lock instead of refusing, and **`--lease <timeout>`** sets how long its entries last between renewals.
- **Write-audit-publish for S3 objects**: `.Staged()` on an item bound with `.OnS3(bucket).At(key)` stages it at the same name under `.staging/` beside the object, and publishes it in place with a server-side copy, then deletes the staging object ([write-audit-publish](/docs/guides/write-audit-publish.md)).
- **`flowthru clean`** shows which schemas the catalogs' items live in that runs created, and drops them with `--apply`, checking each one's object ID first. `flowthru clean adopt <items>` records an existing schema so `clean` may drop it.
- **Resource checks** contributed by bindings (for example "database should be reachable") run once per shared resource.
- `BindingContext.WithMedium(medium)` is public, so a format's capability factories (`CreateStreamingView`, `CreateStagedWrite`, …) can be tested outside a flow against a live medium.
- The Python Arrow marshaller handles `IReadOnlyList<T>` and `ImmutableArray<T>` properties, and the XML singleton serializer round-trips read-only collections.
