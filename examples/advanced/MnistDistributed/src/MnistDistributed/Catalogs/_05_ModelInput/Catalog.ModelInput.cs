using Flowthru.Data.Catalog;
using Flowthru.Data.Catalog.Configuration;
using MnistDistributed.Catalogs._05_ModelInput.Schemas;

namespace MnistDistributed.Catalogs;

public partial class Catalog
{
  /// <summary>
  /// Training hyperparameters from <c>Flowthru:Flows:Train:TrainingConfig</c>.
  /// Flows into the distributed-training Python step as a JSON singleton.
  /// </summary>
  public IItem<TrainingConfigSchema> TrainingConfig =>
    Declare(
      Item.Of<TrainingConfigSchema>("TrainingConfig")
        .Bind(b => b.FromConfiguration().AtSection("Flowthru:Flows:Train:TrainingConfig"))
    );
}
