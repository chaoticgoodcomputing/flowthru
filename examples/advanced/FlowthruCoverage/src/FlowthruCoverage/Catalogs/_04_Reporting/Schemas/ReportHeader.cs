using Flowthru.Data.Schema;
using FlowthruCoverage.Catalogs._01_Raw.Schemas;

namespace FlowthruCoverage.Catalogs._04_Reporting.Schemas;

/// <summary>
/// What every report says about where its numbers came from: how the data was
/// staged (one run, or the overlay of every run), the staged tree, which run
/// supplied each entry and how old it is, the coverage tool and settings, the
/// test tiers that did not run, the input contract's verdict, and what was
/// dropped. The markdown report, the heatmap and the icicles print it; the CSVs
/// carry <see cref="RunId"/> per row and sit beside it (<c>report_header.json</c>).
/// </summary>
[FlowthruSchema]
public partial record ReportHeader
{
  /// <summary>
  /// The staged id: the run's id in single-run mode,
  /// <c>overlay-&lt;UTC stamp&gt;-&lt;tree prefix&gt;</c> in the overlay.
  /// </summary>
  public required string RunId { get; init; }

  /// <summary><c>overlay</c> or <c>single-run</c>.</summary>
  public required string Mode { get; init; }

  /// <summary>The git tree the data was staged against (the working tree when staged).</summary>
  public required string StagedTree { get; init; }

  /// <summary>When the data was staged; every entry's age counts from it.</summary>
  public required string StagedAt { get; init; }

  /// <summary>The commit checked out when staging.</summary>
  public required string CommitSha { get; init; }

  /// <summary>The branch checked out when staging.</summary>
  public required string Branch { get; init; }

  /// <summary>Whether the staged tree had uncommitted changes.</summary>
  public required bool Dirty { get; init; }

  /// <summary>When the earliest run supplying a counted entry started (ISO-8601 UTC).</summary>
  public required string CollectedFrom { get; init; }

  /// <summary>When the latest run supplying a counted entry finished.</summary>
  public required string CollectedTo { get; init; }

  /// <summary>The runs that supply an entry, newest first.</summary>
  public required IReadOnlyList<string> Runs { get; init; }

  /// <summary>Every test project and example that had to be measured: where its numbers come from, or why there are none.</summary>
  public required IReadOnlyList<EntryProvenance> Entries { get; init; }

  /// <summary>Whether a counted example entry was staged, so integration coverage is measured.</summary>
  public required bool IntegrationMeasured { get; init; }

  /// <summary>Runs under the run root the overlay left out, as <c>run: reason</c>.</summary>
  public required IReadOnlyList<string> IgnoredRuns { get; init; }

  /// <summary>The coverage tool, its version and how it instrumented: <c>Microsoft Code Coverage 18.13.0 (dynamic)</c>.</summary>
  public required string CoverageTool { get; init; }

  /// <summary>The .NET SDK and build configuration.</summary>
  public required string Toolchain { get; init; }

  /// <summary>The coverage settings (hash and rules).</summary>
  public required CoverageRunSettings RunSettings { get; init; }

  /// <summary>Environment-gated test tiers and whether each could run.</summary>
  public required IReadOnlyList<GatedTierState> GatedTiers { get; init; }

  /// <summary>Tests that did not run, by entry and reason.</summary>
  public required IReadOnlyList<SkippedTests> SkippedTests { get; init; }

  /// <summary>
  /// <c>passed</c> or <c>passed with warnings</c>. A staged run that breaks
  /// the contract stops the flow at the raw items' checks, so no report says
  /// <c>failed</c>.
  /// </summary>
  public required string ContractVerdict { get; init; }

  /// <summary>Solution test projects no coverage run measures, as <c>name: reason</c>.</summary>
  public required IReadOnlyList<string> DeclaredSkips { get; init; }

  /// <summary>Entries whose empty report was accepted because their target has no code.</summary>
  public required IReadOnlyList<string> EmptyReportsAccepted { get; init; }

