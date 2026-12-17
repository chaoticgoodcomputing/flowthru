using Flowthru.Data.Schema;

namespace FlowthruCoverage.Catalogs._03_Primary.Schemas;

/// <summary>
/// One library's unit-test entry, with the run manifest's own count of its
/// target assembly and the linked-source lines that count leaves to another
/// library. Lets the report prove its unit figures against the runner's.
/// </summary>
/// <remarks>
/// The runner counts every line of the target assembly. The report counts lines
/// by the library that owns their file, so a file another library owns, compiled
/// into this one (a linked source), moves to its owner. Hence, for every library
/// with a unit entry: report lines = <see cref="ManifestLines"/> −
/// <see cref="LinkedInLines"/>, and report unit-covered =
/// <see cref="ManifestCovered"/> − <see cref="LinkedInCovered"/>.
/// </remarks>
[FlowthruSchema]
public partial record UnitReconciliationRow
{
  /// <summary>The library.</summary>
  public required string Library { get; init; }

  /// <summary>The entry that declares the library as its target.</summary>
  public required string UnitEntry { get; init; }

  /// <summary>The runner's count of the target assembly's lines (unique file, line pairs).</summary>
  public required int ManifestLines { get; init; }

  /// <summary>The runner's count of those the entry covered.</summary>
  public required int ManifestCovered { get; init; }

  /// <summary>Lines the entry reported in the target assembly whose file another library owns.</summary>
  public required int LinkedInLines { get; init; }

  /// <summary>Those of them the entry covered.</summary>
  public required int LinkedInCovered { get; init; }

  /// <summary>Tests of the entry that did not run (gated tiers skip this way).</summary>
  public required int TestsNotRun { get; init; }

  /// <summary>Why, as the run manifest gives it.</summary>
  public required string NotRunReasons { get; init; }

  /// <summary>
  /// Files of the library that changed since the entry's run, so are dropped
  /// from its facts: its counts then describe less than the runner counted.
  /// </summary>
  public required int UnitDroppedFiles { get; init; }
}
