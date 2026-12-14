using Flowthru.Data.Schema;

namespace FlowthruCoverage.Data._01_Raw.Schemas;

/// <summary>
/// The staged run record (<c>staged.json</c>): which coverage run (and which
/// examples run, if any) the staged data came from, the commit and tree state
/// they measured, the coverage tool, and the settings that decided what was measured.
/// Written by <c>scripts/stage-coverage.mjs</c> from the runs' manifests.
/// </summary>
[FlowthruSchema]
public partial record CoverageRunRecord
{
  /// <summary>Staged-data schema version: <c>flowthru.coverage-staged/v2</c>.</summary>
  public required string Schema { get; init; }

  /// <summary>When the data was staged (ISO-8601 UTC).</summary>
  public required string StagedAt { get; init; }

  /// <summary>The commit every staged report measured.</summary>
  public required string CommitSha { get; init; }

  /// <summary>Whether the measured tree had uncommitted changes.</summary>
  public required bool Dirty { get; init; }

  /// <summary>Digest of those changes (the runner's <c>repo.diff_sha256</c>); empty when clean.</summary>
  public required string DiffSha256 { get; init; }

  /// <summary>
  /// Where the staged source inventory was read from: <c>commit</c> (git, at
  /// <see cref="CommitSha"/>) or <c>worktree</c> (the working tree, verified to
  /// still match the run).
  /// </summary>
  public required string TreeMode { get; init; }

  /// <summary>
  /// Where the example entries came from: <c>same-run</c>, <c>separate-run</c>
  /// (paired by commit, tree, configuration, coverage tool and settings) or
  /// <c>none</c> (integration coverage was not measured).
  /// </summary>
  public required string ExamplesSource { get; init; }

  /// <summary>The library test run.</summary>
  public required CoverageRunInfo LibraryRun { get; init; }

  /// <summary>The examples run, or <c>null</c> when <see cref="ExamplesSource"/> is <c>none</c>.</summary>
  public CoverageRunInfo? ExamplesRun { get; init; }

  /// <summary>The coverage settings both runs used; the source of the exclusions disclosure.</summary>
  public required CoverageRunSettings RunSettings { get; init; }

  /// <summary>
  /// Declared skips (<c>appsettings.json</c>, <c>Flowthru:Flows:Coverage:InputContract:DeclaredSkips</c>)
  /// that name no project of the solution: stale configuration, reported as a warning.
  /// </summary>
  public required IReadOnlyList<string> UnknownDeclaredSkips { get; init; }
}

/// <summary>One coverage run, as its manifest describes it.</summary>
[FlowthruSchema]
public partial record CoverageRunInfo
{
  /// <summary>The run directory's name.</summary>
  public required string RunId { get; init; }

  /// <summary><c>passed</c>, <c>failed</c>, <c>interrupted</c> or <c>running</c>.</summary>
  public required string Status { get; init; }

  /// <summary>When the run started (ISO-8601 UTC).</summary>
  public required string StartedAt { get; init; }

  /// <summary>When the run finished; empty if it never did.</summary>
  public required string FinishedAt { get; init; }

  /// <summary>The commit the run measured.</summary>
  public required string CommitSha { get; init; }

  /// <summary>The branch checked out at the time.</summary>
  public required string Branch { get; init; }

  /// <summary>Whether the tree was dirty.</summary>
  public required bool Dirty { get; init; }

  /// <summary>Digest of the uncommitted changes; empty when clean.</summary>
  public required string DiffSha256 { get; init; }

  /// <summary>The build configuration (<c>Debug</c>).</summary>
  public required string Configuration { get; init; }

  /// <summary>Whether the runner built the tree itself.</summary>
  public required string Build { get; init; }

  /// <summary>The coverage tool: <c>Microsoft Code Coverage</c>.</summary>
  public required string CoverageTool { get; init; }

  /// <summary>Its version, from every entry's restore graph (comma-separated if projects disagree).</summary>
  public required string CoverageToolVersion { get; init; }

  /// <summary>How the tool instrumented the assemblies: <c>dynamic</c> (in memory, as the test process loads them).</summary>
  public required string Instrumentation { get; init; }

