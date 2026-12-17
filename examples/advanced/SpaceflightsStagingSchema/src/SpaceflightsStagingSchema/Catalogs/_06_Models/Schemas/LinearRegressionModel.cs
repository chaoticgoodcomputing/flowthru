using Flowthru.Data.Schema;

namespace SpaceflightsStagingSchema.Catalogs._06_Models.Schemas;

[FlowthruSchema]
public partial record LinearRegressionModel
{
  /// <summary>Auto-generated surrogate key.</summary>
  public int Id { get; init; }

  public IReadOnlyList<double> Coefficients { get; init; } = [];
  public double Intercept { get; init; }
  public IReadOnlyList<string> FeatureNames { get; init; } = [];
}
