---
status: proposed
contexts:
  - /src/core
exemplars: []
---

# Catalog items are bound in place, per environment, through inspectable binding descriptions

Today an item's identity and its storage are one expression: `Item.Of<T>("Companies").Csv().AtPath(…)` ([ItemAnchor.cs](/src/core/Flowthru.Core/Data/Catalog/ItemAnchor.cs), [CatalogAbstract.cs](/src/core/Flowthru.Core/Data/Catalog/CatalogAbstract.cs)). That works for one environment and fails at two. The SpaceflightsHybridCatalog example needed an abstract `Catalog`, a `DevelopmentCatalog` and a `ProductionCatalog`, with eight items written twice and the constructor plumbing (base path, `IConfiguration`, `DbContextFactory`) repeated in each subclass. EFCore builders validate their dependencies eagerly, so a binding can't be swapped after construction either. A test can't put a CSV fixture under an item whose production binding is a database table without running the production binding's code first.

A first prototype moved bindings into DI-resolved **profile** classes, one abstract member per item. A design review with Kedro and ODCS practitioners rejected that: an item had to be read in three files, and "where does this item live in production?" could only be answered by running code. This ADR replaces both the current coupling and the profile design.

## Decided

- **An item declares its binding in place.** `.Bind(…)` is part of the item's builder chain, alongside its constraints and checks ([0012](/src/core/docs/adr/0012-catalog-items-declare-checks.md)). Single-environment catalogs derive from `CatalogAbstract` and use `.Bind(b => …)`. `Declare(…)` takes the finished item; `Catalog` has no constructor arguments.
- **Environments are a closed set, declared once.** A multi-environment catalog derives from `CatalogAbstract<TEnv>` and items that differ use `.Bind((env, b) => env switch { … })`. On net10, `TEnv` is an abstract record with a private constructor and nested sealed cases. Partials that switch over it add `using static …Deployment;` so arms read `Development =>`. Items that don't differ keep the one-argument `Bind`. Adding an environment is one new case; every switch that doesn't handle it fails the build.
- **Exhaustiveness is enforced at build time.** C# reports CS8509 on every switch over an abstract record, even a complete one, because it can't know the hierarchy is closed. That is why Core's own closed sums end with `_ => throw …`, and with that arm a forgotten case is silent. So:
  - FT0001 ([ClosedSumExhaustivenessAnalyzer.cs](/src/core/Flowthru.Core.SourceGenerators/Algebra/ClosedSumExhaustivenessAnalyzer.cs)) is widened to recognize user environment types and reports a missing case as an error, with or without a `_` arm;
  - a new `DiagnosticSuppressor` removes CS8509 from switches over a closed sum that handle every case.

  Both were verified in a compile spike against the repo's pinned Roslyn. Users write no `_` arm and get the behavior C# unions will give. When the repo moves to .NET 11, `TEnv` becomes `union Deployment(Development, Staging, Production)` and both analyzers retire for it.