  /// <summary>
  /// What makes two runs' reports comparable, in one string: commit, tree
  /// digest, configuration, tool version and settings hash. Every entry carries
  /// its own run's, so "one build" is a check on each item alone.
  /// </summary>
  public required string BuildId { get; init; }

  /// <summary>The .NET SDK version.</summary>
  public required string DotnetSdk { get; init; }

  /// <summary>Whether a <c>--filter</c> restricted the tests.</summary>
  public required bool Filtered { get; init; }

  /// <summary>The filter expression, if any.</summary>
  public required string Filter { get; init; }

  /// <summary>The runner's <c>--projects</c> selection.</summary>
  public required string ProjectSelection { get; init; }

  /// <summary>The runner's <c>--examples</c> selection.</summary>
  public required string ExampleSelection { get; init; }

  /// <summary>Every library test project selected, with no filter.</summary>
  public required bool CompleteLibrarySet { get; init; }

  /// <summary>The library test projects the runner considers the complete set.</summary>
  public required IReadOnlyList<string> ExpectedLibraryProjects { get; init; }

  /// <summary>Expected projects this run did not measure.</summary>
  public required IReadOnlyList<string> UnselectedLibraryProjects { get; init; }

  /// <summary>The examples this run measured.</summary>
  public required IReadOnlyList<string> SelectedExamples { get; init; }

  /// <summary>
  /// Entries whose empty report the runner accepted: test projects whose target
  /// has no code, so loading no measured assembly is their honest result.
  /// </summary>
  public required IReadOnlyList<string> EmptyReportsAccepted { get; init; }

  /// <summary>sha256 of the runsettings file the run used.</summary>
  public required string RunSettingsSha256 { get; init; }

  /// <summary>Which environment-gated test tiers could run.</summary>
  public required IReadOnlyList<GatedTierState> GatedTiers { get; init; }
}

/// <summary>Whether one environment-gated test tier was active for a run.</summary>
[FlowthruSchema]
public partial record GatedTierState
{
  /// <summary>Tier name: <c>postgres</c>, <c>s3_live</c>, <c>spark</c>, <c>docker</c>.</summary>
  public required string Name { get; init; }

  /// <summary>Whether its environment was present, so its tests could run.</summary>
  public required bool Active { get; init; }
}

/// <summary>
/// The coverage settings a run used (<c>coverage.runsettings</c>), as its manifest
/// records them. Every pattern is a regular expression; module and source
/// patterns match absolute paths.
/// </summary>
[FlowthruSchema]
public partial record CoverageRunSettings
{
  /// <summary>Repo-relative path of the settings file.</summary>
  public required string Path { get; init; }

  /// <summary>sha256 of the file.</summary>
  public required string Sha256 { get; init; }

  /// <summary>Assembly files measured (<c>ModulePaths/Include</c>).</summary>
  public required IReadOnlyList<string> ModuleInclude { get; init; }

  /// <summary>Assembly files not measured though included (<c>ModulePaths/Exclude</c>).</summary>
  public required IReadOnlyList<string> ModuleExclude { get; init; }

  /// <summary>Attributes whose members are not measured, by full type name (<c>Attributes/Exclude</c>).</summary>
  public required IReadOnlyList<string> AttributeExclude { get; init; }

  /// <summary>Source files not measured, by absolute path (<c>Sources/Exclude</c>).</summary>
  public required IReadOnlyList<string> SourceExclude { get; init; }

  /// <summary>Whether the collector's built-in exclusion lists were merged in, per list.</summary>
  public required string MergeDefaults { get; init; }

  /// <summary>Whether auto-property accessors were skipped.</summary>
  public required bool SkipAutoProperties { get; init; }

  /// <summary>Dynamic (in-memory) instrumentation; must be <c>true</c>.</summary>
  public required bool DynamicManagedInstrumentation { get; init; }

  /// <summary>Static (on-disk) instrumentation; must be <c>false</c>.</summary>
  public required bool StaticManagedInstrumentation { get; init; }

  /// <summary>Whether child processes of the test host were measured.</summary>
  public required bool CollectFromChildProcesses { get; init; }
}
