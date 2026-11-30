using Flowthru.Data.Catalog;
using IrisFUnit.Flows.DataEngineering.Steps;
using IrisFUnit.Flows.DataScience.Steps;

namespace IrisFUnit.Data;

/// <summary>
/// Data catalog for the Iris classification pipeline, providing
/// access to datasets across all data layers plus configuration-bound
/// option records that flow into steps as ordinary inputs.
/// </summary>
public partial class Catalog : CatalogAbstract
{
  /// <summary>Train/test split options sourced from <c>Flowthru:Flows:DataEngineering:SplitOptions</c>.</summary>
  #region docs:item-config
  public IItem<SplitAndEncodeStep.Options> SplitOptions =>
    Declare(
      Item.Of<SplitAndEncodeStep.Options>("SplitOptions")
        .CheckExists()
        .Bind(b => b.FromConfiguration().AtSection("Flowthru:Flows:DataEngineering:SplitOptions"))
    );
  #endregion

  /// <summary>Model training options sourced from <c>Flowthru:Flows:DataScience:TrainModelOptions</c>.</summary>
  public IItem<TrainModelStep.Options> TrainModelOptions =>
    Declare(
      Item.Of<TrainModelStep.Options>("TrainModelOptions")
        .CheckExists()
        .Bind(b => b.FromConfiguration().AtSection("Flowthru:Flows:DataScience:TrainModelOptions"))
    );
}