- **Binding arms return descriptions, not adapters.** `b.Parquet().AtPath("…")` and `b.Using<SpaceflightsDbContext>().EFCoreQuery()` are inspectable data: store kind, location, context type. Only the selected environment's description becomes a live adapter. So every arm of every environment can be evaluated without DI or I/O, which is what lets pre-flight, `flowthru catalog list --env <name>` and metadata export show where each item lives in each environment.
- **Environment cases carry no dependencies.** Services are named in the description and resolved from DI only for the selected environment. The context type is carried by a Core-defined, service-agnostic step, `b.Using<TService>()`, because a C# 14 extension-block member called with explicit type arguments must also be given the block's type parameters: `b.EFCoreQuery<SpaceflightsDbContext>()` can't infer the row type.
- **Code fixes the shape; configuration supplies values.** Code decides which backend each environment uses. Values resolve from `IConfiguration` first, keyed by label (`Flowthru:Catalog:<Label>:<Key>`), falling back to the literal in code. Connection strings come from the host's configuration. Secrets come from `IConfiguration` providers; Flowthru adds no credentials concept. Relative paths resolve against a data root registered with `UseDataRoot(…)`. An analyzer requires labels to be valid configuration keys. FUnit ignores overrides.
- **An item with no `.Bind` gets an in-memory binding,** provided it's only an intermediate: written and read within the run, verified at hermetic pre-flight. A strict mode makes a missing `.Bind` a build error.
- **One anchor type keeps the environment through the chain.** `ItemAnchor<T, TEnv>`; the static `Item.Of<T>` gives `TEnv = SingleEnvironment`, and inside a `CatalogAbstract<TEnv>` a protected static `Item` property shadows it. With separate environment-aware and unaware anchors, a check followed by a two-argument `Bind` lost the environment (found in the spike). A two-argument `Bind` on a single-environment catalog is hidden from IntelliSense.
- **The environment resolves from** `--env`, then `DOTNET_ENVIRONMENT`, then `ASPNETCORE_ENVIRONMENT` (hosts embedding Flowthru in ASP.NET Core), then `Development`. The case type's name is the environment name; a name that matches no case fails hermetic pre-flight.
- **`.Constrain` is a requirement on the binding,** checked at hermetic pre-flight against the selected environment's description. This replaces the construction-time ratchet in [ConstrainedStorageAdapter.cs](/src/core/Flowthru.Core/Data/Storage/ConstrainedStorageAdapter.cs).
- **Resource setup stays the host's job.** `EnsureCreated()` and migrations belong in `Program.cs`. `CatalogAbstract.Resource` is removed: a catalog that holds no connections has nothing to own.

## Public API surface (Flow / Catalog developer)

```csharp
public abstract record Deployment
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
      .Constrain(t => t with { CanWrite = false })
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
var environment = FlowthruEnvironment.Resolve(args);
flowthru.UseDataRoot(Path.Combine(basePath, "Data"));
flowthru.RegisterCatalog<Catalog>().SelectEnvironment(environment);
```

Flows and steps are unchanged: they depend on `Catalog` and never see environments.

## Extension surface (Extension developer)

Format and store extensions add members to `BindingBuilder<T>` (or to `ServiceBinding<T, TService>` when a service is needed) that return binding descriptions. A description declares its `ServiceDependency` values, its traits ([0013](/src/core/docs/adr/0013-check-timing.md)), and any resource checks ([0012](/src/core/docs/adr/0012-catalog-items-declare-checks.md)). Format constraints stay type constraints: `.Csv()` is only available for `IFlatSchema` rows.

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
- **Core developer**: binding resolution moves from construction to environment selection. FT0001 widens and gains a sibling suppressor, which can also remove the `_ => throw` arms from Core's own closed sums.

## Anchor code

To be changed by the implementation:

- [src/core/Flowthru.Core/Data/Catalog/ItemAnchor.cs](/src/core/Flowthru.Core/Data/Catalog/ItemAnchor.cs) — becomes `ItemAnchor<T, TEnv>` with `Bind`
- [src/core/Flowthru.Core/Data/Catalog/CatalogAbstract.cs](/src/core/Flowthru.Core/Data/Catalog/CatalogAbstract.cs) — `Declare`, `CatalogAbstract<TEnv>`, removal of `Resource`
- [src/core/Flowthru.Core/Data/Storage/ConstrainedStorageAdapter.cs](/src/core/Flowthru.Core/Data/Storage/ConstrainedStorageAdapter.cs) — replaced by a hermetic constraint check
- [src/core/Flowthru.Core.SourceGenerators/Algebra/ClosedSumExhaustivenessAnalyzer.cs](/src/core/Flowthru.Core.SourceGenerators/Algebra/ClosedSumExhaustivenessAnalyzer.cs) — widened; gains a CS8509 suppressor
- [src/extensions/Flowthru.Extensions.EFCore/Hosting/EFCoreFlowthruBuilderExtensions.cs](/src/extensions/Flowthru.Extensions.EFCore/Hosting/EFCoreFlowthruBuilderExtensions.cs) — verification hooks become binding-contributed resource checks
