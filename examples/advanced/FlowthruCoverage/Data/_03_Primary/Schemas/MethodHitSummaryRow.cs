using Flowthru.Data.Schema;

namespace FlowthruCoverage.Data._03_Primary.Schemas;

/// <summary>
/// One method's coverage as a fraction of its coverable lines, flat for
/// sorting and filtering. In the name summary, one row per method name with its
/// overloads merged and <see cref="UncoveredOverloads"/> counting the overloads
/// no entry ran, so merging never hides an uncovered overload.
/// </summary>
[FlowthruSchema]
public partial record MethodHitSummaryRow
{
  /// <summary>The coverage run.</summary>
  public required string RunId { get; init; }

  /// <summary>
  /// <c>{namespace}.{class}.{method}{signature}</c>, or without the signature in
  /// the name summary. <c>#N</c> marks a compiler-generated body whose overload the
  /// report doesn't identify (the compiler's method ordinal).
  /// </summary>
  public required string Id { get; init; }

  /// <summary>The library that owns the method's file.</summary>
  public required string Library { get; init; }

  /// <summary>The library's subgroup: <c>Core</c>, <c>Extensions</c> or <c>Misc</c>.</summary>
  public required string Subgroup { get; init; }

  /// <summary>Repo-relative path of the method's file at the measured commit.</summary>
  public required string SourceFile { get; init; }

  /// <summary>Overloads in the row: 1 per signature; in the name summary, how many were merged.</summary>
  public required int Overloads { get; init; }

  /// <summary>Overloads of which no entry ran a single line.</summary>
  public required int UncoveredOverloads { get; init; }

  /// <summary>Coverable lines.</summary>
  public required int LineCount { get; init; }

  /// <summary>Lines any entry ran.</summary>
  public required int CoveredLines { get; init; }

  /// <summary><see cref="CoveredLines"/> ÷ <see cref="LineCount"/> × 100, one decimal.</summary>
  public required double? CoveredPercent { get; init; }

  /// <summary>Lines the library's unit entry ran.</summary>
  public required int UnitCoveredLines { get; init; }

  /// <summary><see cref="UnitCoveredLines"/> ÷ <see cref="LineCount"/> × 100, one decimal.</summary>
  public required double? UnitPercent { get; init; }

  /// <summary>Branches on the method's lines.</summary>
  public required int BranchesValid { get; init; }

  /// <summary>Branches taken by the best entry on each line (a lower bound).</summary>
  public required int CombinedBranchesCovered { get; init; }

  /// <summary>Combined branch coverage; empty when the method has no branches.</summary>
  public required double? BranchPercent { get; init; }

  /// <summary>Line executions summed over lines and entries: how hard it was exercised, not how much of it.</summary>
  public required long LineHits { get; init; }

  /// <summary>Entries that ran at least one line.</summary>
  public required int ProjectHits { get; init; }
}
