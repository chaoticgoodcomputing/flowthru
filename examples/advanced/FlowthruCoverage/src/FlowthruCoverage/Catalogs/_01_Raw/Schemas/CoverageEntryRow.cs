using Flowthru.Data.Schema;

namespace FlowthruCoverage.Catalogs._01_Raw.Schemas;

/// <summary>
/// One measured test project or example (<c>entries.csv</c>), copied from the
/// <c>results[]</c> entry of the run that supplies it. The entry's declared
/// <see cref="TargetAssembly"/> is what unit attribution keys on.
/// </summary>
/// <remarks>
/// An entry is <em>counted</em> when it passed and is not <see cref="Stale"/>:
/// only counted entries' reports are staged, and only they reach the fact
/// table and any total. A stale entry stays a row, so the reports can show it
/// greyed with its reason.
/// </remarks>
[FlowthruSchema]
public partial record CoverageEntryRow
{
  /// <summary>The run the entry came from.</summary>
  public required string RunId { get; init; }

  /// <summary>When that run started (ISO-8601 UTC): when its tree was snapshotted.</summary>
  public required string RunStartedAt { get; init; }

  /// <summary>That run's scope: <c>full</c> or <c>partial</c>.</summary>
  public required string RunScope { get; init; }

  /// <summary>The commit checked out when that run started.</summary>
  public required string CommitSha { get; init; }

  /// <summary>The git tree that run measured.</summary>
  public required string Tree { get; init; }

  /// <summary>The staged tree (<see cref="CoverageRunRecord.StagedTree"/>).</summary>
  public required string StagedTree { get; init; }

  /// <summary>
  /// How many files its report covers changed between <see cref="Tree"/> and
  /// <see cref="StagedTree"/>. Their facts are dropped from this entry only
  /// (see <see cref="EntryFileRow.Dropped"/>); its facts for every other file
  /// still count. Zero for a wholly stale entry, which counts nothing.
  /// </summary>
  public required int DroppedFiles { get; init; }

  /// <summary>The dropped files' repo paths, <c>;</c>-separated.</summary>
  public required string DroppedPaths { get; init; }

  /// <summary>
  /// Whether the entry is wholly stale: a file of its tests, the coverage
  /// settings file, or a build file of a project whose code it measured
  /// changed since its run, or its tree is gone, or its run measured with
  /// another build than the staged one (<see cref="BuildId"/> differs from
  /// <see cref="StagedBuildId"/>). A stale entry has no staged report and is
  /// excluded from every total.
  /// </summary>
  public required bool Stale { get; init; }

  /// <summary>Why the entry is stale, in a few words; empty when it is fresh.</summary>
  public required string StaleReason { get; init; }

  /// <summary>The <see cref="CoverageRunInfo.BuildId"/> of the run the entry came from.</summary>
  public required string BuildId { get; init; }

  /// <summary>The staged build id (<see cref="CoverageRunRecord.BuildId"/>); every counted entry's <see cref="BuildId"/> must equal it.</summary>
  public required string StagedBuildId { get; init; }

  /// <summary><c>project</c> (a test project) or <c>example</c> (an example shard).</summary>
  public required string Kind { get; init; }

  /// <summary>Test project or example name; also its Codecov flag and its XML's file name.</summary>
  public required string Name { get; init; }

  /// <summary>Repo-relative csproj of the test project; empty for examples.</summary>
  public required string Csproj { get; init; }

  /// <summary>
  /// The project type of the entry's project in the solution (<c>LibraryTest</c>,
  /// <c>IntegrationTest</c>, <c>Example</c>), or empty when no project of that name exists.
  /// </summary>
  public required string ProjectType { get; init; }

  /// <summary>The runner's verdict: <c>ok</c> or <c>error</c>. Only <c>ok</c> entries are measurements.</summary>
  public required string Status { get; init; }

  /// <summary>The runner's error codes, <c>;</c>-separated.</summary>
  public required string Errors { get; init; }

  /// <summary>The runner's warning codes, <c>;</c>-separated.</summary>
  public required string Warnings { get; init; }

  /// <summary>Whether a <c>--filter</c> restricted this entry's tests.</summary>
  public required bool Filtered { get; init; }

  /// <summary>The filter expression (<c>TestCategory!=RequiresDocker</c>); empty when unfiltered.</summary>
  public required string Filter { get; init; }

  /// <summary>
  /// The run of the entry's latest attempt when that attempt failed after the
  /// run that supplies it; empty when its latest attempt is the one staged.
  /// </summary>
  public required string NewerFailureRunId { get; init; }

  /// <summary>That failed attempt's error codes, <c>;</c>-separated.</summary>
  public required string NewerFailure { get; init; }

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

  /// <summary>Whether the coverage profiler attached to the test process (the runner found no failure message).</summary>
  public required bool ProfilerInitialized { get; init; }

  /// <summary>
  /// Whether the runner accepted an empty report for this entry: only for a
  /// test project whose target has no code, which may load no measured
  /// assembly. Such an entry has no staged XML.
  /// </summary>
  public required bool EmptyReportAccepted { get; init; }

  /// <summary>
  /// The entry's staged XML, relative to the staged <c>coverage/</c> directory;
  /// empty for an accepted empty report and for a stale entry.
  /// </summary>
  public required string XmlFile { get; init; }

  /// <summary>sha256 of the XML as the run wrote it; staging verified the copy against it.</summary>
  public required string XmlSha256 { get; init; }

  /// <summary>The report's root <c>lines-valid</c> (unique file and line pairs, per assembly, summed).</summary>
  public required int LinesValid { get; init; }

  /// <summary>The report's root <c>lines-covered</c>.</summary>
  public required int LinesCovered { get; init; }

  /// <summary>The report's root <c>branches-valid</c>.</summary>
  public required int BranchesValid { get; init; }

  /// <summary>The report's root <c>branches-covered</c>.</summary>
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
