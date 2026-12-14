using Flowthru.Data.Schema;
using FlowthruCoverage.Data._01_Raw.Schemas;

namespace FlowthruCoverage.Data._04_Reporting.Schemas;

/// <summary>
/// What every report says about where its numbers came from: the run, the
/// commit and tree, the coverage tool and settings, the test tiers that did not run, the
/// input contract's verdict, and what was dropped. The markdown report, the
/// heatmap and the icicles print it; the CSVs carry <see cref="RunId"/> per row
/// and sit beside it (<c>report_header.json</c>).
/// </summary>
[FlowthruSchema]
public partial record ReportHeader
{
  /// <summary>The library run (its id encodes the UTC start, the commit and <c>-dirty</c>).</summary>
  public required string RunId { get; init; }

  /// <summary>The examples run; the library run when examples ran in it; empty when none ran.</summary>
  public required string ExamplesRunId { get; init; }

  /// <summary><c>same-run</c>, <c>separate-run</c> or <c>none</c> (integration not measured).</summary>
  public required string ExamplesSource { get; init; }

  /// <summary>The measured commit.</summary>
  public required string CommitSha { get; init; }

  /// <summary>The branch at collection time.</summary>
  public required string Branch { get; init; }

  /// <summary>Whether the measured tree had uncommitted changes.</summary>
  public required bool Dirty { get; init; }

  /// <summary>Digest of those changes; empty when clean.</summary>
  public required string DiffSha256 { get; init; }

  /// <summary>When collection started and finished (ISO-8601 UTC).</summary>
  public required string CollectedFrom { get; init; }

  /// <summary>When collection finished.</summary>
  public required string CollectedTo { get; init; }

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
  /// <summary>The library run.</summary>
  public required string RunId { get; init; }

  /// <summary>Whether the measured tree had uncommitted changes.</summary>
  public required bool Dirty { get; init; }

  /// <summary><c>passed</c> or <c>passed with warnings</c>.</summary>
  public required string ContractVerdict { get; init; }

  /// <summary><see cref="ReportHeader.Banner"/>.</summary>
  public required IReadOnlyList<string> Lines { get; init; }

  /// <summary><see cref="ReportHeader.Warnings"/>.</summary>
  public required IReadOnlyList<string> Warnings { get; init; }
}
