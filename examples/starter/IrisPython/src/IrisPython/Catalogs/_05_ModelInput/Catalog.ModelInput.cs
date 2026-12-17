using Flowthru.Data.Catalog;
using IrisPython.Catalogs._05_ModelInput.Schemas;

namespace IrisPython.Catalogs;

/// <summary>
/// Model input data layer: Joined feature tables ("master tables").
/// </summary>
public partial class Catalog
{
  private static bool IsOneHot(TargetLabelSchema y) =>
    new[] { y.IrisSetosa, y.IrisVersicolor, y.IrisVirginica }.Order().SequenceEqual([0, 0, 1]);

  public IItem<IEnumerable<FeatureVectorSchema>> TrainX =>
    Declare(
      Item.Of<IEnumerable<FeatureVectorSchema>>("TrainX")
        .Check(condition: r => r.RowCount().MustBeGreaterThan(0), label: "should not be empty")
        .Bind(b => b.Parquet().OnLocal(LocalRoot.Data).At("05_ModelInput/train_x.parquet"))
    );

  public IItem<IEnumerable<TargetLabelSchema>> TrainY =>
    Declare(
      Item.Of<IEnumerable<TargetLabelSchema>>("TrainY")
        .CheckEach(condition: IsOneHot, label: "each row should mark exactly one species")
        .Bind(b => b.Parquet().OnLocal(LocalRoot.Data).At("05_ModelInput/train_y.parquet"))
    );

  public IItem<IEnumerable<FeatureVectorSchema>> TestX =>
    Declare(
      Item.Of<IEnumerable<FeatureVectorSchema>>("TestX")
        .Check(condition: r => r.RowCount().MustBeGreaterThan(0), label: "should not be empty")
        .Bind(b => b.Parquet().OnLocal(LocalRoot.Data).At("05_ModelInput/test_x.parquet"))
    );

  public IItem<IEnumerable<TargetLabelSchema>> TestY =>
    Declare(
      Item.Of<IEnumerable<TargetLabelSchema>>("TestY")
        .CheckEach(condition: IsOneHot, label: "each row should mark exactly one species")
        .Bind(b => b.Parquet().OnLocal(LocalRoot.Data).At("05_ModelInput/test_y.parquet"))
    );
}
