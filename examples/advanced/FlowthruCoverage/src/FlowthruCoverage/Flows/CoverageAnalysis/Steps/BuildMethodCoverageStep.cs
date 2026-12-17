using Flowthru.Step;
using FlowthruCoverage.Catalogs._03_Primary.Schemas;
#if FUNIT_ENABLED
using Flowthru.Step.Testing;
#endif

namespace FlowthruCoverage.Flows.Coverage.Steps;

/// <summary>
/// Builds the nested method coverage report (library → namespace → class →
/// method) from the canonical <see cref="LineFact"/> table. A method's coverage
/// is a count of its coverable lines (<see cref="CoverageDefinition"/>), never
/// whether one line ran; compiler-generated bodies are already folded in.
/// </summary>
[FlowthruStep]
public static class BuildMethodCoverageStep
{
  public static Func<IEnumerable<LineFact>, IEnumerable<PackageCoverageReport>> Create()
  {
    return facts =>
      facts
        .GroupBy(f => f.Library, StringComparer.Ordinal)
        .OrderBy(g => g.Key, StringComparer.Ordinal)
        .Select(library => new PackageCoverageReport
        {
          RunId = library.First().RunId,
          Package = library.Key,
          Namespaces = library
            .GroupBy(f => f.OwnerClass, StringComparer.Ordinal)
            .Select(g =>
            {
              var (ns, shortClass) = SplitClassName(g.Key);
              return (Namespace: ns, ShortClass: shortClass, Lines: g);
            })
            .GroupBy(t => t.Namespace, StringComparer.Ordinal)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(ns => new NamespaceCoverage
            {
              Namespace = ns.Key,
              Classes = ns.GroupBy(t => t.ShortClass, StringComparer.Ordinal)
                .OrderBy(g => g.Key, StringComparer.Ordinal)
                .Select(cls => new ClassCoverage
                {
                  ClassName = string.IsNullOrEmpty(cls.Key) ? null : cls.Key,
                  Methods = cls.SelectMany(t => t.Lines)
                    .GroupBy(f => (f.OwnerMethod, f.OwnerSignature))
                    .OrderBy(g => g.Key.OwnerMethod, StringComparer.Ordinal)
                    .ThenBy(g => g.Key.OwnerSignature, StringComparer.Ordinal)
                    .Select(Method)
                    .ToList(),
                })
                .ToList(),
            })
            .ToList(),
        });
  }

  private static MethodCoverage Method(
    IGrouping<(string OwnerMethod, string OwnerSignature), LineFact> method
  )
  {
    var lines = method.ToList();
    var c = CoverageDefinition.Count(lines);
    return new MethodCoverage
    {
      MethodSignature = method.Key.OwnerMethod + method.Key.OwnerSignature,
      SourceFile = lines[0].RepoPath,
      LineCount = c.Lines,
      CoveredLines = c.Combined,
      UnitCoveredLines = c.Unit,
      IntegrationCoveredLines = c.Integration,
      PeerCoveredLines = c.Peer,
      BranchesValid = c.BranchesValid,
      UnitBranchesCovered = c.UnitBranches,
      CombinedBranchesCovered = c.CombinedBranches,
      TestProjects = lines
        .SelectMany(f => CoverageDefinition.Entries(f.CoveredBy))
        .GroupBy(e => e, StringComparer.Ordinal)
        .OrderBy(g => g.Key, StringComparer.Ordinal)
        .Select(g => new TestProjectHits { TestProjectName = g.Key, CoveredLines = g.Count() })
        .ToList(),
    };
  }

  /// <summary>
  /// Splits a fully-qualified class name into (namespace, short class name):
  /// <c>Flowthru.Data.Storage.EFCore.Internal.EFCoreBulk</c> →
  /// (<c>Flowthru.Data.Storage.EFCore.Internal</c>, <c>EFCoreBulk</c>).
  /// </summary>
  private static (string Namespace, string ShortClassName) SplitClassName(string fullyQualified)
  {
    var lastDot = fullyQualified.LastIndexOf('.');
    return lastDot >= 0
      ? (fullyQualified[..lastDot], fullyQualified[(lastDot + 1)..])
      : (string.Empty, fullyQualified);
  }

#if FUNIT_ENABLED
  /// <summary>FUnit tests for <see cref="BuildMethodCoverageStep"/>.</summary>
  public class Tests : FUnitContext
  {
    /// <summary>
    /// A line of <paramref name="cls"/> run by the entries in <paramref name="coveredBy"/>:
    /// <c>{library}.Tests</c> is the unit entry, a name starting <c>Ex</c> an example,
    /// anything else a peer.
    /// </summary>
    internal static LineFact Fact(
      string cls,
      string method,
      int line,
      string coveredBy = "",
      string signature = "()",
      string library = "Pkg",
      int branchesValid = 0,
      int unitBranches = 0
    )
    {
      var entries = CoverageDefinition.Entries(coveredBy);
      var unit = entries.Contains(library + ".Tests");
      return new()
      {
        RunId = "lib",
        Library = library,
        RepoPath = $"src/{library}/{cls.Split('.').Last()}.cs",
        RelativePath = $"{cls.Split('.').Last()}.cs",
        LineNumber = line,
        OwnerClass = cls,
        OwnerMethod = method,
        OwnerSignature = signature,
        CompilerGenerated = false,
        Assemblies = library,
        UnitEntry = library + ".Tests",
        UnitCovered = unit,
        IntegrationEntries = entries.Count(e => e.StartsWith("Ex", StringComparison.Ordinal)),
        PeerEntries = entries.Count(e =>
          e != library + ".Tests" && !e.StartsWith("Ex", StringComparison.Ordinal)
        ),
        BranchesValid = branchesValid,
        UnitBranchesCovered = unitBranches,
        IntegrationBranchesCovered = 0,
        PeerBranchesCovered = 0,
        CoveredBy = coveredBy,
      };
    }

