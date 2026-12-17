---
status: accepted
contexts:
  - /src/core
exemplars:
  - /src/core/Flowthru.Core/Data/Catalog/ItemAnchor.cs
  - /src/core/Flowthru.Core.SourceGenerators/Algebra/ExhaustiveClosedSumSuppressor.cs
  - /src/core/Flowthru.Core/Validation/PreFlight/ReadOnlyBindingPreFlight.cs
  - /src/core/Flowthru.Core/Data/Catalog/CatalogListing.cs
  - /src/core/Flowthru.Core/Data/Catalog/LocalRoot.cs
  - /src/core/Flowthru.Core/Validation/PreFlight/ConfigurationOverridePreFlight.cs
  - /src/core/Flowthru.Core/Validation/PreFlight/EnvironmentInvariantPreFlight.cs
  - /examples/advanced/SpaceflightsHybridCatalog/src/SpaceflightsHybridCatalog/Catalogs/_02_Intermediate/Catalog.Intermediate.cs
---

# Catalog items are bound in place, per environment, through inspectable binding descriptions

Before this decision, an item's identity and its storage were one expression: `Item.Of<T>("Companies").Csv().AtPath(…)` ([ItemAnchor.cs](/src/core/Flowthru.Core/Data/Catalog/ItemAnchor.cs), [CatalogAbstract.cs](/src/core/Flowthru.Core/Data/Catalog/CatalogAbstract.cs)). That worked for one environment and failed at two. The SpaceflightsHybridCatalog example needed an abstract `Catalog`, a `DevelopmentCatalog` and a `ProductionCatalog`, with eight items written twice and the constructor plumbing (base path, `IConfiguration`, `DbContextFactory`) repeated in each subclass. EFCore builders validate their dependencies eagerly, so a binding can't be swapped after construction either. A test can't put a CSV fixture under an item whose production binding is a database table without running the production binding's code first.

A first prototype moved bindings into DI-resolved **profile** classes, one abstract member per item. A design review with Kedro and ODCS practitioners rejected that: an item had to be read in three files, and "where does this item live in production?" could only be answered by running code. This ADR replaces both the current coupling and the profile design.

## Decided

- **An item declares its binding in place.** `.Bind(…)` is part of the item's builder chain, alongside its constraints and checks ([0012](/src/core/docs/adr/0012-catalog-items-declare-checks.md)). Single-environment catalogs derive from `CatalogAbstract` and use `.Bind(b => …)`. `Declare(…)` takes the finished item; `Catalog` has no constructor arguments.
- **Environments are a closed set, declared once.** A multi-environment catalog derives from `CatalogAbstract<TEnv>` and items that differ use `.Bind((env, b) => env switch { … })`. On net10, `TEnv` is an abstract record with a private constructor and nested sealed cases. Partials that switch over it add `using static …Deployment;` so arms read `Development =>`. Items that don't differ keep the one-argument `Bind`. Adding an environment is one new case; every switch that doesn't handle it fails the build.
- **Exhaustiveness is enforced at build time.** C# reports CS8509 on every switch over an abstract record, even a complete one, because it can't know the hierarchy is closed. The usual answer is a `_ => throw …` arm, and with that arm a forgotten case is silent. So:
  - environment types implement the `IClosedEnvironment` marker, which is what makes an anchor offer the two-argument `Bind`;
  - FT0001 ([ClosedSumExhaustivenessAnalyzer.cs](/src/core/Flowthru.Core.SourceGenerators/Algebra/ClosedSumExhaustivenessAnalyzer.cs)) recognizes user environment types and reports a missing case as an error, with or without a `_` arm;
  - the FTS0001 suppressor ([ExhaustiveClosedSumSuppressor.cs](/src/core/Flowthru.Core.SourceGenerators/Algebra/ExhaustiveClosedSumSuppressor.cs)) removes CS8509 from switches over a closed sum that handle every case;
  - FT1412 requires each case to have a public parameterless constructor, and FT1413 warns when a case isn't sealed.

  The widened FT0001 and the suppressor were verified in a compile spike against the repo's pinned Roslyn. Users write no `_` arm and get the behavior C# unions will give. When the repo moves to .NET 11, `TEnv` becomes `union Deployment(Development, Staging, Production)` and both retire for it.
