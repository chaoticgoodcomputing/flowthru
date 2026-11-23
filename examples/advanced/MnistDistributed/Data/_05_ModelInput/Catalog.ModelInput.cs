using Flowthru.Data.Catalog;
using Flowthru.Data.Catalog.Configuration;
using MnistDistributed.Data._05_ModelInput.Schemas;

namespace MnistDistributed.Data;

public partial class Catalog
{
  /// <summary>
  /// Training hyperparameters from <c>Flowthru:Flows:Train:TrainingConfig</c>.
  /// Flows into the distributed-training Python step as a JSON singleton.
  /// </summary>
  // Configuration-backed items have no `.Bind(b => …)` form yet, so this one
  // still uses CreateItem and the FromConfiguration builder.
  public IItem<TrainingConfigSchema> TrainingConfig =>
    CreateItem(
      () =>
        Item.Of<TrainingConfigSchema>("TrainingConfig")
          .FromConfiguration(_configuration)
          .AtSection("Flowthru:Flows:Train:TrainingConfig")
          .Build()
    );
}