    private MethodCoverage Single(params LineFact[] facts) =>
      Invoke(BuildMethodCoverageStep.Create(), facts)
        .Single()
        .Namespaces.Single()
        .Classes.Single()
        .Methods.Single();

    [FUnitStepTest(typeof(BuildMethodCoverageStep))]
    public void EmptyInput_YieldsEmptyOutput() =>
      Assert.That(Invoke(BuildMethodCoverageStep.Create(), Enumerable.Empty<LineFact>()), Is.Empty);

    /// <summary>
    /// A method's coverage counts its lines: one hit on the first line doesn't make
    /// it covered, and a miss on the first line doesn't make it uncovered.
    /// </summary>
    [FUnitStepTest(typeof(BuildMethodCoverageStep))]
    public void Coverage_IsAFractionOfTheMethodsLines_NotItsFirstLine()
    {
      var m = Single(
        Fact("Pkg.Foo", "Bar", 10),
        Fact("Pkg.Foo", "Bar", 11, "Pkg.Tests"),
        Fact("Pkg.Foo", "Bar", 12, "Pkg.Tests|Ex")
      );

      Assert.That(
        (m.LineCount, m.CoveredLines, m.UnitCoveredLines, m.IntegrationCoveredLines),
        Is.EqualTo((3, 2, 2, 1))
      );
    }

    /// <summary>Each entry's row counts the method's lines it ran.</summary>
    [FUnitStepTest(typeof(BuildMethodCoverageStep))]
    public void TestProjects_CountTheLinesEachEntryRan()
    {
      var m = Single(Fact("Pkg.Foo", "Bar", 1, "A|B"), Fact("Pkg.Foo", "Bar", 2, "B"));
      Assert.That((m.CoveredLines, m.PeerCoveredLines), Is.EqualTo((2, 2)));

      Assert.That(
        m.TestProjects.Select(t => (t.TestProjectName, t.CoveredLines)),
        Is.EqualTo(new[] { ("A", 1), ("B", 2) })
      );
    }

    /// <summary>Branch counts are summed over the method's lines.</summary>
    [FUnitStepTest(typeof(BuildMethodCoverageStep))]
    public void Branches_AreSummedOverLines()
    {
      var m = Single(
        Fact("Pkg.Foo", "Bar", 1, "Pkg.Tests", branchesValid: 2, unitBranches: 1),
        Fact("Pkg.Foo", "Bar", 2, branchesValid: 4)
      );

      Assert.That(
        (m.BranchesValid, m.UnitBranchesCovered, m.CombinedBranchesCovered),
        Is.EqualTo((6, 1, 1))
      );
    }

    /// <summary>Overloads, async bodies and ordinal bodies are separate methods, named by their signature.</summary>
    [FUnitStepTest(typeof(BuildMethodCoverageStep))]
    public void Signatures_SeparateOverloads()
    {
      var methods = Invoke(
          BuildMethodCoverageStep.Create(),
          new[]
          {
            Fact("Pkg.Foo", "Bar", 1, signature: "(int)"),
            Fact("Pkg.Foo", "Bar", 5, signature: "(string)"),
            Fact("Pkg.Foo", "Bar", 9, signature: "#4"),
            Fact("Pkg.Foo", "RunAsync", 20, signature: ""),
          }
        )
        .Single()
        .Namespaces.Single()
        .Classes.Single()
        .Methods.Select(m => m.MethodSignature);

      Assert.That(methods, Is.EqualTo(new[] { "Bar#4", "Bar(int)", "Bar(string)", "RunAsync" }));
    }

    /// <summary>The class name splits into namespace and short name; the file passes through.</summary>
    [FUnitStepTest(typeof(BuildMethodCoverageStep))]
    public void ClassName_SplitsIntoNamespaceAndShortClass()
    {
      var report = Invoke(BuildMethodCoverageStep.Create(), new[] { Fact("Pkg.Sub.Foo", "Bar", 1) })
        .Single();
      var ns = report.Namespaces.Single();

      Assert.That(
        (report.Package, ns.Namespace, ns.Classes.Single().ClassName),
        Is.EqualTo(("Pkg", "Pkg.Sub", "Foo"))
      );
      Assert.That(ns.Classes.Single().Methods.Single().SourceFile, Is.EqualTo("src/Pkg/Foo.cs"));
    }
  }
#endif
}
