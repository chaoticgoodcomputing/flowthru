using Flowthru.Data.Schema;

namespace FlowthruCoverage.Catalogs._02_Intermediate.Schemas;

/// <summary>
/// Coverage the flow read but did not keep, and why. Every drop is recorded
/// here rather than disappearing.
/// </summary>
[FlowthruSchema]
public partial record DroppedCoverageRow
{
  /// <summary>The coverage run.</summary>
  public required string RunId { get; init; }

  /// <summary>The entry (test project or example).</summary>
  public required string TestProject { get; init; }

  /// <summary>The assembly dropped (or the entry's target, for an entry-level reason).</summary>
  public required string SrcPackage { get; init; }

  /// <summary>
  /// <c>zero-hit-non-target</c>: the assembly sat in the test's output but no
  /// line of it ran, so it says nothing about any test. <c>target-has-no-code</c>:
  /// the entry's target has no C# source, so the entry measures nothing.
  /// <c>changed-since-run</c>: the entry's facts for files of this assembly
  /// that changed since its run (they describe other content than the staged).
  /// </summary>
  public required string Reason { get; init; }

  /// <summary>Instrumented lines dropped.</summary>
  public required int Lines { get; init; }

  /// <summary>Source files dropped.</summary>
  public required int Files { get; init; }
}
