using Flowthru.Data.Schema;

namespace SpaceflightsPythonEFCore.Catalogs._06_Models.Schemas;

/// <summary>
/// Trained linear regression model with coefficients and feature mappings.
/// Produced by the Python train_model node.
/// </summary>
[FlowthruSchema]
public partial record LinearRegressionModel
{
  public IReadOnlyList<double> Coefficients { get; init; } = [];
  public double Intercept { get; init; }
  public IReadOnlyList<string> FeatureNames { get; init; } = [];
}
