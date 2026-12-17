using Flowthru.Data.Catalog;
using IrisFUnit.Catalogs._05_ModelInput.Schemas;

namespace IrisFUnit.Catalogs;

/// <summary>
/// Model input data layer: Joined feature tables ("master tables").
/// </summary>
public partial class Catalog
{
  public IItem<IEnumerable<FeatureVectorSchema>> TrainX =>
    Declare(
      Item.Of<IEnumerable<FeatureVectorSchema>>("TrainX")
        .Bind(b => b.Json().OnLocal(LocalRoot.Data).At("05_ModelInput/train_x.json"))
    );

  public IItem<IEnumerable<TargetLabelSchema>> TrainY =>
    Declare(
      Item.Of<IEnumerable<TargetLabelSchema>>("TrainY")
        .Bind(b => b.Json().OnLocal(LocalRoot.Data).At("05_ModelInput/train_y.json"))
    );

  public IItem<IEnumerable<FeatureVectorSchema>> TestX =>
    Declare(
      Item.Of<IEnumerable<FeatureVectorSchema>>("TestX")
        .Bind(b => b.Json().OnLocal(LocalRoot.Data).At("05_ModelInput/test_x.json"))
    );

  public IItem<IEnumerable<TargetLabelSchema>> TestY =>
    Declare(
      Item.Of<IEnumerable<TargetLabelSchema>>("TestY")
        .Bind(b => b.Json().OnLocal(LocalRoot.Data).At("05_ModelInput/test_y.json"))
    );
}
