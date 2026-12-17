using Flowthru.Data.Schema;

namespace SpaceflightsDistributed.DataScience.Catalogs._06_Models.Schemas;

[FlowthruSchema]
public partial record LinearRegressionModel
{
  public IReadOnlyList<double> Coefficients { get; init; } = [];
  public double Intercept { get; init; }
  public IReadOnlyList<string> FeatureNames { get; init; } = [];
}
