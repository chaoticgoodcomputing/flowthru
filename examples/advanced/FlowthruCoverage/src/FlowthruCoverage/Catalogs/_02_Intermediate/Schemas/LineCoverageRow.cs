using Flowthru.Data.Schema;

namespace FlowthruCoverage.Catalogs._02_Intermediate.Schemas;

/// <summary>
/// One instrumented line of one method, as one entry (test project or example)
/// measured it. Keyed by <see cref="RepoPath"/> and <see cref="LineNumber"/>;
/// every row carries the run and commit it came from.
/// </summary>
/// <remarks>
/// Within one entry and assembly a report can list a line under more than one
/// method (a method and a compiler-generated member it owns), so a line is the
/// union of its rows. A file compiled into several assemblies (linked sources) has its
/// lines once per assembly, so union lines by (<see cref="RepoPath"/>,
/// <see cref="LineNumber"/>) and attribute them to <see cref="FileOwner"/>.
/// Union only within one commit. Zero-hit assemblies that are not the entry's
/// target are not here; see <c>DroppedCoverage</c>.
/// </remarks>
[FlowthruSchema]
public partial record LineCoverageRow
{
  /// <summary>The coverage run the measurement came from.</summary>
  public required string RunId { get; init; }

  /// <summary>The commit it measured.</summary>
  public required string CommitSha { get; init; }

  /// <summary>The test project or example that produced the measurement.</summary>
  public required string TestProject { get; init; }

  /// <summary><c>project</c> or <c>example</c>.</summary>
  public required string EntryKind { get; init; }

  /// <summary>The entry's declared target assembly (from the run manifest); empty for examples and unmirrored projects.</summary>
  public required string TargetAssembly { get; init; }

  /// <summary>The assembly the report found the line in.</summary>
  public required string SrcPackage { get; init; }

  /// <summary>Whether <see cref="SrcPackage"/> is the entry's declared target.</summary>
  public required bool IsTargetPackage { get; init; }

  /// <summary>The Library project that owns the file; differs from <see cref="SrcPackage"/> for linked sources.</summary>
  public required string FileOwner { get; init; }

  /// <summary>Repo-relative source path: the report's <c>&lt;source&gt;</c> joined with the class filename.</summary>
  public required string RepoPath { get; init; }

  /// <summary>Cobertura class name, compiler-generated nesting included (<c>Outer/&lt;M&gt;d__4</c>).</summary>
  public required string ClassName { get; init; }

  /// <summary>Cobertura method name (<c>MoveNext</c>, <c>&lt;M&gt;b__0_0</c>, …).</summary>
  public required string MethodName { get; init; }

  /// <summary>Cobertura method signature.</summary>
  public required string MethodSignature { get; init; }

  /// <summary>The source line number.</summary>
  public required int LineNumber { get; init; }

  /// <summary>Whether the line ran in this entry. The collector records covered or not, never how often.</summary>
  public required bool Covered { get; init; }

  /// <summary>Branches on the line that were taken (from <c>condition-coverage</c>); 0 without branches.</summary>
  public required int BranchesCovered { get; init; }

  /// <summary>Branches on the line; 0 without branches.</summary>
  public required int BranchesValid { get; init; }
}