- **Binding arms return descriptions, not adapters.** `b.Parquet().AtPath("…")` and `b.Using<SpaceflightsDbContext>().EFCoreQuery()` are inspectable data: store kind, location, context type. Only the selected environment's description becomes a live adapter. So every arm of every environment can be evaluated without DI or I/O, which is what lets pre-flight, `flowthru catalog list --env <name>` and metadata export show where each item lives in each environment.
- **Environment cases carry no dependencies.** Services are named in the description and resolved from DI only for the selected environment. The context type is carried by a Core-defined, service-agnostic step, `b.Using<TService>()`, because a C# 14 extension-block member called with explicit type arguments must also be given the block's type parameters: `b.EFCoreQuery<SpaceflightsDbContext>()` can't infer the row type.
- **Code fixes the shape; configuration supplies values.** Code decides which backend each environment uses. Values resolve from `IConfiguration` first, keyed by label (`Flowthru:Catalog:<Label>:<Key>`), falling back to the literal in code. A list-valued option is a .NET configuration array (`…:NullValues:0`, `…:NullValues:1`), and a configured list replaces the code's list whole. A single value (`…:NullValues = "NA"`) is a one-element list, and configuration can't express an empty one. Connection strings come from the host's configuration. Secrets come from `IConfiguration` providers; Flowthru adds no credentials concept. Relative paths resolve against a data root registered with `UseDataRoot(…)`. *(2026-12-11: amended. The data root is replaced by named roots: a local binding names its root, `.OnLocal(root).At(path)`, and the host binds it; see the amendment below.)* An analyzer (FT1406) requires labels to be valid configuration keys. FUnit ignores overrides.
- **An item with no `.Bind` gets an in-memory binding,** provided it's only an intermediate: written and read within the run, verified at hermetic pre-flight, where a violation reports as FT3011 (`BindingFailed`). A strict mode (`RequireExplicitBindings`) makes a missing `.Bind` a build error (FT1410); its runtime throw stays as the backstop for anchors built outside `Declare(…)`.
- **One anchor type keeps the environment through the chain.** `ItemAnchor<T, TEnv>`; the static `Item.Of<T>` gives `TEnv = SingleEnvironment`, and inside a `CatalogAbstract<TEnv>` a protected static `Item` property shadows it. With separate environment-aware and unaware anchors, a check followed by a two-argument `Bind` lost the environment (found in the spike). A two-argument `Bind` on a single-environment catalog is hidden from IntelliSense.
- **The environment resolves from** `--env`, then `DOTNET_ENVIRONMENT`, then `ASPNETCORE_ENVIRONMENT` (hosts embedding Flowthru in ASP.NET Core), then `Development`. The CLI resolves it and hands it to the host's registration callback (`RunStandaloneAsync(args, (services, environment) => …)`), so the host doesn't parse it. The case type's name is the environment name; a name that matches no case fails hermetic pre-flight with FT3012 (`PreFlightError.UnknownEnvironment`).
- **`.Constrain` is a requirement on the binding,** checked at hermetic pre-flight (FT3010, [ConstraintPreFlight.cs](/src/core/Flowthru.Core/Validation/PreFlight/ConstraintPreFlight.cs)). It is compared against the traits of the adapter built from the selected environment's description, since descriptions don't report read and write capabilities. This replaced the construction-time ratchet of the old constrained storage adapter. *(2026-12-11: amended. `.Constrain` is removed, and nothing judges an item by its adapter's traits. What it expressed splits in two. Restrictions on use (`.ReadOnly()`, `.WriteOnly()`, `.MaxWriters(n)`, `.MaxReaders(n)`, [ItemConstraints.cs](/src/core/Flowthru.Core/Data/Catalog/ItemConstraints.cs)) are declared values any binding satisfies: the analyzers judge a step's use of them at build time (FT1102, FT1415), FT3010 judges what they can't see from the declared item alone, and the item still refuses at run time (FT4006). Requirements on storage are opt-ins checked on every `Bind` arm, as [ADR-0020](/src/core/docs/adr/0020-binding-capabilities.md) decided for capabilities: `.Persistent()` requires an `IPersistentMedium`. A ceiling only lowers, so the "raise" a binding had to meet is gone; `CanAppend` and `IsTransactional` have no replacement. FT1416's code fix migrates the old calls.)* *(2026-12-11: amended. The glossary now calls a restriction on use a **constraint**, matching `ItemConstraints`; the decision is unchanged.)*
- **A binding can make its item read-only.** A description reports `BindingTraits.ReadOnlyReason` when writing through it would be wrong: a configuration binding, or an EF Core binding whose `WithQuery(…)` filters the table ([FilteredQuery.cs](/src/extensions/Flowthru.Extensions.EFCore/Data/Storage/EFCore/Internal/FilteredQuery.cs)), since a save would replace rows the filter hides. A step that writes such an item fails hermetic pre-flight with FT3013, and the save refuses at runtime as a backstop.
- **Resource setup stays the host's job.** `EnsureCreated()`, migrations and ephemeral resources (`UseEphemeralDatabase<TContext>()`, `UseEphemeralSchema<TContext>()`) belong in `Program.cs`. `CatalogAbstract.Resource` is removed: a catalog that holds no connections has nothing to own. *(2026-12-11: amended by [ADR-0034](/docs/adr/0034-runs-only-add-clean-drops-what-runs-created.md). The ephemeral resources are removed. A run creates the schemas and tables its items write when they are missing, and `flowthru clean` drops only the namespaces runs created; `EnsureCreated()` and migrations stay the host's job for anything else.)* *(2026-12-11: amended by [ADR-0034](/docs/adr/0034-runs-only-add-clean-drops-what-runs-created.md). `flowthru clean` drops the tables runs created, then the namespaces runs created once they are empty; never with what they hold.)*
- **`flowthru catalog list --env <name>` shows each item's effective binding, never a secret.** *(2026-12-11.)* It lists every registered catalog, state catalogs included, and for each item the selected environment's format and medium, every value after configuration overrides and the data root, the configuration key behind each overridden value, and configured keys the binding ignores. Core builds the listing (`CatalogInspector`, [CatalogListing.cs](/src/core/Flowthru.Core/Data/Catalog/CatalogListing.cs)) and redacts it there, so no consumer of it can print a secret: a value whose key names one (`Password`, `ApiKey`, `SessionToken`, `ConnectionString`, …) or that is shaped like a connection string is withheld whole, and a URI's user information and query are withheld. A bare `Key` (an S3 object key) isn't a secret. The check-timing matrix moved to `flowthru catalog checks`.
- **Outside a host, a catalog is bound by hand.** `catalog.WithBindingContext(…)` gives a catalog its context, and `ItemFactory.Bind(anchor, context)` binds a single standalone anchor, which must be single-environment.

