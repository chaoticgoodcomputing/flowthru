using Flowthru.Data.Schema;

namespace IrisPython.Flows.DataEngineering.Schemas;

/// <summary>
/// Train/test split options for the Iris Python <c>split_data</c> step.
/// Sourced from <c>Flowthru:Flows:DataEngineering:SplitDataOptions</c>
/// via a configuration binding (<c>b.FromConfiguration()</c>)
/// and marshalled to Python as a JSON scalar (Phase 9 singleton path).
/// </summary>
[FlowthruSchema]
public partial record SplitDataOptions
{
  /// <summary>Proportion of rows to allocate to the test split.</summary>
  public double TestDataRatio { get; init; } = 0.2;

  /// <summary>Random seed for reproducible shuffling.</summary>
  public int RandomState { get; init; } = 42;
}
