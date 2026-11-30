using Flowthru.Data.Catalog;
using SpaceflightsGQL.Flows.DataScience.Steps;
using SpaceflightsGQL.Flows.Reporting.Steps;
using SpaceflightsGQL.Infra.GqlClient;

namespace SpaceflightsGQL.Data;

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
        .CheckExists()
        .Bind(b => b.FromConfiguration().AtSection("Flowthru:Flows:DataScience:ModelOptions"))
    );

  /// <summary>Confusion-matrix options sourced from <c>Flowthru:Flows:Reporting:ConfusionMatrixOptions</c>.</summary>
  public IItem<CreateConfusionMatrixStep.Options> ConfusionMatrixOptions =>
    Declare(
      Item.Of<CreateConfusionMatrixStep.Options>("ConfusionMatrixOptions")
        .CheckExists()
        .Bind(b =>
          b.FromConfiguration().AtSection("Flowthru:Flows:Reporting:ConfusionMatrixOptions")
        )
    );
}
