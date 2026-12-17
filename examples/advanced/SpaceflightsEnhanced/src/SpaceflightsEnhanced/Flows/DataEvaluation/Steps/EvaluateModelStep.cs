using Flowthru.Step;
using MathNet.Numerics;
using Microsoft.Extensions.Logging;
using SpaceflightsEnhanced.Catalogs._03_Primary.Schemas;
using SpaceflightsEnhanced.Catalogs._04_Models.Schemas;
using SpaceflightsEnhanced.Catalogs._05_ModelOutput.Schemas;
using SpaceflightsEnhanced.Flows.DataScience.Steps;

namespace SpaceflightsEnhanced.Flows.DataEvaluation.Steps;

/// <summary>
/// Evaluates the trained OLS regression model on test data and logs metrics.
/// Uses Math.NET Numerics GoodnessOfFit.CoefficientOfDetermination() matching sklearn's r2_score.
/// </summary>
[FlowthruStep]
public static class EvaluateModelStep
{
  /// <summary>
  /// Creates a transformation function that evaluates a trained model.
  /// </summary>
  /// <param name="logger">Logger for outputting model metrics</param>
  public static Func<
    (
      LinearRegressionModel Regressor,
      IEnumerable<FeatureRow> XTest,
      IEnumerable<TargetValue> YTest
    ),
    Task<(ModelMetrics Metrics, IEnumerable<ModelPredictions> Predictions)>
  > Create(ILogger? logger = null)
  {
    return async (input) =>
    {
      var model = input.Regressor; // Model is singleton, no unwrapping needed
      var xTestData = input.XTest.ToList();
      var yTestData = input.YTest.ToList();

      // Make predictions using the OLS model
      var predictions = model.Predict(xTestData);
      var actualValues = yTestData.Select(t => (double)t.Price).ToArray();

      // The same formula as sklearn's r2_score: 1 - (SS_res / SS_tot). GoodnessOfFit.RSquared is
      // the squared correlation instead, which hides a biased model.
      var r2Score = GoodnessOfFit.CoefficientOfDetermination(predictions, actualValues);

      // Calculate Mean Absolute Error (MAE)
      var mae = predictions.Zip(actualValues, (pred, actual) => Math.Abs(pred - actual)).Average();

      // Calculate Root Mean Squared Error (RMSE)
      var mse = predictions
        .Zip(actualValues, (pred, actual) => Math.Pow(pred - actual, 2))
        .Average();
      var rmse = Math.Sqrt(mse);

      // Calculate Max Error
      var maxError = predictions.Zip(actualValues, (pred, actual) => Math.Abs(pred - actual)).Max();

      var metrics = new ModelMetrics
      {
        R2Score = r2Score,
        MeanAbsoluteError = mae,
        MaxError = maxError,
        RootMeanSquaredError = rmse,
      };

      // Log results
      logger?.LogInformation(
        "Model has a coefficient R² of {R2Score:F3} on test data.",
        metrics.R2Score
      );
      logger?.LogInformation("Mean Absolute Error: {MAE:F2}", metrics.MeanAbsoluteError);
      logger?.LogInformation("Max Error: {MaxError:F2}", metrics.MaxError);
      logger?.LogInformation("Root Mean Squared Error: {RMSE:F2}", metrics.RootMeanSquaredError);

      var predictionsCollection = predictions.Select(
        (pred, index) =>
          new ModelPredictions { Actual = (double)yTestData[index].Price, Predicted = pred }
      );

      return await Task.FromResult((Metrics: metrics, Predictions: predictionsCollection));
    };
  }
}
