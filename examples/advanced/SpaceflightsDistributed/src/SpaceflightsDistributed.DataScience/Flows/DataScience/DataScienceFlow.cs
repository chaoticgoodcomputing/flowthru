using Flowthru.Flow;
using SpaceflightsDistributed.DataProcessing.Catalogs;
using SpaceflightsDistributed.DataProcessing.Catalogs._03_Primary.Schemas;
using SpaceflightsDistributed.DataScience.Catalogs;
using SpaceflightsDistributed.DataScience.Catalogs._05_ModelInput.Schemas;
using SpaceflightsDistributed.DataScience.Catalogs._06_Models.Schemas;
using SpaceflightsDistributed.DataScience.Catalogs._07_ModelOutput.Schemas;
using SpaceflightsDistributed.DataScience.Flows.DataScience.Steps;

namespace SpaceflightsDistributed.DataScience.Flows.DataScience;

/// <summary>
/// Trains and evaluates a price prediction model using processed shuttle data.
/// </summary>
public static class DataScienceFlow
{
  public static BuiltFlow Create(DataProcessingCatalog dp, DataScienceCatalog ds)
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
          transform: SplitDataStep.Create(),
          inputs: (dp.ModelInputTable, ds.ModelOptions),
          outputs: (ds.TrainSplit, ds.TestSplit)
        );

        pipeline.AddStep<IEnumerable<TrainingData>, LinearRegressionModel>(
          label: "TrainModel",
          transform: TrainModelStep.Create(),
          inputs: ds.TrainSplit,
          outputs: ds.Regressor
        );

        pipeline.AddStep<
          LinearRegressionModel,
          IEnumerable<TestData>,
          ModelMetrics,
          IEnumerable<ModelPredictions>
        >(
          label: "EvaluateModel",
          transform: EvaluateModelStep.Create(),
          inputs: (ds.Regressor, ds.TestSplit),
          outputs: (ds.ModelMetrics, ds.ModelPredictions)
        );
      }
    );
  }
}
