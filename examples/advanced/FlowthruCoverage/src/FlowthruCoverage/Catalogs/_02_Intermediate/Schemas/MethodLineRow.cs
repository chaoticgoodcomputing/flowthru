using Flowthru.Data.Schema;

namespace FlowthruCoverage.Catalogs._02_Intermediate.Schemas;

/// <summary>
/// A <see cref="LineCoverageRow"/> attributed to the user-written method that
/// owns it. Compiler-generated code (async and iterator state machines,
/// lambdas, closures, local functions) is folded into the method it was written
/// in: its lines are real source lines of that method.
/// </summary>
[FlowthruSchema]
public partial record MethodLineRow
{
  /// <summary>The coverage run the measurement came from.</summary>
  public required string RunId { get; init; }

  /// <summary>The commit it measured.</summary>
  public required string CommitSha { get; init; }

  /// <summary>The test project or example that produced the measurement.</summary>
  public required string TestProject { get; init; }

  /// <summary><c>project</c> or <c>example</c>.</summary>
  public required string EntryKind { get; init; }

  /// <summary>The entry's declared target assembly; empty for examples and unmirrored projects.</summary>
  public required string TargetAssembly { get; init; }

  /// <summary>The assembly the report found the line in.</summary>
  public required string SrcPackage { get; init; }

  /// <summary>Whether <see cref="SrcPackage"/> is the entry's declared target.</summary>
  public required bool IsTargetPackage { get; init; }

  /// <summary>The Library project that owns the file.</summary>
  public required string FileOwner { get; init; }

  /// <summary>Repo-relative source path.</summary>
  public required string RepoPath { get; init; }

  /// <summary>The user-written class (compiler-generated nesting removed: <c>Outer/&lt;M&gt;d__4</c> → <c>Outer</c>).</summary>
  public required string OwnerClass { get; init; }

  /// <summary>The user-written method (<c>MoveNext</c> of <c>&lt;M&gt;d__4</c> → <c>M</c>).</summary>
  public required string OwnerMethod { get; init; }

  /// <summary>
  /// The owner's signature when the report names it unambiguously; empty when
  /// the method has no lines of its own (an async or iterator method's stub
  /// has none); <c>#N</c> (the compiler's method ordinal) when overloads make
  /// the match ambiguous.
  /// </summary>
  public required string OwnerSignature { get; init; }

  /// <summary>Whether the row was folded from compiler-generated code.</summary>
  public required bool IsCompilerGenerated { get; init; }

  /// <summary>The Cobertura class the row came from (the most-hit one, if several fold onto one line).</summary>
  public required string FoldedFromClass { get; init; }

  /// <summary>The Cobertura method the row came from.</summary>
  public required string FoldedFromMethod { get; init; }

  /// <summary>The source line number.</summary>
  public required int LineNumber { get; init; }

  /// <summary>Whether the line ran in this entry (any of the rows folded into it).</summary>
  public required bool Covered { get; init; }

  /// <summary>Branches taken on the line (max over folded rows).</summary>
  public required int BranchesCovered { get; init; }

  /// <summary>Branches on the line (max over folded rows).</summary>
  public required int BranchesValid { get; init; }
}
