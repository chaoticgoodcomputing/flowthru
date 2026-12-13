using Flowthru.Data.Schema;

namespace FlowthruCoverage.Data._02_Intermediate.Schemas;

/// <summary>
/// One judgement of the coverage input contract: a rule applied to one subject
/// (an entry, a project, an assembly, a file). The contract items' checks fail
/// on any finding that doesn't hold, naming its point.
/// </summary>
[FlowthruSchema]
public partial record ContractFinding
{
  /// <summary>The contract point (see <c>ContractPoints</c>).</summary>
  public required string Point { get; init; }

  /// <summary>What was judged: an entry, project, assembly or file.</summary>
  public required string Subject { get; init; }

  /// <summary>Whether the rule holds for the subject.</summary>
  public required bool Holds { get; init; }

  /// <summary>What was found, in a sentence.</summary>
  public required string Detail { get; init; }
}
