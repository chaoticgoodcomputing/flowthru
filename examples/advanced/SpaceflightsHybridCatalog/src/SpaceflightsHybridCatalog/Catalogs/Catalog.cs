using Flowthru.Data.Catalog;
using SpaceflightsHybridCatalog.Flows.DataScience.Steps;
using SpaceflightsHybridCatalog.Flows.Reporting.Steps;

namespace SpaceflightsHybridCatalog.Catalogs;

// This used to be an abstract Catalog with eight abstract items, overridden by a
// DevelopmentCatalog (files) and a ProductionCatalog (EFCore). It's now one
// concrete Catalog. Each item is declared once, with its checks and its binding:
//
//   .Bind(b => …)                         same in every environment
//   .Bind((env, b) => env switch { … })   differs per environment; the switch
//                                         must handle every Deployment case
//
// What a binding arm returns:
//   A description, not a live adapter. `b.Parquet().OnLocal(LocalRoot.Data).At("…")` and
//   `b.Using<SpaceflightsDbContext>().EFCoreTable()` are inspectable data (store kind,
//   location, context type). Only the selected environment's description is
//   turned into an adapter. FUnit item tests replace the binding with a fixture
//   and never touch it.
//
// Where the values come from:
//   Code decides the *shape* (which backend in which environment). Values such
//   as paths resolve from configuration first, falling back to the literal in
//   code:
//
//     Flowthru:Catalog:<Label>:Path    e.g. Flowthru__Catalog__Companies__Path=/mnt/landing/companies.csv
//
//   Local items are on LocalRoot.Data, which Program.cs binds to a directory
//   (and Flowthru:Roots:Data can move).
//   EFCore bindings take their connection from the DbContext registration,
//   which reads ConnectionStrings:Spaceflights. So ops can repoint a dataset or
//   database by changing appsettings or an environment variable, with no
//   rebuild.
//
// An item with no `.Bind(…)` gets an in-memory binding if it's only ever an
// intermediate (checked at hermetic pre-flight). Strict mode makes a missing
// `.Bind` a build error. This example binds every item explicitly.
//
// Flows still depend on `Catalog`. Nothing about them changes.

/// <summary>
/// Data catalog for the hybrid Spaceflights pipeline: file-backed in
/// Development, SQLite-backed in Staging and Production.
/// </summary>
public partial class Catalog : CatalogAbstract<Deployment>
{
  /// <summary>Train/test split options.</summary>
  public IItem<SplitDataStep.ModelOptions> ModelOptions =>
    Declare(
      Item.Of<SplitDataStep.ModelOptions>("ModelOptions")
        .Check(
          condition: o => o.TestSize is > 0 and < 1,
          label: "test size should be between 0 and 1"
        )
        .Bind(b => b.FromConfiguration().AtSection("Flowthru:Flows:DataScience:ModelOptions"))
    );

  /// <summary>Confusion-matrix options.</summary>
  public IItem<CreateConfusionMatrixStep.Options> ConfusionMatrixOptions =>
    Declare(
      Item.Of<CreateConfusionMatrixStep.Options>("ConfusionMatrixOptions")
        .Check(condition: o => o.NumBins >= 2, label: "bin count should be at least 2")
        .Bind(b =>
          b.FromConfiguration().AtSection("Flowthru:Flows:Reporting:ConfusionMatrixOptions")
        )
    );
}
