using Flowthru.Data.Catalog;
using IrisPython.Data._05_ModelInput.Schemas;

namespace IrisPython.Data;

/// <summary>
/// Model input data layer: Joined feature tables ("master tables").
/// </summary>
public partial class Catalog
{
  public IItem<IEnumerable<FeatureVectorSchema>> TrainX =>
    Declare(
      Item.Of<IEnumerable<FeatureVectorSchema>>("TrainX")
        .Bind(b =>
          b.Parquet().OnLocal(LocalRoot.Data).At("_05_ModelInput/Datasets/train_x.parquet")
        )
    );

  public IItem<IEnumerable<TargetLabelSchema>> TrainY =>
    Declare(
      Item.Of<IEnumerable<TargetLabelSchema>>("TrainY")
        .Bind(b =>
          b.Parquet().OnLocal(LocalRoot.Data).At("_05_ModelInput/Datasets/train_y.parquet")
        )
    );

  public IItem<IEnumerable<FeatureVectorSchema>> TestX =>
    Declare(
      Item.Of<IEnumerable<FeatureVectorSchema>>("TestX")
        .Bind(b => b.Parquet().OnLocal(LocalRoot.Data).At("_05_ModelInput/Datasets/test_x.parquet"))
    );

  public IItem<IEnumerable<TargetLabelSchema>> TestY =>
    Declare(
      Item.Of<IEnumerable<TargetLabelSchema>>("TestY")
        .Bind(b => b.Parquet().OnLocal(LocalRoot.Data).At("_05_ModelInput/Datasets/test_y.parquet"))
    );
}
