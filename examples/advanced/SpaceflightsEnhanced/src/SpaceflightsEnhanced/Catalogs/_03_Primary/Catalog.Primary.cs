using Flowthru.Data.Catalog;
using SpaceflightsEnhanced.Catalogs._03_Primary.Schemas;

namespace SpaceflightsEnhanced.Catalogs;

public partial class Catalog
{
  /// <summary>Model input table in Parquet format.</summary>
  public IItem<IEnumerable<ModelInputSchema>> ModelInputTable =>
    Declare(
      Item.Of<IEnumerable<ModelInputSchema>>("ModelInputTable")
        .Check(condition: r => r.RowCount().MustBeGreaterThan(0), label: "should not be empty")
        .Check(
          condition: r => r.DuplicateValues(m => m.ShuttleId).MustBe(0),
          label: "shuttle ids should be unique"
        )
        .Bind(b => b.Parquet().OnLocal(LocalRoot.Data).At("03_Primary/model_input_table.parquet"))
    );

  /// <summary>Model input table exported as minified JSON.</summary>
  public IItem<IEnumerable<ModelInputSchema>> ModelInputTableJsonMinified =>
    Declare(
      Item.Of<IEnumerable<ModelInputSchema>>("ModelInputTableJsonMinified")
        .Bind(b => b.Json().OnLocal(LocalRoot.Data).At("03_Primary/model_input_table.min.json"))
    );

  /// <summary>Model input table exported as CSV (for debugging).</summary>
  public IItem<IEnumerable<ModelInputSchema>> ModelInputTableCsv =>
    Declare(
      Item.Of<IEnumerable<ModelInputSchema>>("ModelInputTableCsv")
        .Bind(b => b.Csv().OnLocal(LocalRoot.Data).At("03_Primary/model_input_table.csv"))
    );

  /// <summary>Training features (X_train). Stored in memory.</summary>
  public IItem<IEnumerable<FeatureRow>> XTrain =>
    Declare(Item.Of<IEnumerable<FeatureRow>>("XTrain").Bind(b => b.Memory()));

  /// <summary>Testing features (X_test). Stored as Parquet for cross-pipeline usage.</summary>
  public IItem<IEnumerable<FeatureRow>> XTest =>
    Declare(
      Item.Of<IEnumerable<FeatureRow>>("XTest")
        .Check(condition: r => r.RowCount().MustBeGreaterThan(0), label: "should not be empty")
        .Bind(b => b.Parquet().OnLocal(LocalRoot.Data).At("03_Primary/x_test.parquet"))
    );

  /// <summary>Training targets (y_train). Stored in memory.</summary>
  public IItem<IEnumerable<TargetValue>> YTrain =>
    Declare(Item.Of<IEnumerable<TargetValue>>("YTrain").Bind(b => b.Memory()));

  /// <summary>Testing targets (y_test). Stored as Parquet for cross-pipeline usage.</summary>
  public IItem<IEnumerable<TargetValue>> YTest =>
    Declare(
      Item.Of<IEnumerable<TargetValue>>("YTest")
        .Bind(b => b.Parquet().OnLocal(LocalRoot.Data).At("03_Primary/y_test.parquet"))
    );
}
