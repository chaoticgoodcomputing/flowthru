using System.ComponentModel.DataAnnotations;
using Flowthru.Step;
using Microsoft.ML;
using SpaceflightsEnhanced.Catalogs._03_Primary.Schemas;
using SpaceflightsEnhanced.Catalogs._06_Reporting.Schemas;

namespace SpaceflightsEnhanced.Flows.DataEvaluation.Steps;

/// <summary>
/// Performs k-fold cross-validation to generate R² distribution.
/// Helps understand model stability and variance across different train/test splits.
/// </summary>
[FlowthruStep]
public static class CrossValidateModelStep
{
  /// <summary>
  /// Parameters for cross-validation analysis
  /// </summary>
  public record Params
  {
    /// <summary>
    /// Number of folds for k-fold cross-validation
    /// </summary>
    [Range(2, 100, ErrorMessage = "NumFolds must be between 2 and 100")]
    public int NumFolds { get; init; }

    /// <summary>
    /// Base random seed for reproducibility
    /// </summary>
    [Range(0, int.MaxValue, ErrorMessage = "BaseSeed must be a non-negative integer")]
    public int BaseSeed { get; init; }

    /// <summary>
    /// Kedro's reference R² score for comparison.
    ///
    /// As an additional clarification, this metric is NOT meant to determine if our pipeline "beats"
    /// Kedro's implementation. Rather, it serves as a benchmark to ensure our implementation is
    /// comfortably close to Kedro's original spaceflights example, indicating that our data processing
    /// and modeling steps are correctly aligned.
    /// </summary>
    [Range(0.0f, 1.0f, ErrorMessage = "KedroReferenceR2Score must be between 0.0 and 1.0")]
    public float KedroReferenceR2Score { get; init; }

    /// <summary>
    /// Number of iterations for the ML.NET online gradient descent regression trainer.
    /// Defaults to 1000; can be overridden via appsettings.
    /// </summary>
    [Range(1, int.MaxValue, ErrorMessage = "MlNetIterations must be a positive integer")]
    public int MlNetIterations { get; init; } = 1000;
  }

  public static Func<
    (IEnumerable<ModelInputSchema> Data, Params Options),
    Task<CrossValidationResults>
  > Create() =>
    async input =>
    {
      var (rawInput, config) = input;
      var data = rawInput.ToList();

      // Convert to feature rows
      var featureRows = data.Select(row => new FeatureRow
        {
          Engines = (float)row.Engines,
          PassengerCapacity = (float)row.PassengerCapacity,
          Crew = (float)row.Crew,
          DCheckComplete = row.DCheckComplete,
          IataApproved = row.IataApproved,
          CompanyRating = (float)row.CompanyRating,
          ReviewScoresRating = (float)row.ReviewScoresRating,
          Price = (float)row.Price,
        })
        .ToList();

      var mlContext = new MLContext(seed: config.BaseSeed);
      var allData = mlContext.Data.LoadFromEnumerable(featureRows);

      // Define the ML pipeline (same as TrainModelStep)
      var pipeline = mlContext
        .Transforms.CopyColumns(
          outputColumnName: "Label",
          inputColumnName: nameof(FeatureRow.Price)
        )
        .Append(
          mlContext.Transforms.Categorical.OneHotEncoding(
            outputColumnName: "DCheckCompleteEncoded",
            inputColumnName: nameof(FeatureRow.DCheckComplete)
          )
        )
        .Append(
          mlContext.Transforms.Categorical.OneHotEncoding(
            outputColumnName: "IataApprovedEncoded",
            inputColumnName: nameof(FeatureRow.IataApproved)
          )
        )
        .Append(
          mlContext.Transforms.Concatenate(
            "Features",
            nameof(FeatureRow.Engines),
            nameof(FeatureRow.PassengerCapacity),
            nameof(FeatureRow.Crew),
            "DCheckCompleteEncoded",
            "IataApprovedEncoded",
            nameof(FeatureRow.CompanyRating),
            nameof(FeatureRow.ReviewScoresRating)
          )
        )
        .Append(mlContext.Transforms.NormalizeMinMax("Features"))
        .Append(
          mlContext.Regression.Trainers.OnlineGradientDescent(
            labelColumnName: "Label",
            featureColumnName: "Features",
            numberOfIterations: config.MlNetIterations
          )
        );

      // Perform cross-validation
      var cvResults = mlContext.Regression.CrossValidate(
        allData,
        pipeline,
        numberOfFolds: config.NumFolds,
        labelColumnName: "Label"
      );

      // Extract metrics from each fold
      var foldMetrics = cvResults
        .Select(
          (result, index) =>
            new FoldMetric
            {
              FoldNumber = index + 1,
              R2Score = result.Metrics.RSquared,
              MeanAbsoluteError = result.Metrics.MeanAbsoluteError,
              RootMeanSquaredError = result.Metrics.RootMeanSquaredError,
              LossFunctionValue = result.Metrics.LossFunction,
            }
        )
        .ToList();

      // Calculate statistics
      var r2Scores = foldMetrics.Select(f => f.R2Score).ToList();
      var meanR2 = r2Scores.Average();
      var stdDevR2 = Math.Sqrt(r2Scores.Select(x => Math.Pow(x - meanR2, 2)).Average());
      var minR2 = r2Scores.Min();
      var maxR2 = r2Scores.Max();

      foreach (var fold in foldMetrics)
      {
        _ = fold; // suppress unused warning if needed
      }

      var results = new CrossValidationResults
      {
        FoldMetrics = foldMetrics,
        MeanR2Score = meanR2,
        StdDevR2Score = stdDevR2,
        MinR2Score = minR2,
        MaxR2Score = maxR2,
        NumFolds = config.NumFolds,
        KedroR2Score = config.KedroReferenceR2Score,
        DifferenceFromKedro = Math.Abs(meanR2 - config.KedroReferenceR2Score),
      };

      return results;
    };
}
