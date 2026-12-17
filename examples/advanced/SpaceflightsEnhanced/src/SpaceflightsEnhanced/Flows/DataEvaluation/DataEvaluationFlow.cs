using Flowthru.Flow;
using SpaceflightsEnhanced.Catalogs;
using SpaceflightsEnhanced.Catalogs._03_Primary.Schemas;
using SpaceflightsEnhanced.Catalogs._04_Models.Schemas;
using SpaceflightsEnhanced.Catalogs._05_ModelOutput.Schemas;
using SpaceflightsEnhanced.Catalogs._06_Reporting.Schemas;
using SpaceflightsEnhanced.Flows.DataEvaluation.Steps;

namespace SpaceflightsEnhanced.Flows.DataEvaluation;

/// <summary>
/// Data evaluation pipeline that evaluates the trained OLS model and runs cross-validation.
/// </summary>
public static class DataEvaluationFlow
{
  public static BuiltFlow Create(Catalog catalog)
  {
    return FlowBuilder.CreateFlow(
      "DataEvaluation",
      pipeline =>
      {
        pipeline.AddStep<
          LinearRegressionModel,
          IEnumerable<FeatureRow>,
          IEnumerable<TargetValue>,
          ModelMetrics,
          IEnumerable<ModelPredictions>
        >(
          label: "EvaluateOLSModel",
          transform: EvaluateModelStep.Create(),
          inputs: (catalog.Regressor, catalog.XTest, catalog.YTest),
          outputs: (catalog.ModelMetrics, catalog.ModelPredictions)
        );

        pipeline.AddStep<
          IEnumerable<ModelInputSchema>,
          CrossValidateModelStep.Params,
          CrossValidationResults
        >(
          label: "PerformCrossValidatedOLSRegressionTest",
          transform: CrossValidateModelStep.Create(),
          inputs: (catalog.ModelInputTable, catalog.CrossValidationParams),
          outputs: catalog.CrossValidationResults
        );
      }
    );
  }
}
