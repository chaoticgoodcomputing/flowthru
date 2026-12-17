using Flowthru.Data.Catalog;
using SpaceflightsStagingSchema.Flows.DataScience.Steps;
using SpaceflightsStagingSchema.Flows.Reporting.Steps;

namespace SpaceflightsStagingSchema.Catalogs;

/// <summary>
/// Catalog of the production tables in PostgreSQL's <c>public</c> schema.
/// A run creates a missing table before it writes it, and records it as
/// Flowthru's, so <c>flowthru clean</c> may drop it; it never drops or
/// empties one beyond what its items' writes do. A table that existed before
/// the run is never Flowthru's, and neither is <c>public</c> itself.
///
/// Also exposes the DataScience/Reporting option records bound from
/// configuration so steps can pull them as ordinary fingerprintable inputs.
/// </summary>
/// <remarks>
/// <para>
/// All items declare <see cref="Flowthru.Data.Storage.EFCore.DbScope.Explicit(string)"/>
/// with <see cref="LandingCatalog.SharedScope"/>, so a step that returns a
/// query over one table writes another server-side. A staged item's staging
/// table lives in <c>public_staging</c>, in the same database, so Flowthru
/// publishes it with one server-side <c>INSERT … SELECT</c>.
/// </para>
/// <para>
/// DataScience and Reporting read from this catalog and write back to it.
/// Reporting reads from <see cref="Shuttles"/> and
/// <see cref="ModelPredictions"/> only — never landing or staging, never the model
/// input view.
/// </para>
/// </remarks>
public partial class ProductionCatalog : CatalogAbstract
{
  /// <summary>Train/test split options sourced from <c>Flowthru:Flows:DataScience:ModelOptions</c>.</summary>
  public IItem<SplitDataStep.ModelOptions> ModelOptions =>
    Declare(
      Item.Of<SplitDataStep.ModelOptions>("ModelOptions")
        .Check(
          condition: o => o.TestSize is > 0 and < 1,
          label: "test size should be between 0 and 1"
        )
        .Bind(b => b.FromConfiguration().AtSection("Flowthru:Flows:DataScience:ModelOptions"))
    );

  /// <summary>Confusion-matrix options sourced from <c>Flowthru:Flows:Reporting:ConfusionMatrixOptions</c>.</summary>
  public IItem<CreateConfusionMatrixStep.Options> ConfusionMatrixOptions =>
    Declare(
      Item.Of<CreateConfusionMatrixStep.Options>("ConfusionMatrixOptions")
        .Check(condition: o => o.NumBins >= 2, label: "bin count should be at least 2")
        .Bind(b =>
          b.FromConfiguration().AtSection("Flowthru:Flows:Reporting:ConfusionMatrixOptions")
        )
    );
}
