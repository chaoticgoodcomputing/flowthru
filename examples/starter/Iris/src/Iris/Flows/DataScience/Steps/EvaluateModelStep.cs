using Flowthru.Step;
using Iris.Catalogs._05_ModelInput.Schemas;
using Iris.Catalogs._07_ModelOutput.Schemas;
using Iris.Catalogs._08_Reporting.Schemas;
using Microsoft.Extensions.Logging;

namespace Iris.Flows.DataScience.Steps;

/// <summary>
/// Evaluates model predictions against true labels and computes metrics.
/// </summary>
[FlowthruStep]
public static class EvaluateModelStep
{
  /// <summary>
  /// Creates an evaluation function that compares predictions with actual labels.
  /// </summary>
  /// <returns>
  /// A function that takes predictions and true labels to produce evaluation metrics.
  /// </returns>
  public static Func<
    (IEnumerable<PredictionSchema> Predictions, IEnumerable<TargetLabelSchema> TestY),
    MetricsSchema
  > Create(ILogger logger)
  {
    return (input) =>
    {
      var (predictions, testY) = input;

      var predList = predictions.ToList();
      var yList = testY.ToList();

      // Extract true class indices from one-hot encoded labels
      var trueClasses = yList
        .Select(label =>
        {
          if (label.Setosa == 1.0)
          {
            return 0;
          }

          if (label.Versicolor == 1.0)
          {
            return 1;
          }

          return 2; // virginica
        })
        .ToList();

      // Compare predictions with true labels
      int numCorrect = 0;
      for (int i = 0; i < predList.Count; i++)
      {
        if (predList[i].PredictedClass == trueClasses[i])
        {
          numCorrect++;
        }
      }

      var numTotal = predList.Count;
      var accuracy = (double)numCorrect / numTotal;

      logger.LogInformation(
        "Test-set accuracy: {Accuracy:P2} ({Correct}/{Total})",
        accuracy,
        numCorrect,
        numTotal
      );

      return new MetricsSchema
      {
        Accuracy = accuracy,
        NumCorrect = numCorrect,
        NumTotal = numTotal,
      };
    };
  }
}
