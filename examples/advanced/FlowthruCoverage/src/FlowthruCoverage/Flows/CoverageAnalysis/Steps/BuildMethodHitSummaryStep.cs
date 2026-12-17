using Flowthru.Step;
using FlowthruCoverage.Catalogs._01_Raw.Schemas;
using FlowthruCoverage.Catalogs._03_Primary.Schemas;
#if FUNIT_ENABLED
using Flowthru.Step.Testing;
#endif

namespace FlowthruCoverage.Flows.Coverage.Steps;

/// <summary>
/// Flattens the method coverage report into one <see cref="MethodHitSummaryRow"/>
/// per method (one per overload). Coverage is the fraction of the method's
/// coverable lines any entry ran, with how many entries ran any of it. Rows are
/// ordered by subgroup (Core → Extensions → Misc), then least covered first,
/// then largest first.
/// </summary>
[FlowthruStep]
public static class BuildMethodHitSummaryStep
{
  public static Func<
    (IEnumerable<PackageCoverageReport>, IEnumerable<ProjectManifestEntry>),
    IEnumerable<MethodHitSummaryRow>
  > Create()
  {
    return inputs =>
    {
      var (reports, manifest) = inputs;
      return Order(Flatten(reports, manifest).Select(m => m.Row));
    };
  }

  /// <summary>One row per method, with the entries that ran it and its name-only id.</summary>
  internal static IEnumerable<(
    MethodHitSummaryRow Row,
    string NameId,
    IReadOnlyList<string> Entries
  )> Flatten(IEnumerable<PackageCoverageReport> reports, IEnumerable<ProjectManifestEntry> manifest)
  {
    var subgroupOf = manifest
      .Where(e => e.ProjectType == "Library")
      .ToDictionary(e => e.AssemblyName, e => e.Subgroup, StringComparer.Ordinal);

    foreach (var pkg in reports)
    foreach (var ns in pkg.Namespaces)
    foreach (var cls in ns.Classes)
    foreach (var m in cls.Methods)
    {
      var row = new MethodHitSummaryRow
      {
        RunId = pkg.RunId,
        Id = BuildId(ns.Namespace, cls.ClassName, m.MethodSignature),
        Library = pkg.Package,
        Subgroup = subgroupOf.GetValueOrDefault(pkg.Package, string.Empty),
        SourceFile = m.SourceFile ?? string.Empty,
        Overloads = 1,
        UncoveredOverloads = m.CoveredLines == 0 ? 1 : 0,
        LineCount = m.LineCount,
        CoveredLines = m.CoveredLines,
        CoveredPercent = CoverageDefinition.Percent(m.CoveredLines, m.LineCount),
        UnitCoveredLines = m.UnitCoveredLines,
        UnitPercent = CoverageDefinition.Percent(m.UnitCoveredLines, m.LineCount),
        BranchesValid = m.BranchesValid,
        CombinedBranchesCovered = m.CombinedBranchesCovered,
        BranchPercent = CoverageDefinition.Percent(m.CombinedBranchesCovered, m.BranchesValid),
        CoveringEntries = m.TestProjects.Count(p => p.CoveredLines > 0),
      };
      yield return (
        row,
        BuildId(ns.Namespace, cls.ClassName, MethodName(m.MethodSignature)),
        m.TestProjects.Where(p => p.CoveredLines > 0).Select(p => p.TestProjectName).ToList()
      );
    }
  }

  /// <summary>Subgroup (Core → Extensions → Misc), then least covered, then largest, then id.</summary>
  internal static IEnumerable<MethodHitSummaryRow> Order(IEnumerable<MethodHitSummaryRow> rows) =>
    rows.OrderBy(r => SubgroupOrder.GetValueOrDefault(r.Subgroup, int.MaxValue))
      .ThenBy(r => r.CoveredPercent ?? double.MaxValue)
      .ThenByDescending(r => r.LineCount)
      .ThenBy(r => r.Id, StringComparer.Ordinal);

  private static readonly Dictionary<string, int> SubgroupOrder =
    new(StringComparer.Ordinal)
    {
      ["Core"] = 0,
      ["Extensions"] = 1,
      ["Misc"] = 2,
    };

  /// <summary>The method name without its signature or ordinal: <c>Bar(int)</c>, <c>Bar#4</c> → <c>Bar</c>.</summary>
  internal static string MethodName(string methodSignature)
  {
    var cut = methodSignature.IndexOfAny(['(', '#']);
    return cut >= 0 ? methodSignature[..cut] : methodSignature;
  }

