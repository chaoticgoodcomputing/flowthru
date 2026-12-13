using Flowthru.Data.Schema;

namespace FlowthruCoverage.Data._03_Primary.Schemas;

/// <summary>
/// Method coverage of one library, nested namespace → class → method, counted
/// from the canonical <see cref="LineFact"/> table.
/// </summary>
[FlowthruSchema]
public partial record PackageCoverageReport
{
  /// <summary>The coverage run.</summary>
  public required string RunId { get; init; }

  /// <summary>The library (the owner of the files), e.g. <c>Flowthru.Core</c>.</summary>
  public required string Package { get; init; }

  /// <summary>Coverage breakdown by namespace within this package.</summary>
  public required IReadOnlyList<NamespaceCoverage> Namespaces { get; init; }
}

/// <summary>Coverage data for one namespace within a package.</summary>
[FlowthruSchema]
public partial record NamespaceCoverage
{
  /// <summary>
  /// The namespace (e.g. "Flowthru.Data.Storage.EFCore.Internal").
  /// Empty string for types declared at the root namespace.
  /// </summary>
  public required string Namespace { get; init; }

  /// <summary>Coverage breakdown by class within this namespace.</summary>
  public required IReadOnlyList<ClassCoverage> Classes { get; init; }
}

/// <summary>Coverage data for one class within a namespace.</summary>
[FlowthruSchema]
public partial record ClassCoverage
{
  /// <summary>
  /// Short (unqualified) class name (e.g. "BulkConfigMapper").
  /// Null for methods that Cobertura reports outside a named class.
  /// </summary>
  public required string? ClassName { get; init; }

  /// <summary>Coverage breakdown by method within this class.</summary>
  public required IReadOnlyList<MethodCoverage> Methods { get; init; }
}

/// <summary>Coverage of one method: its coverable lines and who ran them.</summary>
[FlowthruSchema]
public partial record MethodCoverage
{
  /// <summary>
  /// Method name and signature (<c>ModeOf(Flowthru.Data.Catalog.BulkSave)</c>). An
  /// async or iterator method has no signature (<c>CleanAsync</c>); a body whose
  /// overload the report doesn't identify carries the compiler's ordinal
  /// (<c>Write#7</c>).
  /// </summary>
  public required string MethodSignature { get; init; }

  /// <summary>Repo-relative path of the method's file.</summary>
  public required string? SourceFile { get; init; }

  /// <summary>Coverable lines of the method, compiler-generated bodies folded in.</summary>
  public required int LineCount { get; init; }

  /// <summary>Lines any entry ran.</summary>
  public required int CoveredLines { get; init; }

  /// <summary>Lines the library's unit entry ran.</summary>
  public required int UnitCoveredLines { get; init; }

  /// <summary>Lines an example ran.</summary>
  public required int IntegrationCoveredLines { get; init; }

  /// <summary>Lines another test project ran.</summary>
  public required int PeerCoveredLines { get; init; }

  /// <summary>Branches on the method's lines.</summary>
  public required int BranchesValid { get; init; }

  /// <summary>Branches the unit entry took.</summary>
  public required int UnitBranchesCovered { get; init; }

  /// <summary>Branches taken by the best entry on each line (a lower bound on the union).</summary>
  public required int CombinedBranchesCovered { get; init; }

  /// <summary>Line executions, summed over lines and entries: volume, not coverage.</summary>
  public required long LineHits { get; init; }

  /// <summary>Lines each entry ran.</summary>
  public required IReadOnlyList<TestProjectHits> TestProjects { get; init; }
}

/// <summary>How many of a method's lines one entry ran.</summary>
[FlowthruSchema]
public partial record TestProjectHits
{
  /// <summary>The test project or example.</summary>
  public required string TestProjectName { get; init; }

  /// <summary>Lines of the method it ran (in any assembly).</summary>
  public required int CoveredLines { get; init; }
}
