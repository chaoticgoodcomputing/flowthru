using Flowthru.Data.Catalog;
using SpaceflightsGQL.Flows.DataScience.Steps;
using SpaceflightsGQL.Flows.Reporting.Steps;
using SpaceflightsGQL.Infra.GqlClient;

namespace SpaceflightsGQL.Catalogs;

/// <summary>
/// Data catalog for the Spaceflights GQL pipeline, providing access to datasets across all data layers
/// plus configuration-bound option records that flow into steps as ordinary inputs.
/// </summary>
public partial class Catalog : CatalogAbstract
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
