using Flowthru.Data.Schema;

namespace FlowthruCoverage.Catalogs._03_Primary.Schemas;

/// <summary>
/// The canonical coverage fact: one coverable source line of one library, with
/// who covered it. Every coverage figure the reports publish (library, directory,
/// file, method, heatmap cell) is a count over these rows, through
/// <see cref="Flows.Coverage.Steps.CoverageDefinition"/>.
/// </summary>
/// <remarks>
/// <para>
/// A line is coverable when the coverage tool instrumented it in at least one measured
/// entry, in any assembly. It belongs to the library that owns its file (the
/// source inventory's owner), so a file compiled into several assemblies (linked
/// sources) is counted once.
/// </para>
/// <para>
/// Provenance, by the entry that hit the line: <b>unit</b> is the library's
/// declared unit-test entry (the run manifest's target), hitting the line in the
/// library's own assembly; <b>integration</b> is any example entry; <b>peer</b> is
/// every other test project, including the unit entry when it hit the line through
/// another assembly's copy of a linked file.
/// </para>
/// </remarks>
[FlowthruSchema]
public partial record LineFact
{
  /// <summary>The coverage run.</summary>
  public required string RunId { get; init; }

  /// <summary>The Library project that owns the file.</summary>
  public required string Library { get; init; }

  /// <summary>Repo-relative source path.</summary>
  public required string RepoPath { get; init; }

  /// <summary>Path relative to the owning library's directory.</summary>
  public required string RelativePath { get; init; }

  /// <summary>The source line number.</summary>
  public required int LineNumber { get; init; }

  /// <summary>The user-written class the line belongs to.</summary>
  public required string OwnerClass { get; init; }

  /// <summary>The user-written method the line belongs to.</summary>
  public required string OwnerMethod { get; init; }

  /// <summary>The method's signature; empty for async and iterator methods; <c>#N</c> when overloads are ambiguous.</summary>
  public required string OwnerSignature { get; init; }

  /// <summary>Whether the report listed the line under compiler-generated code (a state machine, lambda or local function) that was folded into its method.</summary>
  public required bool CompilerGenerated { get; init; }

  /// <summary>The assemblies that compiled the line, <c>|</c>-separated; more than one for linked sources.</summary>
  public required string Assemblies { get; init; }

  /// <summary>The library's declared unit-test entry; empty when no measured entry declares the library as its target.</summary>
  public required string UnitEntry { get; init; }

  /// <summary>Whether the unit entry ran the line in the library's own assembly.</summary>
  public required bool UnitCovered { get; init; }

  /// <summary>
  /// How many example entries ran the line. A count of entries, not of
  /// executions: the collector records only whether each entry ran a line.
  /// </summary>
  public required int IntegrationEntries { get; init; }

  /// <summary>How many other test projects ran the line (entries, not executions).</summary>
  public required int PeerEntries { get; init; }

  /// <summary>Branches on the line (0 without branches).</summary>
  public required int BranchesValid { get; init; }

  /// <summary>Branches the unit entry took.</summary>
  public required int UnitBranchesCovered { get; init; }

  /// <summary>Branches taken by the example entry that took the most.</summary>
  public required int IntegrationBranchesCovered { get; init; }

  /// <summary>Branches taken by the peer entry that took the most.</summary>
  public required int PeerBranchesCovered { get; init; }

  /// <summary>Every entry that ran the line, <c>|</c>-separated, sorted.</summary>
  public required string CoveredBy { get; init; }
}