  internal static string BuildId(string ns, string? className, string method) =>
    (string.IsNullOrEmpty(ns), string.IsNullOrEmpty(className)) switch
    {
      (true, true) => method,
      (false, true) => $"{ns}.{method}",
      (true, false) => $"{className}.{method}",
      _ => $"{ns}.{className}.{method}",
    };

#if FUNIT_ENABLED
  /// <summary>FUnit tests for <see cref="BuildMethodHitSummaryStep"/>.</summary>
  public class Tests : FUnitContext
  {
    internal static ProjectManifestEntry Manifest(string assemblyName, string subgroup) =>
      new()
      {
        AssemblyName = assemblyName,
        ProjectType = "Library",
        Subgroup = subgroup,
        Csproj = "x.csproj",
        ProjectDir = "x/",
        InSolution = true,
        HasCode = true,
        CoverageExpected = false,
        Measured = false,
        DeclaredSkip = "",
        StagedMode = "single-run",
        LibraryDependents = 0,
        NoDataReason = "",
      };

    internal static List<PackageCoverageReport> Reports(params LineFact[] facts) =>
      BuildMethodCoverageStep.Create()(facts).ToList();

    private static LineFact Fact(
      string cls,
      string method,
      int line,
      string coveredBy = "",
      string signature = "()",
      string library = "Pkg"
    ) => BuildMethodCoverageStep.Tests.Fact(cls, method, line, coveredBy, signature, library);

    private List<MethodHitSummaryRow> Run(
      LineFact[] facts,
      params ProjectManifestEntry[] manifest
    ) => Invoke(BuildMethodHitSummaryStep.Create(), (Reports(facts), manifest)).ToList();

    /// <summary>Coverage is the fraction of the method's lines run, with unit coverage beside it.</summary>
    [FUnitStepTest(typeof(BuildMethodHitSummaryStep))]
    public void Row_CarriesFractionsOfTheMethodsLines()
    {
      var row = Run(
          [
            Fact("Pkg.Ns.Foo", "Bar", 1, "Pkg.Tests"),
            Fact("Pkg.Ns.Foo", "Bar", 2, "Ex"),
            Fact("Pkg.Ns.Foo", "Bar", 3),
            Fact("Pkg.Ns.Foo", "Bar", 4),
          ],
          Manifest("Pkg", "Core")
        )
        .Single();

      Assert.That(row.Id, Is.EqualTo("Pkg.Ns.Foo.Bar()"));
      Assert.That(
        (
          row.LineCount,
          row.CoveredLines,
          row.CoveredPercent,
          row.UnitCoveredLines,
          row.UnitPercent
        ),
        Is.EqualTo((4, 2, (double?)50.0, 1, (double?)25.0))
      );
      Assert.That(
        (row.CoveringEntries, row.Overloads, row.UncoveredOverloads, row.Subgroup),
        Is.EqualTo((2, 1, 0, "Core"))
      );
      Assert.That(row.BranchPercent, Is.Null);
    }

    /// <summary>A method no entry ran counts as one uncovered overload.</summary>
    [FUnitStepTest(typeof(BuildMethodHitSummaryStep))]
    public void UncoveredMethod_IsAnUncoveredOverload()
    {
      var row = Run([Fact("Pkg.Foo", "Bar", 1)], Manifest("Pkg", "Core")).Single();

      Assert.That((row.CoveredPercent, row.UncoveredOverloads), Is.EqualTo(((double?)0.0, 1)));
    }

    /// <summary>Subgroup first, then least covered, then largest.</summary>
    [FUnitStepTest(typeof(BuildMethodHitSummaryStep))]
    public void Output_IsSortedBySubgroupThenLeastCoveredThenLargest()
    {
      var rows = Run(
        [
          Fact("Ext.Foo", "Half", 1, "X", library: "Ext"),
          Fact("Ext.Foo", "Half", 2, library: "Ext"),
          Fact("Pkg.Foo", "Covered", 1, "X"),
          Fact("Pkg.Foo", "SmallCold", 5),
          Fact("Pkg.Foo", "BigCold", 10),
          Fact("Pkg.Foo", "BigCold", 11),
        ],
        Manifest("Pkg", "Core"),
        Manifest("Ext", "Extensions")
      );

      Assert.That(
        rows.Select(r => r.Id),
        Is.EqualTo(
          new[]
          {
            "Pkg.Foo.BigCold()",
            "Pkg.Foo.SmallCold()",
            "Pkg.Foo.Covered()",
            "Ext.Foo.Half()",
          }
        )
      );
    }
  }
#endif
}
