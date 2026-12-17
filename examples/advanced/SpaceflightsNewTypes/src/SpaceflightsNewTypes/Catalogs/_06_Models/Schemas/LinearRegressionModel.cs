using Flowthru.Data.Schema;

namespace SpaceflightsNewTypes.Catalogs._06_Models.Schemas;

/// <summary>
/// Represents a trained linear regression model with coefficients and feature mappings.
/// </summary>
[FlowthruSchema]
public partial record LinearRegressionModel
{
  /// <summary>
  /// Regression coefficients for each feature (excluding intercept).
  /// </summary>
  public IReadOnlyList<double> Coefficients { get; init; } = [];

  /// <summary>
  /// Intercept term (bias) of the regression model.
  /// </summary>
  public double Intercept { get; init; }

  /// <summary>
  /// Names of features corresponding to each coefficient.
  /// </summary>
  public IReadOnlyList<string> FeatureNames { get; init; } = [];
}
