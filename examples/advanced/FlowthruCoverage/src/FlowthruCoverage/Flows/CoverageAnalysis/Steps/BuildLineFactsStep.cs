using Flowthru.Step;
using FlowthruCoverage.Catalogs._01_Raw.Schemas;
using FlowthruCoverage.Catalogs._02_Intermediate.Schemas;
using FlowthruCoverage.Catalogs._03_Primary.Schemas;
#if FUNIT_ENABLED
using Flowthru.Step.Testing;
#endif

namespace FlowthruCoverage.Flows.Coverage.Steps;

/// <summary>
/// Builds the canonical fact table: one <see cref="LineFact"/> per coverable line
/// of each library, with whether its unit entry ran it, how many example and
/// peer entries did, and the entries
/// that ran it (see <see cref="CoverageDefinition"/>). Also writes, for each
/// library's unit entry, the run manifest's count of its target assembly and
/// the linked-source lines that count leaves to another library, so the report
/// can prove its unit figures against the runner's.
/// </summary>
/// <remarks>
/// <para>
/// A library's unit entry is the counted test project whose declared target
/// (from the run manifest) is the library; there is at most one. A stale one
/// is no unit entry: the library's unit coverage is then not measured. A line is
/// unit-covered only when that entry ran it in the library's own assembly; its
/// runs of another assembly's copy of a linked file are peer coverage.
/// </para>
/// <para>
/// Lines are keyed by (owner, repo path, line), so a linked source counts once,
/// under the library that owns its file, whichever assemblies compiled it.
/// </para>
/// </remarks>
[FlowthruStep]
public static class BuildLineFactsStep
{
  public static Func<
    (
      CoverageRunRecord,
      IEnumerable<MethodLineRow>,
      IEnumerable<CoverageEntryRow>,
      IEnumerable<ProjectManifestEntry>,
      IEnumerable<SrcInventoryEntry>
    ),
    (IEnumerable<LineFact>, IEnumerable<UnitReconciliationRow>)
  > Create()
  {
    return inputs =>
    {
      var (run, input, entryRows, manifest, inventory) = inputs;
      var rows = input.ToList();
      var libraries = manifest
        .Where(p => p.ProjectType == "Library")
        .Select(p => p.AssemblyName)
        .ToHashSet(StringComparer.Ordinal);
      var entries = entryRows.Where(CoverageDefinition.Counts).ToList();
      var unitEntries = UnitEntries(entries, libraries);
      var unitOf = unitEntries.ToDictionary(
        kv => kv.Key,
        kv => kv.Value.Name,
        StringComparer.Ordinal
      );
      var relative = inventory.ToDictionary(
        i => i.RepoPath,
        i => i.RelativePath,
        StringComparer.Ordinal
      );
      var ownerOf = inventory.ToDictionary(
        i => i.RepoPath,
        i => i.AssemblyName,
        StringComparer.Ordinal
      );
      var runId = run.StagedId;

      var facts = rows.Where(r => libraries.Contains(r.FileOwner))
        .GroupBy(r => (r.FileOwner, r.RepoPath, r.LineNumber))
        .Select(g =>
          Fact(
            runId,
            g.Key.FileOwner,
            relative.GetValueOrDefault(g.Key.RepoPath, g.Key.RepoPath),
            unitOf.GetValueOrDefault(g.Key.FileOwner, ""),
            g.ToList()
          )
        )
        .OrderBy(f => f.Library, StringComparer.Ordinal)
        .ThenBy(f => f.RepoPath, StringComparer.Ordinal)
        .ThenBy(f => f.LineNumber)
        .ToList();

      var linkedIn = rows.Where(r =>
          r.SrcPackage != r.FileOwner
          && unitOf.TryGetValue(r.SrcPackage, out var unit)
          && unit == r.TestProject
        )
        .GroupBy(r => r.SrcPackage, StringComparer.Ordinal)
        .ToDictionary(
          g => g.Key,
          g =>
          {
            var lines = g.GroupBy(r => (r.RepoPath, r.LineNumber)).ToList();
            return (Lines: lines.Count, Covered: lines.Count(l => l.Any(r => r.Covered)));
          },
          StringComparer.Ordinal
        );

      var reconciliation = unitEntries
        .OrderBy(kv => kv.Key, StringComparer.Ordinal)
        .Select(kv =>
        {
          var linked = linkedIn.GetValueOrDefault(kv.Key);
          return new UnitReconciliationRow
          {
            Library = kv.Key,
            UnitEntry = kv.Value.Name,
            ManifestLines = kv.Value.TargetLinesValid,
            ManifestCovered = kv.Value.TargetLinesCovered,
            LinkedInLines = linked.Lines,
            LinkedInCovered = linked.Covered,
            TestsNotRun = kv.Value.TestsNotRun,
            NotRunReasons = kv.Value.NotRunReasons,
            UnitDroppedFiles = kv
              .Value.DroppedPaths.Split(';', StringSplitOptions.RemoveEmptyEntries)
              .Count(p => ownerOf.GetValueOrDefault(p) == kv.Key),
          };
        })
        .ToList();

      return (facts, reconciliation);
    };
  }