## Public API surface (Flow / Catalog developer)

```csharp
public abstract record Deployment : IClosedEnvironment
{
  private Deployment() { }
  public sealed record Development : Deployment;
  public sealed record Staging : Deployment;
  public sealed record Production : Deployment;
}

public partial class Catalog : CatalogAbstract<Deployment>
{
  public IItem<IEnumerable<CompanySchema>> Companies =>
    Declare(Item.Of<IEnumerable<CompanySchema>>("Companies")
      .ReadOnly()
      .Bind(b => b.Csv().OnLocal(LocalRoot.Data).At("_01_Raw/Datasets/companies.csv")));

  public IItem<IEnumerable<PreprocessedCompanySchema>> PreprocessedCompanies =>
    Declare(Item.Of<IEnumerable<PreprocessedCompanySchema>>("PreprocessedCompanies")
      .Bind((env, b) => env switch
      {
        Development => b.Parquet().OnLocal(LocalRoot.Data).At("_02_Intermediate/Datasets/preprocessed_companies.parquet"),
        Staging or Production => b.Using<SpaceflightsDbContext>().EFCoreQuery(),
      }));
}

// Program.cs
public static Task<int> Main(string[] args) =>
  FlowthruCli.RunStandaloneAsync(args, (services, environment) =>
    services.AddFlowthru(flowthru =>
    {
      flowthru.BindRoot(LocalRoot.Data, Path.Combine(basePath, "Data"));
      flowthru.RegisterCatalog<Catalog>().SelectEnvironment(environment);
    }));
```

Flows and steps are unchanged: they depend on `Catalog` and never see environments.

## Extension surface (Extension developer)

Format and store extensions add members to `BindingBuilder<T>` (or to `ServiceBinding<T, TService>` when a service is needed) that return binding descriptions. A description declares its `ServiceDependency` values, its traits ([0013](/src/core/docs/adr/0013-check-timing.md)), and any resource checks ([0012](/src/core/docs/adr/0012-catalog-items-declare-checks.md)). When it builds its adapter, it receives a `BindingContext` scoped to the item (`BindingContext.ItemLabel`), for errors and validation keys that name the item. The binding-capability work will change how a description declares what it can do (a typed medium, capability interfaces); a later ADR amends this section when that lands. Format constraints stay type constraints: `.Csv()` is only available for `IFlatSchema` rows.

## Core invariant (Core developer)

Evaluating a binding description performs no I/O and resolves no services. Everything that needs either happens after environment selection, for the selected environment only.

## Considered options

