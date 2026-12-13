using Flowthru.Data.Schema;

namespace FlowthruCoverage.Data._01_Raw.Schemas;

/// <summary>
/// One measured test project or example (<c>entries.csv</c>), copied from its
/// run manifest's <c>results[]</c> entry. The entry's declared
/// <see cref="TargetAssembly"/> is what unit attribution keys on.
/// </summary>
[FlowthruSchema]
public partial record CoverageEntryRow
{
  /// <summary>The run the entry came from.</summary>
  public required string RunId { get; init; }

  /// <summary>The commit that run measured.</summary>
  public required string CommitSha { get; init; }

  /// <summary><c>project</c> (a test project) or <c>example</c> (an example shard).</summary>
  public required string Kind { get; init; }

  /// <summary>Test project or example name; also its Codecov flag and its XML's file name.</summary>
  public required string Name { get; init; }

  /// <summary>Repo-relative csproj of the test project; empty for examples.</summary>
  public required string Csproj { get; init; }

  /// <summary>The runner's verdict: <c>ok</c> or <c>error</c>. Only <c>ok</c> entries are measurements.</summary>
  public required string Status { get; init; }

  /// <summary>The runner's error codes, <c>;</c>-separated.</summary>
  public required string Errors { get; init; }

  /// <summary>The runner's warning codes, <c>;</c>-separated.</summary>
  public required string Warnings { get; init; }

  /// <summary>Whether a <c>--filter</c> restricted this entry's tests.</summary>
  public required bool Filtered { get; init; }

  /// <summary>The mirrored <c>src/</c> assembly this test project targets; empty for examples and unmirrored projects.</summary>
  public required string TargetAssembly { get; init; }

  /// <summary>Repo-relative csproj of the target.</summary>
  public required string TargetProject { get; init; }

  /// <summary>Whether the target has any C# source.</summary>
  public required bool TargetHasCode { get; init; }

  /// <summary>Instrumented lines of the target package (unique file, line pairs).</summary>
  public required int TargetLinesValid { get; init; }

  /// <summary>Covered lines of the target package.</summary>
  public required int TargetLinesCovered { get; init; }

  /// <summary>
  /// <c>measured</c>, <c>target-has-no-code</c> (nothing of the target can be
  /// covered: its rows carry no measurement), <c>no-mirror-target</c> (all its
  /// packages are peers) or <c>example</c>.
  /// </summary>
  public required string TargetState { get; init; }

  /// <summary>The entry's staged XML, relative to the staged <c>coverage/</c> directory.</summary>
  public required string XmlFile { get; init; }

  /// <summary>sha256 of the XML as the run wrote it; staging verified the copy against it.</summary>
  public required string XmlSha256 { get; init; }

  /// <summary>Coverlet's root <c>lines-valid</c>.</summary>
  public required int LinesValid { get; init; }

  /// <summary>Coverlet's root <c>lines-covered</c>.</summary>
  public required int LinesCovered { get; init; }

  /// <summary>Coverlet's root <c>branches-valid</c>.</summary>
  public required int BranchesValid { get; init; }

  /// <summary>Coverlet's root <c>branches-covered</c>.</summary>
  public required int BranchesCovered { get; init; }

  /// <summary>The XML's <c>&lt;source&gt;</c>, repo-relative; class filenames are relative to it.</summary>
  public required string SourceDir { get; init; }

  /// <summary>Tests that passed.</summary>
  public required int TestsPassed { get; init; }

  /// <summary>Tests that failed, errored, timed out or aborted.</summary>
  public required int TestsFailed { get; init; }

  /// <summary>Tests that did not run (skipped, inconclusive, not executed: how gated tiers skip).</summary>
  public required int TestsNotRun { get; init; }

  /// <summary>Why tests did not run, one <c>outcome: reason (xN)</c> per distinct reason, <c>|</c>-separated.</summary>
  public required string NotRunReasons { get; init; }

  /// <summary>Wall-clock seconds the entry took.</summary>
  public required int DurationS { get; init; }
}
