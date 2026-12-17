using Flowthru.Data.Schema;

namespace FlowthruCoverage.Catalogs._04_Reporting.Schemas;

/// <summary>
/// One library's coverage: the report's scoreboard row and the per-library CSV,
/// counted from the canonical fact table through <c>CoverageDefinition</c>.
/// </summary>
/// <remarks>
/// <para>
/// A percent is empty (never 0) when its kind of coverage was not measured: no
/// unit entry declares the library as its target, no examples ran, or no report
/// instrumented the library at all.
/// </para>
/// <para>
/// The <c>Manifest*</c> and <c>LinkedIn*</c> columns let the unit figures be
/// checked against the coverage runner's own count:
/// <see cref="Lines"/> = <see cref="ManifestTargetLines"/> − <see cref="LinkedInLines"/> and
/// <see cref="UnitCovered"/> = <see cref="ManifestTargetCovered"/> − <see cref="LinkedInCovered"/>.
/// </para>
/// </remarks>
[FlowthruSchema]
public partial record LibraryCoverageRow
{
  /// <summary>The coverage run.</summary>
  public required string RunId { get; init; }

  /// <summary>The library.</summary>
  public required string Library { get; init; }

  /// <summary><c>Core</c>, <c>Extensions</c> or <c>Misc</c>.</summary>
  public required string Subgroup { get; init; }

  /// <summary><c>measured</c>, <c>unmeasured</c> (no report instrumented it) or <c>no-code</c>.</summary>
  public required string State { get; init; }

  /// <summary>Coverable lines.</summary>
  public required int Lines { get; init; }

  /// <summary>The unit-test entry: the measured test project that declares this library as its target.</summary>
  public required string UnitEntry { get; init; }

  /// <summary><c>measured</c> or <c>unmeasured</c>.</summary>
  public required string UnitState { get; init; }

  /// <summary>Lines the unit entry ran in the library's own assembly.</summary>
  public required int UnitCovered { get; init; }

  /// <summary>Unit line coverage; empty unless measured.</summary>
  public required double? UnitPercent { get; init; }

  /// <summary><c>measured</c> (examples ran) or <c>unmeasured</c>.</summary>
  public required string IntegrationState { get; init; }

  /// <summary>Lines an example ran.</summary>
  public required int IntegrationCovered { get; init; }

  /// <summary>Integration line coverage; empty unless measured.</summary>
  public required double? IntegrationPercent { get; init; }

  /// <summary>Lines another test project ran.</summary>
  public required int PeerCovered { get; init; }

  /// <summary>Peer line coverage.</summary>
  public required double? PeerPercent { get; init; }

  /// <summary>Lines anything ran.</summary>
  public required int CombinedCovered { get; init; }

  /// <summary>Combined line coverage.</summary>
  public required double? CombinedPercent { get; init; }

  /// <summary>Branches on the coverable lines.</summary>
  public required int BranchesValid { get; init; }

  /// <summary>Branches the unit entry took.</summary>
  public required int UnitBranchesCovered { get; init; }

  /// <summary>Unit branch coverage; empty unless unit is measured and there are branches.</summary>
  public required double? UnitBranchPercent { get; init; }

  /// <summary>Branches taken by the best entry on each line (a lower bound on the union).</summary>
  public required int CombinedBranchesCovered { get; init; }

  /// <summary>Combined branch coverage (lower bound); empty without branches.</summary>
  public required double? CombinedBranchPercent { get; init; }

  /// <summary>Coverable lines the report listed under compiler-generated code, folded into their methods.</summary>
  public required int GeneratedLines { get; init; }

  /// <summary>Source files the library owns in the staged tree.</summary>
  public required int Files { get; init; }

  /// <summary>Files with coverable lines.</summary>
  public required int MeasuredFiles { get; init; }

  /// <summary>Files the coverage tool found nothing to instrument in (declarations, auto-properties).</summary>
  public required int NoCoverableFiles { get; init; }

  /// <summary>Files excluded by a runsettings file glob or attribute.</summary>
  public required int ExcludedFiles { get; init; }

  /// <summary>Files no report measured.</summary>
  public required int UnmeasuredFiles { get; init; }

  /// <summary>The runner's count of the unit entry's target assembly lines.</summary>
  public required int ManifestTargetLines { get; init; }

  /// <summary>The runner's count of those covered.</summary>
  public required int ManifestTargetCovered { get; init; }

  /// <summary>Lines of the target assembly whose file another library owns (linked sources).</summary>
  public required int LinkedInLines { get; init; }

  /// <summary>Those the unit entry covered.</summary>
  public required int LinkedInCovered { get; init; }

  /// <summary>Tests of the unit entry that did not run.</summary>
  public required int TestsNotRun { get; init; }

  /// <summary>Why, from the run manifest.</summary>
  public required string NotRunReasons { get; init; }

  /// <summary>
  /// Files of the library that changed since the unit entry's run, dropped
  /// from its facts. A unit entry that dropped any no longer adds up to the
  /// runner's count of its target, so its row is not reconciled.
  /// </summary>
  public required int UnitDroppedFiles { get; init; }
}