  /// <summary>
  /// The unit entry of each library: the counted test project that declares it
  /// as its target. CoverageEntries' contract guarantees at most one per target.
  /// </summary>
  private static Dictionary<string, CoverageEntryRow> UnitEntries(
    IEnumerable<CoverageEntryRow> entries,
    HashSet<string> libraries
  )
  {
    var byTarget = entries
      .Where(e =>
        e.Kind == "project" && e.TargetState == "measured" && libraries.Contains(e.TargetAssembly)
      )
      .GroupBy(e => e.TargetAssembly, StringComparer.Ordinal);
    return byTarget.ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
  }

  private static LineFact Fact(
    string runId,
    string library,
    string relativePath,
    string unitEntry,
    List<MethodLineRow> rows
  )
  {
    var unit = false;
    var integration = new HashSet<string>(StringComparer.Ordinal);
    var peer = new HashSet<string>(StringComparer.Ordinal);
    int branchesValid = 0,
      unitBranches = 0,
      integrationBranches = 0,
      peerBranches = 0;
    var assemblies = new SortedSet<string>(StringComparer.Ordinal);
    var coveredBy = new SortedSet<string>(StringComparer.Ordinal);
    foreach (var r in rows)
    {
      assemblies.Add(r.SrcPackage);
      branchesValid = Math.Max(branchesValid, r.BranchesValid);
      if (r.Covered)
        coveredBy.Add(r.TestProject);
      if (r.EntryKind == "example")
      {
        if (r.Covered)
          integration.Add(r.TestProject);
        integrationBranches = Math.Max(integrationBranches, r.BranchesCovered);
      }
      else if (r.TestProject == unitEntry && r.SrcPackage == library)
      {
        unit |= r.Covered;
        unitBranches = Math.Max(unitBranches, r.BranchesCovered);
      }
      else
      {
        if (r.Covered)
          peer.Add(r.TestProject);
        peerBranches = Math.Max(peerBranches, r.BranchesCovered);
      }
    }
    // A report lists each line under one method; order makes the pick deterministic if it ever doesn't.
    var owner = rows.MinBy(
      r => (r.OwnerClass, r.OwnerMethod, r.OwnerSignature),
      OwnerOrder.Instance
    )!;
    return new LineFact
    {
      RunId = runId,
      Library = library,
      RepoPath = owner.RepoPath,
      RelativePath = relativePath,
      LineNumber = owner.LineNumber,
      OwnerClass = owner.OwnerClass,
      OwnerMethod = owner.OwnerMethod,
      OwnerSignature = owner.OwnerSignature,
      CompilerGenerated = rows.Any(r => r.IsCompilerGenerated),
      Assemblies = string.Join('|', assemblies),
      UnitEntry = unitEntry,
      UnitCovered = unit,
      IntegrationEntries = integration.Count,
      PeerEntries = peer.Count,
      BranchesValid = branchesValid,
      UnitBranchesCovered = unitBranches,
      IntegrationBranchesCovered = integrationBranches,
      PeerBranchesCovered = peerBranches,
      CoveredBy = string.Join('|', coveredBy),
    };
  }

  private sealed class OwnerOrder : IComparer<(string, string, string)>
  {
    public static readonly OwnerOrder Instance = new();

    public int Compare((string, string, string) x, (string, string, string) y)
    {
      var c = string.CompareOrdinal(x.Item1, y.Item1);
      if (c != 0)
        return c;
      c = string.CompareOrdinal(x.Item2, y.Item2);
      return c != 0 ? c : string.CompareOrdinal(x.Item3, y.Item3);
    }
  }

#if FUNIT_ENABLED
  /// <summary>FUnit tests for <see cref="BuildLineFactsStep"/>.</summary>
  public class Tests : FUnitContext
  {
    internal static MethodLineRow Row(
      string entry,
      string assembly,
      int line,
      int hits,
      string owner = "Pkg",
      string file = "src/core/Pkg/A.cs",
      int branchesValid = 0,
      int branchesCovered = 0,
      string method = "M",
      bool generated = false
    ) =>
      new()
      {
        RunId = "lib",
        CommitSha = "c",
        TestProject = entry,
        EntryKind = entry.StartsWith("Ex", StringComparison.Ordinal) ? "example" : "project",
        TargetAssembly = entry.EndsWith(".Tests", StringComparison.Ordinal) ? entry[..^6] : "",
        SrcPackage = assembly,
        IsTargetPackage = entry == assembly + ".Tests",
        FileOwner = owner,
        RepoPath = file,
        OwnerClass = owner + ".A",
        OwnerMethod = method,
        OwnerSignature = "()",
        IsCompilerGenerated = generated,
        FoldedFromClass = owner + ".A",
        FoldedFromMethod = method,
        LineNumber = line,
        Covered = hits > 0,
        BranchesCovered = branchesCovered,
        BranchesValid = branchesValid,
      };

