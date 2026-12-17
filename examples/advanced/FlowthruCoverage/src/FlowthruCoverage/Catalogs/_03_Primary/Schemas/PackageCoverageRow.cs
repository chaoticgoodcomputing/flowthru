using Flowthru.Data.Schema;

namespace FlowthruCoverage.Catalogs._03_Primary.Schemas;

/// <summary>
/// How much of one library one entry (test project or example) ran: the heatmap's
/// cell. Counted from the canonical <see cref="LineFact"/> table, so every cell
/// of a library shares the library's denominator.
/// </summary>
[FlowthruSchema]
public partial record PackageCoverageRow
{
  /// <summary>The coverage run.</summary>
  public required string RunId { get; init; }

  /// <summary>The test project or example.</summary>
  public required string TestProject { get; init; }

  /// <summary>The library (the owner of the files the lines are in).</summary>
  public required string Library { get; init; }

  /// <summary>Coverable lines of the library the entry ran, in any assembly.</summary>
  public required int CoveredLines { get; init; }

  /// <summary>The library's coverable lines.</summary>
  public required int TotalLines { get; init; }

  /// <summary><see cref="CoveredLines"/> ÷ <see cref="TotalLines"/> × 100, one decimal.</summary>
  public required double CoveragePercent { get; init; }
}
