using Flowthru.Data.Schema;

namespace FlowthruCoverage.Catalogs._01_Raw.Schemas;

/// <summary>
/// One instrumented assembly in one entry's report (<c>packages.csv</c>), as the
/// coverage runner counted it: unique (file, line) pairs from class-level lines.
/// </summary>
[FlowthruSchema]
public partial record CoveragePackageRow
{
  /// <summary>The run the entry came from.</summary>
  public required string RunId { get; init; }

  /// <summary>The entry (test project or example) name.</summary>
  public required string Entry { get; init; }

  /// <summary>The assembly the report measured (one the test process loaded).</summary>
  public required string Package { get; init; }

  /// <summary>Whether it is the entry's declared target.</summary>
  public required bool IsTarget { get; init; }

  /// <summary>
  /// Whether no line of it was hit. A zero-hit non-target package was loaded
  /// into the test's output but never exercised; the flow drops it and records
  /// the drop.
  /// </summary>
  public required bool ZeroHit { get; init; }

  /// <summary>Instrumented lines.</summary>
  public required int LinesValid { get; init; }

  /// <summary>Covered lines.</summary>
  public required int LinesCovered { get; init; }

  /// <summary>Distinct source files.</summary>
  public required int Files { get; init; }

  /// <summary>Cobertura classes (including compiler-generated ones).</summary>
  public required int Classes { get; init; }
}