    internal static CoverageEntryRow Entry(
      string name,
      int targetLines = 0,
      int targetCovered = 0,
      int notRun = 0
    ) =>
      new()
      {
        RunId = "lib",
        RunStartedAt = "2026-12-13T01:39:23Z",
        RunScope = "full",
        CommitSha = "c",
        Tree = "t",
        StagedTree = "t",
        DroppedFiles = 0,
        DroppedPaths = "",
        Stale = false,
        StaleReason = "",
        BuildId = "b",
        StagedBuildId = "b",
        Kind = name.StartsWith("Ex", StringComparison.Ordinal) ? "example" : "project",
        Name = name,
        Csproj = "",
        ProjectType = name.StartsWith("Ex", StringComparison.Ordinal) ? "Example" : "LibraryTest",
        Status = "ok",
        Errors = "",
        Warnings = "",
        Filtered = false,
        Filter = "",
        NewerFailureRunId = "",
        NewerFailure = "",
        TargetAssembly = name.EndsWith(".Tests", StringComparison.Ordinal) ? name[..^6] : "",
        TargetProject = "",
        TargetHasCode = name.EndsWith(".Tests", StringComparison.Ordinal),
        TargetLinesValid = targetLines,
        TargetLinesCovered = targetCovered,
        TargetState =
          name.StartsWith("Ex", StringComparison.Ordinal) ? "example"
          : name.EndsWith(".Tests", StringComparison.Ordinal) ? "measured"
          : "no-mirror-target",
        ProfilerInitialized = true,
        EmptyReportAccepted = false,
        XmlFile = name + ".xml",
        XmlSha256 = "",
        LinesValid = 1,
        LinesCovered = 1,
        BranchesValid = 0,
        BranchesCovered = 0,
        SourceDir = "src/",
        TestsPassed = 1,
        TestsFailed = 0,
        TestsNotRun = notRun,
        NotRunReasons = notRun > 0 ? $"NotExecuted: tier off (x{notRun})" : "",
        DurationS = 1,
      };

    internal static ProjectManifestEntry Library(string name, bool hasCode = true) =>
      new()
      {
        AssemblyName = name,
        ProjectType = "Library",
        Subgroup = "Core",
        Csproj = $"src/core/{name}/{name}.csproj",
        ProjectDir = $"src/core/{name}/",
        InSolution = true,
        HasCode = hasCode,
        CoverageExpected = false,
        Measured = false,
        DeclaredSkip = "",
        StagedMode = "single-run",
        LibraryDependents = 0,
        NoDataReason = "",
      };

    internal static SrcInventoryEntry File(
      string owner,
      string relative,
      int lines = 50,
      string excludedByFile = "",
      string attributes = ""
    ) =>
      new()
      {
        AssemblyName = owner,
        RelativePath = relative,
        TotalLines = lines,
        RepoPath = $"src/core/{owner}/{relative}",
        ExcludedByFile = excludedByFile,
        ExcludeAttributes = attributes,
        InSource = true,
        ReportedMaxLine = 0,
      };

    private (List<LineFact> Facts, List<UnitReconciliationRow> Reconciliation) Build(
      MethodLineRow[] rows,
      CoverageEntryRow[] entries,
      params string[] libraries
    )
    {
      var (facts, reconciliation) = Invoke(
        BuildLineFactsStep.Create(),
        (
          Catalogs.Catalog.Fixtures.Record(),
          rows,
          entries,
          libraries.Select(l => Library(l)).ToArray(),
          new[] { File("Pkg", "A.cs"), File("Peer", "B.cs") }
        )
      );
      return (facts.ToList(), reconciliation.ToList());
    }

