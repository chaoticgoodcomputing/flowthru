using Flowthru.Data.Schema;

namespace SpaceflightsHybridCatalog.Catalogs._06_Models.Schemas;

/// <summary>
/// Represents a trained linear regression model with coefficients and feature mappings.
/// </summary>
[FlowthruSchema]
public partial record LinearRegressionModel
{
  public IReadOnlyList<double> Coefficients { get; init; } = [];
  public double Intercept { get; init; }
  public IReadOnlyList<string> FeatureNames { get; init; } = [];
}
