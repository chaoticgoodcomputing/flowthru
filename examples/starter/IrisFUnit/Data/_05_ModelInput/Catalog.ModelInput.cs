using Flowthru.Data.Catalog;
using IrisFUnit.Data._05_ModelInput.Schemas;

namespace IrisFUnit.Data;

/// <summary>
/// Model input data layer: Joined feature tables ("master tables").
/// </summary>
public partial class Catalog
{
  public IItem<IEnumerable<FeatureVectorSchema>> TrainX =>
    Declare(
      Item.Of<IEnumerable<FeatureVectorSchema>>("TrainX")
        .Bind(b => b.Json().OnLocal(LocalRoot.Data).At("_05_ModelInput/Datasets/train_x.json"))
    );

  public IItem<IEnumerable<TargetLabelSchema>> TrainY =>
    Declare(
      Item.Of<IEnumerable<TargetLabelSchema>>("TrainY")
        .Bind(b => b.Json().OnLocal(LocalRoot.Data).At("_05_ModelInput/Datasets/train_y.json"))
    );

  public IItem<IEnumerable<FeatureVectorSchema>> TestX =>
    Declare(
      Item.Of<IEnumerable<FeatureVectorSchema>>("TestX")
        .Bind(b => b.Json().OnLocal(LocalRoot.Data).At("_05_ModelInput/Datasets/test_x.json"))
    );

  public IItem<IEnumerable<TargetLabelSchema>> TestY =>
    Declare(
      Item.Of<IEnumerable<TargetLabelSchema>>("TestY")
        .Bind(b => b.Json().OnLocal(LocalRoot.Data).At("_05_ModelInput/Datasets/test_y.json"))
    );
}
