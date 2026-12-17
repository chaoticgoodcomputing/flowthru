using Flowthru.Data.Schema;

namespace FlowthruCoverage.Catalogs._04_Reporting.Schemas;

/// <summary>
/// One heatmap cell (an entry × a library) annotated with its section, or a
/// ghost anchor for a column or row that has no cells. Produced by
/// <see cref="Flows.Reporting.Steps.ClassifyCoverageStep"/> from
/// <see cref="Catalogs._03_Primary.Schemas.PackageCoverageRow"/>.
/// </summary>
[FlowthruSchema]
public partial record PivotCoverageRow
{
  /// <summary>The coverage run.</summary>
  public required string RunId { get; init; }

  /// <summary>
  /// <c>Library Tests</c> (a test project whose declared target is a library),
  /// <c>Other Tests</c> (no target, or a target with no code) or <c>Examples</c>.
  /// </summary>
  public required string Section { get; init; }

  /// <summary>For <c>Library Tests</c>, the target library's subgroup; empty otherwise.</summary>
  public required string Subgroup { get; init; }

  /// <summary>The library's subgroup (Y axis): <c>Core</c>, <c>Extensions</c> or <c>Misc</c>.</summary>
  public required string SrcSubgroup { get; init; }

  /// <summary>
  /// How many distinct libraries depend on the library, transitively
  /// (<see cref="Catalogs._01_Raw.Schemas.ProjectManifestEntry.LibraryDependents"/>):
  /// the Y axis orders libraries by it within a subgroup, most first.
  /// </summary>
  public required int SrcDependentCount { get; init; }

  /// <summary>The test project or example (X axis).</summary>
  public required string TestProject { get; init; }

  /// <summary>The library (Y axis).</summary>
  public required string Library { get; init; }

  /// <summary>Lines of the library the entry ran.</summary>
  public required int CoveredLines { get; init; }

  /// <summary>The library's coverable lines.</summary>
  public required int TotalLines { get; init; }

  /// <summary><see cref="CoveredLines"/> ÷ <see cref="TotalLines"/> × 100, one decimal; −1 for a ghost.</summary>
  public required double CoveragePercent { get; init; }

  /// <summary>
  /// A ghost anchor: the whole column (an entry that measured nothing) or row (a
  /// library no report measured) is drawn grey with <see cref="GhostReason"/>.
  /// </summary>
  public required bool IsGhost { get; init; }

  /// <summary>Why the column or row has no cells; empty for real cells.</summary>
  public required string GhostReason { get; init; }
}