- **DI-resolved binding profiles** (one abstract member per item, environments by inheritance). Compile-time completeness through CS0534, but each item is read in three places and every profile restates the item's type. Rejected after the design review.
- **Environment configuration in files (Kedro's `conf/<env>/catalog.yml`).** Ops-friendly, but loses compile-time checking of formats against schemas and of environment coverage. The configuration-override convention keeps the ops knob for values without moving shapes out of code.
- **An `enum` for environments.** C# warns about unnamed enum values (CS8524) unless a `_` arm is present, which defeats exhaustiveness.
- **Waiting for C# unions (.NET 11).** Blocks the feature on a runtime upgrade; the record hierarchy plus analyzer and suppressor gives the same behavior now and migrates mechanically.
- **Inheritance between environments** (`Staging : Production`). Requested by the Kedro reviewer. Rejected: `Staging or Production =>` shares an arm while keeping the "did you decide?" check exhaustiveness exists for.

## Consequences

- **Flow / Catalog developer**: one place per item. Adding an environment touches every item that differs, by design. Ops can repoint locations through configuration without a rebuild. `CatalogAbstract.Resource` and the profile classes are gone.
- **Extension developer**: builders return descriptions; EFCore-style extensions hang off `Using<TService>()`. `VerifyEFCoreConnection` / `VerifyEFCoreConfiguration` ([EFCoreFlowthruBuilderExtensions.cs](/src/extensions/Flowthru.Extensions.EFCore/Hosting/EFCoreFlowthruBuilderExtensions.cs)) give way to resource checks contributed by the binding.
- **Core developer**: binding resolution moves from construction to environment selection. FT0001 widens and gains a sibling suppressor, which lets Core's own closed sums drop their `_ => throw` arms too.

## Amendment (2026-12-11)

[ADR 0020](./0020-binding-capabilities.md) splits a binding description into a format half and a medium half (`IBinding<T, TFormat, TMedium>`), with stores filling both. `AtPath` is local only: a location with a scheme fails pre-flight and points at the medium's own method. Capability opt-ins on the anchor (`.Streamable()`, `.Staged()`, …) constrain every environment's arm at compile time; configuration overrides still change a binding's values, never its type, so they keep its capabilities.

`ItemFactory.Bind(anchor, context)` is retired with the rest of `ItemFactory`. Outside a host, a catalog is still bound by hand with `catalog.WithBindingContext(…)`; there is no standalone item, so an item that lives outside a host lives in a hand-built catalog.

## Amendment (2026-12-11): local bindings name their root

`UseDataRoot(path)` plus a relative `.AtPath("…")` was global data with an indirect link: nothing at the binding said which directory its path was relative to, and with no data root registered a relative path silently resolved against the process's current directory. A binding now names its root, as an S3 binding names its bucket.

- **A root is a typed, named value** ([LocalRoot.cs](/src/core/Flowthru.Core/Data/Catalog/LocalRoot.cs)): `public static readonly LocalRoot Raw = LocalRoot.Named("Raw");`, declared once by the catalog. Core ships one well-known root, `LocalRoot.Data`, which is what the code fixes migrate to.
- **A local binding names its root:** `b.Csv().OnLocal(Roots.Raw).At("companies.csv")`, and `b.Directory(f => …).OnLocal(root).At("dir")` for a directory. Staging items stay on their item's root.
- **The host binds roots:** `flowthru.BindRoot(root, directory)`, or `new BindingContext().WithRoot(root, directory)` for a catalog built outside a host. Configuration sets or overrides a root's directory under `Flowthru:Roots:<Name>`. A root's directory must be absolute. Binding a root twice to another directory throws; binding it again to the same directory is a no-op. An error, not last-wins, because two registrations that disagree are a wiring mistake that last-wins would hide, and configuration is the supported way to move a root per environment.
- **A root a binding names that nothing binds fails pre-flight** (FT3019, `PreFlightError.RootUnbound`), once per root, naming every item on it. Flowthru never falls back to the current directory.
- **`AtPath` keeps only absolute paths**, as the escape hatch for a one-off file. A relative literal is a build error (FT1421); any other relative path, including a relative `Path` override on an `AtPath` item, fails when the item binds (FT3011).
- **Overrides:** a local item's configurable keys are `Root` (the root's name) and `Path`. A `Path` override stays relative to the root; an absolute one on a rooted item fails when the item binds. A `Flowthru:Roots:<Name>` that names no root an item, a state store or `BindRoot` uses fails pre-flight (FT3018) and suggests the closest name, as FT3017 does for `Flowthru:Catalog`, which doesn't judge `Flowthru:Roots`.
- **`UseDataRoot`, its `DataRoot` singleton and `BindingContext(dataRoot: …)` are removed.** FT1422 reports them, and one code fix rewrites FT1421 and FT1422 onto `LocalRoot.Data` (`dotnet format analyzers --diagnostics FT1421 FT1422`).
- **State stores keep their defaults:** the cache manifest and recorded metadata default to `.flowthru/…` on an internal root bound to the process's working directory, and either can be bound on any root (`UseCacheStorage(b => b.Json().OnLocal(root).At(…))`). Whether those defaults should move is a separate decision.
- `flowthru catalog list` shows each local binding's root and the directory it resolved to.

