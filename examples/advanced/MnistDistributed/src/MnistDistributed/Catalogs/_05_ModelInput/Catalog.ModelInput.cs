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
        .Check(
          condition: c => c.NumSamples > 0 && c.BatchSize > 0 && c.Epochs > 0,
          label: "samples, batch size and epochs should be positive"
        )
        .Check(
          condition: c => c.LearningRate > 0 && double.IsFinite(c.LearningRate),
          label: "learning rate should be positive"
        )
        .Bind(b => b.FromConfiguration().AtSection("Flowthru:Flows:Train:TrainingConfig"))
    );
}
