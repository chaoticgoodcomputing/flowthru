using Flowthru.Data.Schema;

namespace FlowthruCoverage.Catalogs._01_Raw.Schemas;

/// <summary>
/// The staged record (<c>staged.json</c>): how the staged data was chosen (the
/// overlay of every run, or one run), the working tree it was staged against,
/// the reference run whose build and settings every counted entry shares, and
/// the runs left out. Written by <c>scripts/stage-coverage.mjs</c>.
/// </summary>
[FlowthruSchema]
public partial record CoverageRunRecord
{
  /// <summary>Staged-data schema version: <c>flowthru.coverage-staged/v3</c>.</summary>
  public required string Schema { get; init; }

  /// <summary>When the data was staged (ISO-8601 UTC); entries' ages count from it.</summary>
  public required string StagedAt { get; init; }

  /// <summary>
  /// What every output row names as its source: the run id in single-run mode,
  /// <c>overlay-&lt;UTC stamp&gt;-&lt;tree prefix&gt;</c> in the overlay.
  /// </summary>
  public required string StagedId { get; init; }

  /// <summary>
  /// <c>overlay</c> (each entry from the newest run in which it passed, preferring one whose measured files are all unchanged) or
  /// <c>single-run</c> (every entry from one run, named with <c>--run</c>).
  /// </summary>
  public required string Mode { get; init; }

  /// <summary>In single-run mode, the run's scope (<c>full</c> or <c>partial</c>); empty in the overlay.</summary>
  public required string SingleRunScope { get; init; }

  /// <summary>
  /// The git tree of the working tree when it was staged (tracked files and
  /// untracked files git does not ignore). The project list and the source
  /// inventory are read from it, and an entry is fresh when the files it depends
  /// on are the same here as in the tree its run measured.
  /// </summary>
  public required string StagedTree { get; init; }

  /// <summary>The commit checked out when staging (<c>HEAD</c>).</summary>
  public required string CommitSha { get; init; }

  /// <summary>The branch checked out when staging.</summary>
  public required string Branch { get; init; }

  /// <summary>Whether the staged tree differs from <see cref="CommitSha"/>'s tree (uncommitted changes).</summary>
  public required bool Dirty { get; init; }

  /// <summary>
  /// The <see cref="CoverageRunInfo.BuildId"/> of <see cref="ReferenceRun"/>:
  /// every counted entry's must equal it.
  /// </summary>
  public required string BuildId { get; init; }

  /// <summary>
  /// The newest run that supplies a fresh entry (or, when none is fresh, any
  /// entry): the source of the coverage tool, settings and gated tiers the
  /// report discloses.
  /// </summary>
  public required CoverageRunInfo ReferenceRun { get; init; }

  /// <summary>Whether some counted (fresh) entry is an example, so integration coverage is measured.</summary>
  public required bool ExamplesMeasured { get; init; }

  /// <summary>
  /// Entries whose empty report the runner accepted: test projects whose target
  /// has no code, so loading no measured assembly is their honest result.
  /// </summary>
  public required IReadOnlyList<string> EmptyReportsAccepted { get; init; }

  /// <summary>The reference run's coverage settings; the source of the exclusions disclosure.</summary>
  public required CoverageRunSettings RunSettings { get; init; }

  /// <summary>
  /// Runs the overlay left out, with why: runs of an older manifest schema
  /// (re-run to replace them) and runs that never finished.
  /// </summary>
  public required IReadOnlyList<IgnoredRun> IgnoredRuns { get; init; }

  /// <summary>
  /// Declared skips (<c>appsettings.json</c>, <c>Flowthru:Flows:Coverage:InputContract:DeclaredSkips</c>)
  /// that name no project of the solution: stale configuration, reported as a warning.
  /// </summary>
  public required IReadOnlyList<string> UnknownDeclaredSkips { get; init; }
}

/// <summary>A run under the run root that the overlay did not read.</summary>
[FlowthruSchema]
public partial record IgnoredRun
{
  /// <summary>The run directory's name.</summary>
  public required string RunId { get; init; }

  /// <summary>Why it was left out.</summary>
  public required string Reason { get; init; }
}

/// <summary>
/// One coverage run, as its manifest describes it (<c>runs.json</c> holds every
/// run that supplies a staged entry).
/// </summary>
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

  /// <summary>
  /// <c>full</c> (the runner was asked for every library test project and
  /// every example, unfiltered) or <c>partial</c> (a selection, such as the
  /// on-stop hook's affected projects).
  /// </summary>
  public required string ScopeKind { get; init; }

  /// <summary>The git tree of the working tree the run measured (<c>repo.tree</c>).</summary>
  public required string Tree { get; init; }

  /// <summary>The commit checked out when the run started.</summary>
  public required string CommitSha { get; init; }

  /// <summary>The branch checked out at the time.</summary>
  public required string Branch { get; init; }

  /// <summary>Whether the measured tree had uncommitted changes.</summary>
  public required bool Dirty { get; init; }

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
  /// How the run measured, apart from which source, in one string:
  /// configuration, tool and version, instrumentation and settings hash. Every
  /// entry carries its own run's beside the staged one, so "one build" is a
  /// check on each entry alone; which source each measured is its tree.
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

  /// <summary>Every example selected, with no filter.</summary>
  public required bool CompleteExampleSet { get; init; }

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

  /// <summary>How many staged entries this run supplies.</summary>
  public required int Supplies { get; init; }

  /// <summary>
  /// Whether this run was staged alone (<c>--run</c>), rather than as one
  /// layer of the overlay. A run staged alone must have passed; in the
  /// overlay, a failed run still supplies the entries that passed in it.
  /// </summary>
  public required bool StagedAlone { get; init; }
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
