using Flowthru.Data.Catalog;
using SpaceflightsDistributed.DataScience.Flows.DataScience.Steps;

namespace SpaceflightsDistributed.DataScience.Data;

/// <summary>
/// Data catalog for the DataScience pipeline library.
/// Owns the model input splits, trained model, and model output layers,
/// plus configuration-bound option records that flow into steps as
/// ordinary inputs.
/// </summary>
public partial class DataScienceCatalog : CatalogAbstract
{
  /// <summary>Train/test split options sourced from <c>Flowthru:Flows:DataScience:ModelOptions</c>.</summary>
  public IItem<SplitDataStep.ModelOptions> ModelOptions =>
    Declare(
      Item.Of<SplitDataStep.ModelOptions>("ModelOptions")
        .CheckExists()
        .Bind(b => b.FromConfiguration().AtSection("Flowthru:Flows:DataScience:ModelOptions"))
    );
}
