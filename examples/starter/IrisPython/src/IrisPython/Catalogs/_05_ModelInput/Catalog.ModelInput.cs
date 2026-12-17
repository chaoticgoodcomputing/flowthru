using Flowthru.Data.Catalog;
using IrisPython.Catalogs._05_ModelInput.Schemas;

namespace IrisPython.Catalogs;

/// <summary>
/// Model input data layer: Joined feature tables ("master tables").
/// </summary>
public partial class Catalog
{
  public IItem<IEnumerable<FeatureVectorSchema>> TrainX =>
    Declare(
      Item.Of<IEnumerable<FeatureVectorSchema>>("TrainX")
        .Bind(b => b.Parquet().OnLocal(LocalRoot.Data).At("05_ModelInput/train_x.parquet"))
    );

  public IItem<IEnumerable<TargetLabelSchema>> TrainY =>
    Declare(
      Item.Of<IEnumerable<TargetLabelSchema>>("TrainY")
        .Bind(b => b.Parquet().OnLocal(LocalRoot.Data).At("05_ModelInput/train_y.parquet"))
    );

  public IItem<IEnumerable<FeatureVectorSchema>> TestX =>
    Declare(
      Item.Of<IEnumerable<FeatureVectorSchema>>("TestX")
        .Bind(b => b.Parquet().OnLocal(LocalRoot.Data).At("05_ModelInput/test_x.parquet"))
    );

  public IItem<IEnumerable<TargetLabelSchema>> TestY =>
    Declare(
      Item.Of<IEnumerable<TargetLabelSchema>>("TestY")
        .Bind(b => b.Parquet().OnLocal(LocalRoot.Data).At("05_ModelInput/test_y.parquet"))
    );
}