Considered:

- **Fail fast on a relative path with no data root** (keep `UseDataRoot`). Removes the silent current directory, but keeps the indirect link: a binding still doesn't say what it's relative to.
- **The catalog's registration owns its root** (`RegisterCatalog<T>().WithRoot(dir)`). Local to the catalog, but one root per catalog, and an item in a shared catalog still can't say which directory it means.
- **The catalog declares its root** (a `CatalogAbstract` member). Same single-root limit, and the catalog would hold a host's directory.
- **Bindings name their root** (chosen). The link is explicit at the binding, several roots resolve independently, and the shape matches `.OnS3(bucket).At(key)`.

## Amendment (2026-12-11): an override must reach something

"Code fixes the shape; configuration supplies values" left one gap: a binding ignored a key it didn't read, so a mistyped label or key, or a `Path` on an item that lives in S3, left the item where the code put it without a word. Now:

- **A binding declares the keys it reads.** `IBinding<T>.AcceptedKeys` lists every configuration key `WithValues` reads, set or not, a list option once by its bare key. It's abstract on each half (`Medium<TSelf>`, `FileFormat<T, TSelf>`) and on `StoreBinding<T, TSelf>`, so a binding can't omit it, and a file binding accepts its medium's keys and its format's. `IBindingLaws<T>` records every key `WithValues` looks up and fails one that isn't declared.
- **Pre-flight fails an override that reaches nothing** (FT3017, [ConfigurationOverridePreFlight.cs](/src/core/Flowthru.Core/Validation/PreFlight/ConfigurationOverridePreFlight.cs)): a `Flowthru:Catalog:<Label>` section whose label names no item, or a key the item's binding in the selected environment doesn't accept. It reads every item of each registered catalog (the enumeration the duplicate-label check uses), with staging items and Flowthru's state items, so an item no flow uses still counts. Labels and keys compare ignoring case, as .NET configuration does. A key only another environment's binding reads fails: configuration is per host, so a key for another environment belongs in that environment's configuration.
- **The listing and pre-flight agree.** `catalog list`'s `⚠` marks exactly the keys pre-flight fails (`BindingListing.IgnoredConfigurationKeys`, now judged by `AcceptedKeys`), and the labels that name no item.

A new code rather than FT3011: FT3011 says an item can't be bound, and a stray label names no item at all. Rejected: a warning (it would keep the silent failure for anyone not reading logs), and judging keys by the binding's reported `Values` (EF Core reports `FingerprintColumn` but never reads it, and a CSV file that kept its default `NullValues` reports none).

## Amendment (2026-12-12): an extension can refuse a binding with its own error

A binding that can't do what it was declared to do in the selected environment, and whose extension can say why, throws `BindingRefusedException` from `CreateAdapter` with the extension's `IExtensionPreFlightError`. Pre-flight reports that error (`PreFlightError.External`, under the extension's code) instead of FT3011, at the same hermetic depth and for every such item. The first is the EF Core bulk save on a provider that can't run it (FTEF3001). Any other exception from `CreateAdapter` is still FT3011.

## Amendment (2026-12-14): pre-flight evaluates every environment's arm

"Every arm of every environment can be evaluated without DI or I/O" now has code that does it. When an item is declared, its catalog keeps the item's `.Bind`, and pre-flight evaluates every environment's arm as a description: no adapter is built and no service resolved, so an arm whose services the host doesn't register is still judged. Hermetic pre-flight, at every depth and whichever environment is selected, compares the **environment invariants** the arms report ([EnvironmentInvariantPreFlight.cs](/src/core/Flowthru.Core/Validation/PreFlight/EnvironmentInvariantPreFlight.cs)). A binding, or one of its halves, implements `IEnvironmentInvariantBinding` to report facts that must not vary with the environment. Arms that report an invariant of one type must report equal ones, and arms that report none of that type don't take part. The first is the bulk save of an EF Core table or query binding (FTEF3003), because it decides how the item writes and which resource checks its database gets, and an item's checks don't vary per environment. A binding reports an invariant only for a choice it can make: an Npgsql table can't declare a bulk save, so it reports none and an item may pair it with a bulk-saving table in another environment. Arms are compared as declared, before configuration overrides, so an invariant reads only what code fixes.