    [FUnitStepTest(typeof(BuildLineFactsStep))]
    public void Provenance_FollowsTheEntryThatRanTheLine()
    {
      var (facts, _) = Build(
        [
          Row("Pkg.Tests", "Pkg", 1, 2),
          Row("Ex", "Pkg", 2, 3),
          Row("Peer.Tests", "Pkg", 3, 4),
          Row("Pkg.Tests", "Pkg", 4, 0),
        ],
        [Entry("Pkg.Tests"), Entry("Ex"), Entry("Peer.Tests")],
        "Pkg",
        "Peer"
      );

      Assert.That(
        facts.Select(f =>
          (f.LineNumber, f.UnitCovered, f.IntegrationEntries, f.PeerEntries, f.CoveredBy)
        ),
        Is.EqualTo(
          new[]
          {
            (1, true, 0, 0, "Pkg.Tests"),
            (2, false, 1, 0, "Ex"),
            (3, false, 0, 1, "Peer.Tests"),
            (4, false, 0, 0, ""),
          }
        )
      );
      Assert.That(facts.All(f => f.UnitEntry == "Pkg.Tests"));
    }

    [FUnitStepTest(typeof(BuildLineFactsStep))]
    public void LinkedSource_IsOneLineOfItsOwner_AndTheOtherAssemblysTestsArePeers()
    {
      // Pkg's A.cs line 1 is compiled into Peer too; Peer.Tests runs it there.
      var (facts, reconciliation) = Build(
        [
          Row("Pkg.Tests", "Pkg", 1, 0),
          Row("Peer.Tests", "Peer", 1, 5),
          Row("Peer.Tests", "Peer", 9, 1, owner: "Peer", file: "src/core/Peer/B.cs"),
        ],
        [Entry("Pkg.Tests", 1, 0), Entry("Peer.Tests", 2, 2)],
        "Pkg",
        "Peer"
      );

      var linked = facts.Single(f => f.Library == "Pkg");
      Assert.That(
        (linked.Assemblies, linked.UnitCovered, linked.PeerEntries),
        Is.EqualTo(("Peer|Pkg", false, 1))
      );
      var peer = reconciliation.Single(r => r.Library == "Peer");
      Assert.That((peer.LinkedInLines, peer.LinkedInCovered), Is.EqualTo((1, 1)));
      Assert.That(reconciliation.Single(r => r.Library == "Pkg").LinkedInLines, Is.EqualTo(0));
    }

    [FUnitStepTest(typeof(BuildLineFactsStep))]
    public void Branches_UnitIsExact_OthersTakeTheBestEntry()
    {
      var (facts, _) = Build(
        [
          Row("Pkg.Tests", "Pkg", 1, 1, branchesValid: 4, branchesCovered: 1),
          Row("Ex", "Pkg", 1, 1, branchesValid: 4, branchesCovered: 2),
          Row("Ex2", "Pkg", 1, 1, branchesValid: 4, branchesCovered: 3),
        ],
        [Entry("Pkg.Tests"), Entry("Ex"), Entry("Ex2")],
        "Pkg"
      );

      var f = facts.Single();
      Assert.That(
        (f.BranchesValid, f.UnitBranchesCovered, f.IntegrationBranchesCovered),
        Is.EqualTo((4, 1, 3))
      );
      Assert.That(CoverageDefinition.CombinedBranches(f), Is.EqualTo(3));
    }

    [FUnitStepTest(typeof(BuildLineFactsStep))]
    public void Reconciliation_CarriesTheManifestCountsAndSkippedTests()
    {
      var (_, reconciliation) = Build(
        [Row("Pkg.Tests", "Pkg", 1, 1)],
        [Entry("Pkg.Tests", 7, 5, notRun: 3)],
        "Pkg"
      );

      var r = reconciliation.Single();
      Assert.That(
        (r.UnitEntry, r.ManifestLines, r.ManifestCovered, r.TestsNotRun),
        Is.EqualTo(("Pkg.Tests", 7, 5, 3))
      );
    }

    /// <summary>A stale unit entry is no unit entry, and its rows were never flattened.</summary>
    [FUnitStepTest(typeof(BuildLineFactsStep))]
    public void StaleUnitEntry_LeavesTheLibraryWithoutOne()
    {
      var (facts, reconciliation) = Build(
        [Row("Peer.Tests", "Pkg", 1, 1)],
        [
          Entry("Pkg.Tests", 7, 5) with
          {
            Stale = true,
            StaleReason = "1 file(s) changed since: src/core/Pkg/A.cs",
          },
          Entry("Peer.Tests"),
        ],
        "Pkg"
      );

      Assert.That((facts.Single().UnitEntry, reconciliation.Count), Is.EqualTo(("", 0)));
    }

    [FUnitStepTest(typeof(BuildLineFactsStep))]
    public void LineOfNoLibrary_IsNotAFact()
    {
      var (facts, _) = Build(
        [Row("Pkg.Tests", "Pkg", 1, 1, owner: "")],
        [Entry("Pkg.Tests")],
        "Pkg"
      );

      Assert.That(facts, Is.Empty);
    }
  }
#endif
}
