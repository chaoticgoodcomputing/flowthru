using Flowthru.Data.Schema;

namespace FlowthruCoverage.Data._04_Reporting.Schemas;

/// <summary>
/// One node of a library's icicle (Project → Directory → File → Method) with its
/// coverage counted from the canonical fact table, by provenance, and its state.
/// The report's drill-down and method checklist read these rows too, so every
/// figure in both comes from the same counts.
/// </summary>
/// <remarks>
/// <para>
/// The renderer maps three ratios of <see cref="TotalLines"/> to RGB:
/// <c>R = 1 − Integration</c>, <c>G = Combined</c>, <c>B = 1 − Unit</c>, so green is
/// unit + integration, yellow unit only, cyan integration only, white peer only,
/// magenta uncovered. A node that is not <c>measured</c> is drawn grey and
/// labelled with its state, never as 0%.
/// </para>
/// <para>
/// <see cref="Size"/> is the tile's area: coverable lines, except that a file no
/// report measured is sized by its source lines (there is no coverable count),
/// and an excluded file or one with nothing to cover has size 0 and isn't drawn.
/// </para>
/// </remarks>
[FlowthruSchema]
public partial record ProvenanceIcicleNode
{
  /// <summary>The coverage run.</summary>
  public required string RunId { get; init; }

  /// <summary>Unique node identifier: <c>{library}</c>, <c>{library}::{dir}/</c>, <c>{library}::{file}</c>, <c>{library}::{file}::{class}.{method}{signature}</c>.</summary>
  public required string Id { get; init; }

  /// <summary>Parent node identifier; empty for the library (root) node.</summary>
  public required string ParentId { get; init; }

  /// <summary>Display label.</summary>
  public required string Label { get; init; }

  /// <summary><c>Project</c>, <c>Directory</c>, <c>File</c> or <c>Method</c>.</summary>
  public required string Level { get; init; }

  /// <summary>
  /// <c>measured</c>, <c>unmeasured</c>, <c>excluded-by-file</c>,
  /// <c>excluded-by-attribute</c> or <c>no-coverable-lines</c>.
  /// </summary>
  public required string State { get; init; }

  /// <summary>
  /// For a file: the runsettings glob that excludes it, or the exclusion
  /// attributes its source applies (to all of it when the state is
  /// <c>excluded-by-attribute</c>, to some members when it is <c>measured</c>).
  /// </summary>
  public required string ExcludedBy { get; init; }

  /// <summary>Tile area (see remarks).</summary>
  public required int Size { get; init; }

  /// <summary>Coverable lines under this node.</summary>
  public required int TotalLines { get; init; }

  /// <summary>Lines the library's unit entry ran.</summary>
  public required int UnitCovered { get; init; }

  /// <summary>Lines an example ran.</summary>
  public required int IntegrationCovered { get; init; }

  /// <summary>Lines another test project ran.</summary>
  public required int PeerCovered { get; init; }

  /// <summary>Lines anything ran.</summary>
  public required int CombinedCovered { get; init; }

  /// <summary>Branches on the coverable lines.</summary>
  public required int BranchesValid { get; init; }

  /// <summary>Branches the unit entry took.</summary>
  public required int UnitBranchesCovered { get; init; }

  /// <summary>Branches the best entry took on each line (a lower bound).</summary>
  public required int CombinedBranchesCovered { get; init; }

  /// <summary>Line executions summed over lines and entries.</summary>
  public required long LineHits { get; init; }

  /// <summary>Whether the library's unit coverage was measured (a unit entry declares it).</summary>
  public required bool UnitMeasured { get; init; }

  /// <summary>Whether integration coverage was measured (examples ran).</summary>
  public required bool IntegrationMeasured { get; init; }
}