  /// <summary>Everything a reader must know before trusting a number, most serious first.</summary>
  public required IReadOnlyList<string> Warnings { get; init; }

  /// <summary>Instrumented assemblies dropped because their entry never ran them, and entries that measured nothing.</summary>
  public required IReadOnlyList<DroppedPackage> Dropped { get; init; }

  /// <summary>The header in two or three short lines, for chart subtitles.</summary>
  public required IReadOnlyList<string> Banner { get; init; }
}

/// <summary>Where one entry's numbers come from, or why there are none.</summary>
[FlowthruSchema]
public partial record EntryProvenance
{
  /// <summary>The test project or example.</summary>
  public required string Entry { get; init; }

  /// <summary><c>project</c> or <c>example</c>.</summary>
  public required string Kind { get; init; }

  /// <summary>
  /// <c>counted</c> (in every total), <c>stale</c> (measured source that has
  /// changed since, or with other coverage settings: greyed, in no total) or <c>no data</c> (no run passed for it).
  /// </summary>
  public required string State { get; init; }

  /// <summary>
  /// How many files its report covers changed since its run, so are not
  /// counted from this entry (a counted entry is then partly stale).
  /// </summary>
  public required int DroppedFiles { get; init; }

  /// <summary>The run that supplies it; empty for no data.</summary>
  public required string RunId { get; init; }

  /// <summary>How long before staging that run started (<c>3h</c>, <c>2d</c>); empty for no data.</summary>
  public required string Age { get; init; }

  /// <summary>The filter its run applied, said plainly (<c>RequiresDocker tests excluded</c>); empty when none.</summary>
  public required string Filter { get; init; }

  /// <summary>Its latest attempt, when that failed after the run that supplies it: <c>run (codes)</c>.</summary>
  public required string LatestFailure { get; init; }

  /// <summary>Why it is stale or has no data, or which changed files it does not count; empty otherwise.</summary>
  public required string Note { get; init; }
}

/// <summary>Tests of one entry that did not run, for one reason.</summary>
[FlowthruSchema]
public partial record SkippedTests
{
  /// <summary>The test project.</summary>
  public required string Entry { get; init; }

  /// <summary>How many.</summary>
  public required int Count { get; init; }

  /// <summary>The gated tier the reason names (<c>postgres</c>, <c>s3_live</c>, <c>spark</c>, <c>docker</c>), or empty for opt-in tests.</summary>
  public required string Tier { get; init; }

  /// <summary>The reason as the test gave it.</summary>
  public required string Reason { get; init; }
}

/// <summary>One assembly dropped from the measurements, summed over the entries that dropped it.</summary>
[FlowthruSchema]
public partial record DroppedPackage
{
  /// <summary>The assembly.</summary>
  public required string Package { get; init; }

  /// <summary>Why (<c>zero-hit-non-target</c>, <c>target-has-no-code</c>).</summary>
  public required string Reason { get; init; }

  /// <summary>Entries that dropped it.</summary>
  public required int Entries { get; init; }

  /// <summary>Its instrumented lines in one report.</summary>
  public required int Lines { get; init; }
}

/// <summary>
/// The flat part of a <see cref="ReportHeader"/> the chart renderers print: the
/// run, its banner lines and the warnings. (The renderers' marshaller takes flat
/// records only.)
/// </summary>
[FlowthruSchema]
public partial record ReportBanner
{
  /// <summary>The staged id (<see cref="ReportHeader.RunId"/>).</summary>
  public required string RunId { get; init; }

  /// <summary>Whether the staged tree had uncommitted changes.</summary>
  public required bool Dirty { get; init; }

  /// <summary><c>passed</c> or <c>passed with warnings</c>.</summary>
  public required string ContractVerdict { get; init; }

  /// <summary><see cref="ReportHeader.Banner"/>.</summary>
  public required IReadOnlyList<string> Lines { get; init; }

  /// <summary><see cref="ReportHeader.Warnings"/>.</summary>
  public required IReadOnlyList<string> Warnings { get; init; }
}
