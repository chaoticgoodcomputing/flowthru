using Flowthru.Flow;
using Microsoft.Extensions.Logging;
using SpaceflightsFUnit.Catalogs;
using SpaceflightsFUnit.Catalogs._03_Primary.Schemas;
using SpaceflightsFUnit.Catalogs._05_ModelInput.Schemas;
using SpaceflightsFUnit.Catalogs._06_Models.Schemas;
using SpaceflightsFUnit.Catalogs._07_ModelOutput.Schemas;
using SpaceflightsFUnit.Flows.DataScience.Steps;

namespace SpaceflightsFUnit.Flows.DataScience;

/// <summary>
/// Creates the data science pipeline that trains and evaluates a price prediction model.
/// </summary>
public static class DataScienceFlow
{
  public static BuiltFlow Create(Catalog catalog, ILogger logger)
  {
    return FlowBuilder.CreateFlow(
      "DataScience",
      pipeline =>
      {
        pipeline.AddStep<
          IEnumerable<ModelInputTableSchema>,
          SplitDataStep.ModelOptions,
          IEnumerable<TrainingData>,
          IEnumerable<TestData>
        >(
          label: "SplitData",
          transform: SplitDataStep.Create(logger),
          inputs: (catalog.ModelInputTable, catalog.ModelOptions),
          outputs: (catalog.TrainSplit, catalog.TestSplit)
        );

        pipeline.AddStep<IEnumerable<TrainingData>, LinearRegressionModel>(
          label: "TrainModel",
          transform: TrainModelStep.Create(logger),
          inputs: catalog.TrainSplit,
          outputs: catalog.Regressor
        );

        pipeline.AddStep<
          LinearRegressionModel,
          IEnumerable<TestData>,
          ModelMetrics,
          IEnumerable<ModelPredictions>
        >(
          label: "EvaluateModel",
          transform: EvaluateModelStep.Create(logger),
          inputs: (catalog.Regressor, catalog.TestSplit),
          outputs: (catalog.ModelMetrics, catalog.ModelPredictions)
        );
      }
    );
  }
}
