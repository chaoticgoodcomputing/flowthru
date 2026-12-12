---
status: accepted
contexts:
  - /src/core
exemplars:
  - /src/core/Flowthru.Core/Data/Catalog/ItemAnchor.cs
  - /src/core/Flowthru.Core.SourceGenerators/Algebra/ExhaustiveClosedSumSuppressor.cs
  - /src/core/Flowthru.Core/Validation/PreFlight/ReadOnlyBindingPreFlight.cs
  - /src/core/Flowthru.Core/Data/Catalog/CatalogListing.cs
  - /src/core/Flowthru.Core/Validation/PreFlight/ConfigurationOverridePreFlight.cs
  - /examples/advanced/SpaceflightsHybridCatalog/Data/_02_Intermediate/Catalog.Intermediate.cs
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
- **Code fixes the shape; configuration supplies values.** Code decides which backend each environment uses. Values resolve from `IConfiguration` first, keyed by label (`Flowthru:Catalog:<Label>:<Key>`), falling back to the literal in code. A list-valued option is a .NET configuration array (`…:NullValues:0`, `…:NullValues:1`), and a configured list replaces the code's list whole. A single value (`…:NullValues = "NA"`) is a one-element list, and configuration can't express an empty one. Connection strings come from the host's configuration. Secrets come from `IConfiguration` providers; Flowthru adds no credentials concept. Relative paths resolve against a data root registered with `UseDataRoot(…)`. An analyzer (FT1406) requires labels to be valid configuration keys. FUnit ignores overrides.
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
      .Bind(b => b.Csv().AtPath("_01_Raw/Datasets/companies.csv")));

  public IItem<IEnumerable<PreprocessedCompanySchema>> PreprocessedCompanies =>
    Declare(Item.Of<IEnumerable<PreprocessedCompanySchema>>("PreprocessedCompanies")
      .Bind((env, b) => env switch
      {
        Development => b.Parquet().AtPath("_02_Intermediate/Datasets/preprocessed_companies.parquet"),
        Staging or Production => b.Using<SpaceflightsDbContext>().EFCoreQuery(),
      }));
}

// Program.cs
public static Task<int> Main(string[] args) =>
  FlowthruCli.RunStandaloneAsync(args, (services, environment) =>
    services.AddFlowthru(flowthru =>
    {
      flowthru.UseDataRoot(Path.Combine(basePath, "Data"));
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

## Amendment (2026-12-11): an override must reach something

"Code fixes the shape; configuration supplies values" left one gap: a binding ignored a key it didn't read, so a mistyped label or key, or a `Path` on an item that lives in S3, left the item where the code put it without a word. Now:

- **A binding declares the keys it reads.** `IBinding<T>.AcceptedKeys` lists every configuration key `WithValues` reads, set or not, a list option once by its bare key. It's abstract on each half (`Medium<TSelf>`, `FileFormat<T, TSelf>`) and on `StoreBinding<T, TSelf>`, so a binding can't omit it, and a file binding accepts its medium's keys and its format's. `IBindingLaws<T>` records every key `WithValues` looks up and fails one that isn't declared.
- **Pre-flight fails an override that reaches nothing** (FT3017, [ConfigurationOverridePreFlight.cs](/src/core/Flowthru.Core/Validation/PreFlight/ConfigurationOverridePreFlight.cs)): a `Flowthru:Catalog:<Label>` section whose label names no item, or a key the item's binding in the selected environment doesn't accept. It reads every item of each registered catalog (the enumeration the duplicate-label check uses), with staging items and Flowthru's state items, so an item no flow uses still counts. Labels and keys compare ignoring case, as .NET configuration does. A key only another environment's binding reads fails: configuration is per host, so a key for another environment belongs in that environment's configuration.
- **The listing and pre-flight agree.** `catalog list`'s `⚠` marks exactly the keys pre-flight fails (`BindingListing.IgnoredConfigurationKeys`, now judged by `AcceptedKeys`), and the labels that name no item.

A new code rather than FT3011: FT3011 says an item can't be bound, and a stray label names no item at all. Rejected: a warning (it would keep the silent failure for anyone not reading logs), and judging keys by the binding's reported `Values` (EF Core reports `FingerprintColumn` but never reads it, and a CSV file that kept its default `NullValues` reports none).
