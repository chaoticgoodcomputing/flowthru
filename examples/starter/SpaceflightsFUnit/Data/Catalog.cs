using Flowthru.Data.Catalog;
using SpaceflightsFUnit.Flows.DataScience.Steps;
using SpaceflightsFUnit.Flows.Reporting.Steps;

namespace SpaceflightsFUnit.Data;

// PROTOTYPE — see /examples/starter/SpaceflightsFUnit/PROTOTYPE.md. The binding
// code compiles; code that depends on later tickets (item tests, check timings)
// sits behind `#if FLOWTHRU_PROTOTYPE_ILLUSTRATION`, which no build defines.
//
// Each item is declared once, with everything about it in one place: what it
// is (label + type), how it may be used (.Constrain), what it promises
// (.Check), and where it lives (.Bind).
//
// This starter runs in one environment, so it derives from plain
// CatalogAbstract and every item uses the one-argument `.Bind(b => …)`. For
// items that differ per environment (files locally, a database in
// production), see examples/advanced/SpaceflightsHybridCatalog: it adds a
// `Deployment` type and `.Bind((env, b) => env switch { … })`.
//
// Bindings are descriptions, not live adapters, and they resolve their
// dependencies late: relative paths against the data root registered in
// Program.cs, configuration sections against the registered IConfiguration.
// So the Catalog has no constructor dependencies. FUnit replaces an item's
// binding with a fixture and never touches the production one.
//
// An item with no `.Bind` gets an in-memory binding, provided it's only ever
// an intermediate: some step writes it and others read it within the run
// (checked at hermetic pre-flight). Projects that want every binding spelled
// out can turn on strict mode, which makes a missing `.Bind` a build error.

/// <summary>
/// Data catalog for the Spaceflights pipeline: every dataset the flows read and
/// write, with its checks and where it's stored.
/// </summary>
public partial class Catalog : CatalogAbstract
{
  // Configuration is a binding like any other, so options records carry
  // checks and the Catalog takes no IConfiguration.

  /// <summary>Train/test split options.</summary>
  public IItem<SplitDataStep.ModelOptions> ModelOptions =>
    Declare(Item.Of<SplitDataStep.ModelOptions>("ModelOptions")
      .Check(condition: o => o.TestSize is > 0 and < 1, label: "test size should be between 0 and 1")
      .Bind(b => b.FromConfiguration().AtSection("Flowthru:Flows:DataScience:ModelOptions")));

  /// <summary>Confusion-matrix options.</summary>
  public IItem<CreateConfusionMatrixStep.Options> ConfusionMatrixOptions =>
    Declare(Item.Of<CreateConfusionMatrixStep.Options>("ConfusionMatrixOptions")
      .Check(condition: o => o.NumBins >= 2, label: "bin count should be at least 2")
      .Bind(b => b.FromConfiguration().AtSection("Flowthru:Flows:Reporting:ConfusionMatrixOptions")));
}
