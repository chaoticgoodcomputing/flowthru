using Flowthru.Data.Catalog;
using SpaceflightsEnhanced.Data._03_Primary.Schemas;

namespace SpaceflightsEnhanced.Data;

public partial class Catalog
{
  /// <summary>Model input table in Parquet format.</summary>
  public IItem<IEnumerable<ModelInputSchema>> ModelInputTable =>
    Declare(
      Item.Of<IEnumerable<ModelInputSchema>>("ModelInputTable")
        .Bind(b =>
          b.Parquet().OnLocal(LocalRoot.Data).At("_03_Primary/Datasets/model_input_table.parquet")
        )
    );

  /// <summary>Model input table exported as minified JSON.</summary>
  public IItem<IEnumerable<ModelInputSchema>> ModelInputTableJsonMinified =>
    Declare(
      Item.Of<IEnumerable<ModelInputSchema>>("ModelInputTableJsonMinified")
        .Bind(b =>
          b.Json().OnLocal(LocalRoot.Data).At("_03_Primary/Datasets/model_input_table.min.json")
        )
    );

  /// <summary>Model input table exported as CSV (for debugging).</summary>
  public IItem<IEnumerable<ModelInputSchema>> ModelInputTableCsv =>
    Declare(
      Item.Of<IEnumerable<ModelInputSchema>>("ModelInputTableCsv")
        .Bind(b => b.Csv().OnLocal(LocalRoot.Data).At("_03_Primary/Datasets/model_input_table.csv"))
    );

  /// <summary>Training features (X_train). Stored in memory.</summary>
  public IItem<IEnumerable<FeatureRow>> XTrain =>
    Declare(Item.Of<IEnumerable<FeatureRow>>("XTrain").Bind(b => b.Memory()));

  /// <summary>Testing features (X_test). Stored as Parquet for cross-pipeline usage.</summary>
  public IItem<IEnumerable<FeatureRow>> XTest =>
    Declare(
      Item.Of<IEnumerable<FeatureRow>>("XTest")
        .Bind(b => b.Parquet().OnLocal(LocalRoot.Data).At("_03_Primary/Datasets/x_test.parquet"))
    );

  /// <summary>Training targets (y_train). Stored in memory.</summary>
  public IItem<IEnumerable<TargetValue>> YTrain =>
    Declare(Item.Of<IEnumerable<TargetValue>>("YTrain").Bind(b => b.Memory()));

  /// <summary>Testing targets (y_test). Stored as Parquet for cross-pipeline usage.</summary>
  public IItem<IEnumerable<TargetValue>> YTest =>
    Declare(
      Item.Of<IEnumerable<TargetValue>>("YTest")
        .Bind(b => b.Parquet().OnLocal(LocalRoot.Data).At("_03_Primary/Datasets/y_test.parquet"))
    );
}
