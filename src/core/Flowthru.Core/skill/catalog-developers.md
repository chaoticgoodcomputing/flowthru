# Catalog Developers

Read this when **declaring schemas or catalog items** — the typed data definitions a Flow reads and writes. For Steps and Flows, see [flow-developers.md](flow-developers.md); for the formats, media, and databases you can back an item with, see [extensions.md](extensions.md).

## Schemas: the shape of a record

A schema is the typed shape of one record — a `[FlowthruSchema] public partial record`:

<!-- flowthru:snippet:docs:schema-minimal:start -->
```csharp
[FlowthruSchema]
public partial record NameSchema
{
  /// <summary>
  /// A person's name.
  /// </summary>
  [SerializedLabel("name")]
  public required string Name { get; init; }
}
```
_(source: [`Minimal/NameSchema.cs`](https://github.com/chaoticgoodcomputing/flowthru/blob/main/examples/starter/Minimal/src/Minimal/Catalogs/Schemas/NameSchema.cs))_
<!-- flowthru:snippet:docs:schema-minimal:end -->

- **`partial` is required** — a source generator adds members, and omitting `partial` is a design-time error (FT1001).
- **`[SerializedLabel("ext_name")]`** aliases a property to its external serialized name (a CSV header, JSON key, column). Without it, the property name is used verbatim.
- **`[SerializedEnum]`** serializes an enum as its string name rather than its numeric value.
- Prefer `required … { get; init; }` properties — records are immutable data, and `required` makes a missing field a compile error at every construction site.

## Catalog items: typed handles to stored data

A **catalog item** is a typed handle to a piece of stored data — `IItem<T>`, where `T` is the schema (or a collection of schemas). The mechanism: a catalog is any class deriving `CatalogAbstract`, and each item is a property returning `Declare(Item.Of<T>("label").Bind(b => …))`. `Item.Of` names the item and its container type, `.Bind` declares where and how it's stored, and `Declare` caches the bound item so the DAG sees one instance per property. An item with no `.Bind` is held in memory for the run, which suits intermediates:

```csharp
public IItem<IEnumerable<CompanySchema>> Companies =>
  Declare(Item.Of<IEnumerable<CompanySchema>>("Companies")
    .CheckConformsToSchema()
    .Bind(b => b.Csv().OnLocal(LocalRoot.Data).At("01_Raw/companies.csv")));

public IItem<IEnumerable<CompanySchema>> CleanedCompanies =>
  Declare(Item.Of<IEnumerable<CompanySchema>>("CleanedCompanies"));   // in memory
```

A step in the same run must write such an item: one the run reads but never writes fails hermetic pre-flight (FT3011). An item read from memory on purpose says so with `.Bind(b => b.Memory())`. A catalog that overrides `RequireExplicitBindings => true` makes a missing `.Bind` a build error (FT1410), with a code fix that adds `.Bind(b => b.Memory())` for you to replace.

A local file names its **root**, the way an S3 object names its bucket: `.OnLocal(LocalRoot.Data).At("01_Raw/companies.csv")`. A root is a typed name (`LocalRoot.Named("Raw")` declares another; Core ships `LocalRoot.Data`), and the host binds it to an absolute directory with `b.BindRoot(LocalRoot.Data, Path.Combine(basePath, "Data"))`. Configuration can set or move it under `Flowthru:Roots:<Name>`; a name there that no item or `BindRoot` uses fails pre-flight (FT3018). A root no host binds fails pre-flight (FT3019), naming the root and its items. `.AtPath(…)` takes only an absolute path: a relative literal is a build error (FT1421) whose code fix moves it onto `LocalRoot.Data`. Every binding value can be overridden from configuration without a rebuild, keyed by label: `Flowthru:Catalog:<Label>:<Key>` (e.g. `Flowthru:Catalog:Companies:Path`, which stays under the item's root, or `Flowthru:Catalog:Companies:Root`, which moves it to another root). The keys are the ones the binding reads (`Root` and `Path` for a local file, `Bucket` and `Key` for S3, a format's options such as `NullValues`); a label that names no item, or a key the selected environment's binding doesn't read, fails pre-flight (FT3017).

The project's own example:

<!-- flowthru:snippet:docs:catalog-raw-companies:start -->
```csharp
/// <summary>Raw company data imported from external sources.</summary>
public IItem<IEnumerable<CompanySchema>> Companies =>
  Declare(
    Item.Of<IEnumerable<CompanySchema>>("Companies")
      .CheckConformsToSchema()
      // About half of upstream ratings are blank; the preprocessing step drops those rows.
      .CheckEach(
        condition: c => c.CompanyRating.Length == 0 || Percent.IsMatch(c.CompanyRating),
        label: "rating should be a percentage or blank"
      )
      .Check(
        condition: r => r.DuplicateValues(c => c.Id).MustBe(0),
        label: "ids should be unique"
      )
      // Two of about 10,000 rows are blank, and preprocessing reads blank as false, so the
      // blanks are tolerated but bounded.
      .Check(
        condition: r =>
          r.InvalidValues(c => c.IataApproved, validValues: ["t", "f"])
            .MustBeLessOrEqualTo(0.1, unit: CheckUnit.Percent),
        label: "iata flag should almost always be present"
      )
      .Bind(b => b.Csv().OnLocal(LocalRoot.Data).At("01_Raw/companies.csv"))
  );
```
_(source: [`Spaceflights/Catalog.Raw.cs`](https://github.com/chaoticgoodcomputing/flowthru/blob/main/examples/starter/Spaceflights/src/Spaceflights/Catalogs/_01_Raw/Catalog.Raw.cs))_
<!-- flowthru:snippet:docs:catalog-raw-companies:end -->

The `"label"` is the item's identity in the DAG and diagnostics; keep it stable. Many projects split the catalog across `partial class` files (one per data layer) — that's starter convention, not a requirement; a single catalog class works identically.

## Built-in checks: "should exist" by default, the rest opt-in

The binding can answer four structural questions about the stored data. Every item asks the first, "should exist", without declaring it; the others it asks only when it declares them on its chain.

| Anchor method | Label (`BuiltinChecks.*`) | Runs by default (`at: CheckAt.Auto`) |
|---|---|---|
| `.CheckExists()` (on by default; `.WithoutCheckExists()` opts out) | `"should exist"` | pre-flight sample tier (`--validation-depth shallow`, the default), on an item the run doesn't write; a configuration item at `hermetic` |
| `.CheckConformsToSchema()` | `"should conform to the schema"` | pre-flight sample tier (`--validation-depth shallow`, the default), on an item the run doesn't write |
| `.CheckEveryRowDeserializes()` | `"every row should deserialize"` | pre-flight full tier (`--validation-depth deep`) — it reads every row |
| `.CheckWriteTarget()` | `"write target should be reachable"` | pre-flight sample tier; the probe has side effects (a sentinel file, an S3 PUT/DELETE), so declare it only where you want it |

Rules of thumb:

- **Raw inputs** (anything no flow writes) declare `.CheckConformsToSchema()`, so a dropped column fails pre-flight instead of mid-run; a missing file already does.
- **Configuration items** declare nothing: a missing `appsettings` section fails "should exist" at pre-flight, and loading it fails too. The configuration binding has no schema probe.
- **An input another system writes after the run starts** opts out with `.WithoutCheckExists()`. Don't declare `.CheckExists()` without `at:`: it restates the default (FT1427).
- **Outputs to a database or remote store** declare `.CheckWriteTarget()`; for EF Core it also checks the table's shape against the entity. Local file outputs rarely need it.
- On an item the run writes, the read-side built-ins can't judge data that isn't there yet, so `Auto` gives them no timing. Ask for `flowthru check` with `at: CheckAt.Auto | CheckAt.OnDemand`: `Auto` adds to the timings beside it.

Each takes `at:` like any check (only pre-flight and on-demand timings apply; `FT1407` flags the rest). They form a prerequisite chain — exists, conforms, deserializes, write target, then your own checks — and a failed link marks the later ones Skipped. FUnit item tests name them by the `BuiltinChecks` constants, and only the built-ins the item runs ("should exist" unless it opted out, plus the declared ones) appear in the report.

## Constraining how flows use an item

A raw input no flow should ever write is declared `.ReadOnly()`; an export no flow should read back, `.WriteOnly()`. `.MaxWriters(n)` and `.MaxReaders(n)` cap how many steps use the item's store at once. These are constraints: they ask nothing of the binding, so any binding satisfies them. A step that writes a read-only item, or reads a write-only one, is a build error (FT1102, FT1415), or a pre-flight error (FT3010) when the declaration isn't written inline. To require something of the storage instead, such as that it persists past the run, use an opt-in before `.Bind`: `.Persistent()` makes every `Bind` arm's binding prove it.

## The three storage axes

An item is defined by three independent axes — read them off the binding above:

| Axis | Question it answers | How it's expressed | Where it comes from |
|------|--------------------|--------------------|---------------------|
| **Container** | What in-memory shape? | `IItem<IEnumerable<T>>` = many rows; `IItem<T>` = a singleton. | Core |
| **Format** | How do bytes serialize? | `b.Json()`, `b.Csv()`, `b.Excel().WithSheet(...)`, `b.Parquet()`, … — or a service-backed store after `b.Using<TService>()` (`.EFCoreTable()`, `.GqlDeferred(...)`) | **Extensions** ([extensions.md](extensions.md)) |
| **Medium** | Where do the bytes live? | `.OnLocal(root).At(...)` for a local file under a root (`.AtPath(...)` for an absolute path); a remote store's own method for anything else: `.OnS3(bucket).At(key)`, `.OnHttp(baseUri).At(path)`. | Core (filesystem) + **Extensions** (Http, S3) |

These axes are orthogonal: a Parquet format doesn't know about HTTP, and the HTTP medium doesn't know about Parquet — the binding joins them. So "read a Parquet file over HTTP" is just `.Bind(b => b.Parquet().OnHttp("https://…/").At("rates.parquet"))` once `UseHttp()` is registered. Format options come before the location (`b.Excel().WithSheet("Sheet1").AtPath(…)`). `AtPath` rejects a URI with a scheme and names the medium method to use instead. A folder of like files is `b.Directory(f => f.Csv()).OnLocal(LocalRoot.Data).At("…")`, an `IItem<DirectoryOf<…>>`. **JSON is built into Core; every other format and non-filesystem medium comes from an extension** — check [extensions.md](extensions.md) for what's available and which package/`UseXxx()` to add.

## Configuration-bound items

A step's options are modeled as a catalog item too, bound from `appsettings.json` so a config change invalidates the affected downstream cache automatically:

<!-- flowthru:snippet:docs:item-config:start -->
```csharp
public IItem<SplitAndEncodeStep.Options> SplitOptions =>
  Declare(
    Item.Of<SplitAndEncodeStep.Options>("SplitOptions")
      .Bind(b => b.FromConfiguration().AtSection("Flowthru:Flows:DataEngineering:SplitOptions"))
  );
```
_(source: [`IrisFUnit/Catalog.cs`](https://github.com/chaoticgoodcomputing/flowthru/blob/main/examples/starter/IrisFUnit/src/IrisFUnit/Catalogs/Catalog.cs))_
<!-- flowthru:snippet:docs:item-config:end -->

For this to resolve, the host registers the configuration with `b.UseConfiguration(configuration)`. The catalog takes no constructor arguments: the binding reads the host's configuration when the item binds, and `Flowthru:Catalog:<Label>:Section` can repoint the section.

## Older forms

Projects written before bindings declared items with `CreateItem(…)` and a format chain ending in `.Build()`. Those forms no longer exist: every catalog item is `Declare(Item.Of<T>("label")…Bind(…))`. `.Constrain(t => t with { … })` is gone too: constrain the item on that chain with `.ReadOnly()`, `.WriteOnly()`, `.MaxWriters(n)` or `.MaxReaders(n)`, and require persistent storage with the `.Persistent()` opt-in (FT1416's code fix rewrites the old calls). Older projects also got every structural check automatically; now "should exist" runs on every item and the other built-ins are declared per item (see above), so add `.CheckConformsToSchema()` to inputs when migrating. `ItemFactory` and `new Item<T>(…)` are gone too: there is no standalone item, so a harness or test declares its items in a catalog.

## Outside a host

A catalog constructed directly (`new ShardCatalog(…)`, not resolved from DI) gets no roots, services or configuration from a host. Give it them with `.WithBindingContext(new BindingContext(configuration: config, services: provider).WithRoot(LocalRoot.Data, dataPath))` before reading any item (not on a catalog a `RegisterCatalog` factory returns: the host refuses it, since it binds registered catalogs itself); `.OnLocal(LocalRoot.Data).At(…)` paths then resolve under `dataPath` and `b.Using<TService>()` bindings resolve their service.

## Environments

A catalog that runs against different stores per environment derives from `CatalogAbstract<TEnv>`, where `TEnv` is a closed set of cases (`public abstract record Deployment : IClosedEnvironment` with a private constructor and nested `sealed record Development : Deployment`, …). Items that differ use the two-argument `Bind`, switching over the environment; items that don't differ keep the one-argument form:

```csharp
.Bind((env, b) => env switch
{
  Development => b.Parquet().OnLocal(LocalRoot.Data).At("02_Intermediate/companies.parquet"),
  Staging or Production => b.Using<SpaceflightsDbContext>().EFCoreQuery(),
})
```

Partials that switch add `using static <Namespace>.Deployment;` so arms read `Development =>`. Every case must be handled (FT0001 reports a missing one; no `_` arm is needed). The host selects the environment: `FlowthruCli.RunStandaloneAsync(args, (services, environment) => services.AddFlowthru(b => b.RegisterCatalog<Catalog>().SelectEnvironment(environment)))`. The CLI resolves `environment` from `--env`, then `DOTNET_ENVIRONMENT`, then `ASPNETCORE_ENVIRONMENT`, then `Development` (a host without the CLI calls `FlowthruEnvironment.Resolve(args)`). A name that matches no case fails pre-flight with FT3012, listing the valid names, before any step runs.

## Where Flowthru keeps its own state

Flowthru keeps two documents of its own: the cache manifest (which steps' outputs are current) and the recorded metadata (invalid-item marks and other state no run can regenerate). Both default to `.flowthru/` beside the project. The host moves them with `UseCacheStorage` and `UseRecordedMetadataStorage`, each of which takes either of two arguments:

- **A binding**, when the store is the same in every environment: `b.UseCacheStorage(c => c.Json().OnLocal(LocalRoot.Named("State")).At("cache.json"))`, with the host binding that root like any other (or `c.Json().AtPath("/var/flowthru/cache.json")`). The defaults stay beside the project, in the working directory's `.flowthru/`.
- **A catalog item**, when the store differs per environment: declare the documents in a small catalog with the two-argument `Bind`, register it with the same environment, and hand its items over. Their local paths sit under a root, like any item's, and each is overridable under `Flowthru:Catalog:<Label>:Path`.

Keep state per environment when each environment writes its own data: a Staging run's cache must not say Production's tables are current.

<!-- flowthru:snippet:docs:state-catalog:start -->
```csharp
/// <summary>Which steps' outputs are current, per environment.</summary>
public IItem<CacheManifest> Cache =>
  Declare(
    Item.Of<CacheManifest>("State.Cache")
      .Bind(
        (env, b) =>
          env switch
          {
            Development => b.Json().OnLocal(LocalRoot.Data).At(".flowthru/cache.json"),
            Staging => b.Json().OnLocal(LocalRoot.Data).At(".flowthru/staging/cache.json"),
            Production => b.Json().OnLocal(LocalRoot.Data).At(".flowthru/production/cache.json"),
          }
      )
  );

/// <summary>Invalid-item marks and other state no run can regenerate, per environment.</summary>
public IItem<RecordedMetadata> Metadata =>
  Declare(
    Item.Of<RecordedMetadata>("State.Metadata")
      .Persistent()
      .Bind(
        (env, b) =>
          env switch
          {
            Development => b.Json().OnLocal(LocalRoot.Data).At(".flowthru/metadata.json"),
            Staging => b.Json().OnLocal(LocalRoot.Data).At(".flowthru/staging/metadata.json"),
            Production => b.Json()
              .OnLocal(LocalRoot.Data)
              .At(".flowthru/production/metadata.json"),
          }
      )
  );
```
_(source: [`SpaceflightsHybridCatalog/StateCatalog.cs`](https://github.com/chaoticgoodcomputing/flowthru/blob/main/examples/advanced/SpaceflightsHybridCatalog/src/SpaceflightsHybridCatalog/Catalogs/StateCatalog.cs))_
<!-- flowthru:snippet:docs:state-catalog:end -->

<!-- flowthru:snippet:docs:state-storage-per-environment:start -->
```csharp
// The cache manifest and recorded metadata differ per environment, so
// they're catalog items (Catalogs/StateCatalog.cs) handed to the item
// overloads. Stores that are the same everywhere would use the binding
// overloads instead: UseCacheStorage(b => b.Json().OnLocal(root).At(…)).
flowthru.RegisterCatalog<StateCatalog>().SelectEnvironment(environment);
flowthru.UseCacheStorage(sp => sp.GetRequiredService<StateCatalog>().Cache);
flowthru.UseRecordedMetadataStorage(sp => sp.GetRequiredService<StateCatalog>().Metadata);
```
_(source: [`SpaceflightsHybridCatalog/Program.cs`](https://github.com/chaoticgoodcomputing/flowthru/blob/main/examples/advanced/SpaceflightsHybridCatalog/src/SpaceflightsHybridCatalog/Program.cs))_
<!-- flowthru:snippet:docs:state-storage-per-environment:end -->

Recorded metadata must outlive the run, since no run can regenerate it. Its binding overload only takes a store that persists (a local file, an S3 object, or an EF Core document, `b.Json().Using<MyDb>().EFCoreDocument("metadata")`), so `b.Memory()` doesn't compile there, and a catalog's `BindRecordedMetadata` override returns `IBinding<RecordedMetadata, object, IPersistentMedium>?`. An item handed to the item overload must be declared `.Persistent()`, as `State.Metadata` above is: FT1419 reports it at build time, FT3033 at pre-flight. The store must also hold a state lock; pre-flight refuses one that can't (FT3031). The cache manifest can be rebuilt, so it may live in memory.

## Registration

The catalog registers once in the host: `b.BindRoot(LocalRoot.Data, Path.Combine(basePath, "Data"))` then `b.RegisterCatalog<Catalog>()`. The catalog takes no constructor arguments; services a binding names with `b.Using<TService>()` are resolved from DI when the item binds. From there, a flow factory receives it and references items by property (`catalog.Names`) when wiring steps — see [flow-developers.md](flow-developers.md).
