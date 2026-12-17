using Flowthru.Data.Catalog;
using SpaceflightsEnhanced.Flows.DataEvaluation.Steps;
using SpaceflightsEnhanced.Flows.DataScience.Steps;

namespace SpaceflightsEnhanced.Catalogs;

/// <summary>
/// Data catalog for the Spaceflights project, providing compile-time type-safe access to datasets
/// plus configuration-bound option records that flow into steps as ordinary inputs.
/// </summary>
/// <remarks>
/// <para>
/// This catalog follows Kedro's layered data engineering convention with numbered prefixes:
/// </para>
/// <list type="bullet">
/// <item>_01_Raw: Immutable source data from external sources</item>
/// <item>_02_Intermediate: Preprocessed/cleaned data</item>
/// <item>_03_Primary: Model input tables (training data)</item>
/// <item>_04_Models: Trained ML models</item>
/// <item>_05_ModelOutput: Model predictions and evaluation metrics</item>
/// <item>_06_Reporting: Visualizations and reports</item>
/// <item>_99_Reference: Reference data for validation</item>
/// </list>
/// </remarks>
public partial class Catalog : CatalogAbstract
{
  /// <summary>Train/test split options sourced from <c>Flowthru:Flows:DataScience:ModelParams</c>.</summary>
  public IItem<CreateTestTrainSplitStep.TestTrainSplitParams> ModelParams =>
    Declare(
      Item.Of<CreateTestTrainSplitStep.TestTrainSplitParams>("ModelParams")
        .Check(
          condition: o => o.TestSize is > 0 and < 1,
          label: "test size should be between 0 and 1"
        )
        .Bind(b => b.FromConfiguration().AtSection("Flowthru:Flows:DataScience:ModelParams"))
    );

  /// <summary>Cross-validation options sourced from <c>Flowthru:Flows:DataEvaluation:CrossValidationParams</c>.</summary>
  public IItem<CrossValidateModelStep.Params> CrossValidationParams =>
    Declare(
      Item.Of<CrossValidateModelStep.Params>("CrossValidationParams")
        .Check(condition: p => p.NumFolds >= 2, label: "fold count should be at least 2")
        .Check(
          condition: p => p.MlNetIterations >= 1,
          label: "iteration count should be at least 1"
        )
        .Bind(b =>
          b.FromConfiguration().AtSection("Flowthru:Flows:DataEvaluation:CrossValidationParams")
        )
    );
}
