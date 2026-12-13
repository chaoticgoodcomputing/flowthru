using Flowthru.Data.Storage;
using Flowthru.Step;
using FlowthruCoverage.Data._01_Raw.Schemas;
using FlowthruCoverage.Data._02_Intermediate.Schemas;
#if FUNIT_ENABLED
using Flowthru.Step.Testing;
#endif

namespace FlowthruCoverage.Flows.Coverage.Steps;

/// <summary>
/// The second contract gate: reads the reports themselves and judges them
/// against the run manifest and the source tree. Its output is the whole
/// contract (the run-scope findings plus its own). Its checks fail the step
/// that loads it on any violation, so no analysis step reads a report that
/// breaks it.
/// </summary>
/// <remarks>
/// <list type="bullet">
///   <item><b>xml-reconciles</b>: every ok entry has its report and every
///   report an entry; each report's totals and per-assembly line counts match
///   what the coverage runner recorded when it wrote the report.</item>
///   <item><b>paths</b>: the report's source is the manifest's source directory;
///   every class file joins to a file under <c>src/</c> at the commit, owned
///   by a library, and no line is past its end.</item>
///   <item><b>same-build</b>: an assembly has the same instrumented lines in
///   every report that contains it. Different sets mean different builds.</item>
///   <item><b>collection</b>: the report instruments something and hits its
///   target (or, for an example, anything at all).</item>
/// </list>
/// </remarks>
[FlowthruStep]
public static class VerifyCoverageXmlStep
{
  /// <summary>Failing files listed per entry before the rest are summarised.</summary>
  private const int MaxPathFindingsPerEntry = 20;

  public static Func<
    (
      DirectoryOf<CoberturaReport>,
      IEnumerable<CoverageEntryRow>,
      IEnumerable<CoveragePackageRow>,
      IEnumerable<SrcInventoryEntry>,
      IEnumerable<ContractFinding>
    ),
    IEnumerable<ContractFinding>
  > Create()
  {
    return inputs =>
    {
      var (reports, entryRows, packageRows, inventoryRows, runScope) = inputs;
      var findings = runScope.ToList();
      void Add(string point, string subject, bool holds, string detail) =>
        findings.Add(
          new ContractFinding
          {
            Point = point,
            Subject = subject,
            Holds = holds,
            Detail = detail,
          }
        );

      var entries = entryRows.Where(e => e.Status == "ok").ToList();
      var packagesByEntry = packageRows.ToLookup(p => p.Entry, StringComparer.Ordinal);
      var inventory = inventoryRows.ToDictionary(i => i.RepoPath, StringComparer.Ordinal);
      var byFile = reports.ToDictionary(
        kv => Path.GetFileName(kv.Key),
        kv => kv.Value,
        StringComparer.Ordinal
      );

      // Instrumented (RepoPath, line) sets per assembly per report, for same-build.
      var instrumented = new Dictionary<string, List<(string Entry, HashSet<(string, int)> Lines)>>(
        StringComparer.Ordinal
      );

      foreach (var entry in entries)
      {
        if (!byFile.TryGetValue(entry.XmlFile, out var report))
        {
          Add(
            ContractPoints.XmlReconciles,
            entry.Name,
            false,
            $"the manifest lists report {entry.XmlFile}, but it isn't staged"
          );
          continue;
        }

        // ── xml-reconciles ───────────────────────────────────────────────
        var problems = new List<string>();
        if (report.LinesValid != entry.LinesValid || report.LinesCovered != entry.LinesCovered)
          problems.Add(
            $"report totals {report.LinesCovered}/{report.LinesValid}, manifest {entry.LinesCovered}/{entry.LinesValid}"
          );
        var recorded = packagesByEntry[entry.Name].ToDictionary(p => p.Package, StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var pkg in report.Packages)
        {
          seen.Add(pkg.Name);
          var lines = new Dictionary<(string, int), int>();
          foreach (var cls in pkg.Classes)
          foreach (var line in cls.Lines)
          {
            var key = (cls.Filename, line.Number);
            lines[key] = Math.Max(lines.GetValueOrDefault(key), line.Hits);
          }
          var valid = lines.Count;
          var covered = lines.Values.Count(h => h > 0);
          if (!recorded.TryGetValue(pkg.Name, out var r))
            problems.Add($"assembly {pkg.Name} is in the report but not the manifest");
          else if (r.LinesValid != valid || r.LinesCovered != covered)
            problems.Add(
              $"assembly {pkg.Name} has {covered}/{valid} lines, the manifest says {r.LinesCovered}/{r.LinesValid}"
            );
        }
        foreach (var missing in recorded.Keys.Where(k => !seen.Contains(k)))
          problems.Add($"assembly {missing} is in the manifest but not the report");
        Add(
          ContractPoints.XmlReconciles,
          entry.Name,
          problems.Count == 0,
          problems.Count == 0
            ? $"{report.Packages.Count} assemblies, {entry.LinesCovered}/{entry.LinesValid} lines, as recorded"
            : string.Join("; ", problems)
        );

        // ── paths ────────────────────────────────────────────────────────
        var source = report.Sources.Count == 1 ? report.Sources[0] : "";
        if (!CoberturaPaths.SourceMatches(source, entry.SourceDir))
        {
          Add(
            ContractPoints.Paths,
            entry.Name,
            false,
            $"report source '{string.Join(", ", report.Sources)}' is not the manifest's {entry.SourceDir}"
          );
          continue;
        }
        var pathProblems = new List<(string Subject, string Detail)>();
        var maxLine = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var pkg in report.Packages)
        {
          var set = new HashSet<(string, int)>();
          foreach (var cls in pkg.Classes)
          {
            var repoPath = CoberturaPaths.RepoPath(entry.SourceDir, cls.Filename);
            if (repoPath is null)
            {
              pathProblems.Add((cls.Filename, "is not a path under the report's source"));
              continue;
            }
            foreach (var line in cls.Lines)
            {
              set.Add((repoPath, line.Number));
              maxLine[repoPath] = Math.Max(maxLine.GetValueOrDefault(repoPath), line.Number);
            }
            if (cls.Lines.Count == 0)
              maxLine.TryAdd(repoPath, 0);
          }
          if (!instrumented.TryGetValue(pkg.Name, out var list))
            instrumented[pkg.Name] = list = [];
          list.Add((entry.Name, set));
        }
        foreach (var (repoPath, line) in maxLine)
        {
          if (!inventory.TryGetValue(repoPath, out var file))
            pathProblems.Add((repoPath, "is not a .cs file under src/ at the commit"));
          else if (file.AssemblyName.Length == 0)
            pathProblems.Add((repoPath, "is under src/ but no library project owns it"));
          else if (line > file.TotalLines)
            pathProblems.Add((repoPath, $"has a line {line}, but the file has {file.TotalLines}"));
        }
        if (pathProblems.Count == 0)
          Add(ContractPoints.Paths, entry.Name, true, $"{maxLine.Count} files resolve under {entry.SourceDir}");
        foreach (var (subject, detail) in pathProblems.Take(MaxPathFindingsPerEntry))
          Add(ContractPoints.Paths, $"{entry.Name}: {subject}", false, $"{subject} {detail}");
        if (pathProblems.Count > MaxPathFindingsPerEntry)
          Add(
            ContractPoints.Paths,
            entry.Name,
            false,
            $"{pathProblems.Count - MaxPathFindingsPerEntry} more files don't resolve"
          );

        // ── collection ───────────────────────────────────────────────────
        var target = report.Packages.FirstOrDefault(p => p.Name == entry.TargetAssembly);
        var targetHits = target?.Classes.SelectMany(c => c.Lines).Count(l => l.Hits > 0) ?? 0;
        var (ok, verdict) = entry switch
        {
          _ when report.LinesValid == 0 => (false, "the report instruments nothing (lines-valid 0)"),
          { TargetState: "measured" } when targetHits == 0 => (
            false,
            $"no line of its target {entry.TargetAssembly} was hit"
          ),
          { Kind: "example" } when report.LinesCovered == 0 => (false, "the example hit no library line"),
          { TargetState: "measured" } => (true, $"{targetHits} lines of {entry.TargetAssembly} hit"),
          _ => (true, $"{entry.TargetState}: {report.LinesCovered}/{report.LinesValid} lines hit"),
        };
        Add(ContractPoints.Collection, entry.Name, ok, verdict);
      }

      foreach (var file in byFile.Keys.Where(f => entries.All(e => e.XmlFile != f)))
        Add(ContractPoints.XmlReconciles, file, false, "staged report with no ok entry in the manifest");

      // ── same-build ─────────────────────────────────────────────────────
      foreach (var (package, reportsOfIt) in instrumented.OrderBy(kv => kv.Key, StringComparer.Ordinal))
      {
        var reference = reportsOfIt[0];
        var odd = reportsOfIt.FirstOrDefault(r => !r.Lines.SetEquals(reference.Lines));
        Add(
          ContractPoints.SameBuild,
          package,
          odd.Lines is null,
          odd.Lines is null
            ? $"{reference.Lines.Count} instrumented lines in each of {reportsOfIt.Count} reports"
            : $"{odd.Entry} instruments {odd.Lines.Count} lines, {reference.Entry} {reference.Lines.Count}: "
              + "the reports measured different builds"
        );
      }

      return findings;
    };
  }

#if FUNIT_ENABLED
  /// <summary>FUnit tests for <see cref="VerifyCoverageXmlStep"/>.</summary>
  public class Tests : FUnitContext
  {
    private static CoberturaReport Report(string source, params (string File, int Line, int Hits)[] lines)
    {
      var classes = lines
        .GroupBy(l => l.File)
        .Select(g => new CoberturaClass
        {
          Name = "Pkg.A",
          Filename = g.Key,
          Lines = g.Select(l => new CoberturaLine { Number = l.Line, Hits = l.Hits }).ToList(),
        })
        .ToList();
      return new CoberturaReport
      {
        Sources = [source],
        LinesValid = lines.Length,
        LinesCovered = lines.Count(l => l.Hits > 0),
        Packages = [new CoberturaPackage { Name = "Pkg", Classes = classes }],
      };
    }

    private static CoverageEntryRow Entry(string name, int valid, int covered) =>
      Data.Catalog.Fixtures.Entry(name) with
      {
        LinesValid = valid,
        LinesCovered = covered,
        TargetLinesValid = valid,
        TargetLinesCovered = covered,
      };

    private static CoveragePackageRow Package(string entry, int valid, int covered) =>
      new()
      {
        RunId = "lib",
        Entry = entry,
        Package = "Pkg",
        IsTarget = true,
        ZeroHit = covered == 0,
        LinesValid = valid,
        LinesCovered = covered,
        Files = 1,
        Classes = 1,
      };

    private static readonly SrcInventoryEntry[] Inventory =
    [
      new()
      {
        AssemblyName = "Pkg",
        RelativePath = "A.cs",
        TotalLines = 20,
        RepoPath = "src/core/Pkg/A.cs",
        ExcludedByFile = "",
        ExcludeAttributes = "",
      },
    ];

    private List<ContractFinding> Judge(
      IEnumerable<(string Name, CoberturaReport Report)> reports,
      IEnumerable<CoverageEntryRow> entries,
      IEnumerable<CoveragePackageRow> packages
    ) =>
      Invoke(
          VerifyCoverageXmlStep.Create(),
          (
            new DirectoryOf<CoberturaReport>(
              reports.ToDictionary(r => $"/staged/coverage/{r.Name}.xml", r => r.Report)
            ),
            entries,
            packages,
            (IEnumerable<SrcInventoryEntry>)Inventory,
            Enumerable.Empty<ContractFinding>()
          )
        )
        .ToList();

    private static List<ContractFinding> Broken(List<ContractFinding> findings) =>
      findings.Where(f => !f.Holds).ToList();

    [FUnitStepTest(typeof(VerifyCoverageXmlStep))]
    public void ConsistentReports_HoldEverywhere()
    {
      var report = Report("/repo/src/core/Pkg/", ("A.cs", 3, 1), ("A.cs", 4, 0));
      var findings = Judge(
        [("Pkg.Tests", report), ("Other.Tests", report)],
        [Entry("Pkg.Tests", 2, 1), Entry("Other.Tests", 2, 1)],
        [Package("Pkg.Tests", 2, 1), Package("Other.Tests", 2, 1)]
      );
      Assert.That(Broken(findings), Is.Empty);
      Assert.That(findings.Select(f => f.Point).Distinct(), Is.EquivalentTo(new[]
      {
        ContractPoints.XmlReconciles,
        ContractPoints.Paths,
        ContractPoints.Collection,
        ContractPoints.SameBuild,
      }));
    }

    [FUnitStepTest(typeof(VerifyCoverageXmlStep))]
    public void EditedReport_BreaksReconciliation()
    {
      var report = Report("/repo/src/core/Pkg/", ("A.cs", 3, 1), ("A.cs", 4, 1));
      var broken = Broken(Judge([("Pkg.Tests", report)], [Entry("Pkg.Tests", 2, 1)], [Package("Pkg.Tests", 2, 1)]));
      Assert.That(broken.Single().Point, Is.EqualTo(ContractPoints.XmlReconciles));
    }

    [FUnitStepTest(typeof(VerifyCoverageXmlStep))]
    public void MissingReport_BreaksReconciliation()
    {
      var broken = Broken(Judge([], [Entry("Pkg.Tests", 2, 1)], [Package("Pkg.Tests", 2, 1)]));
      Assert.That(broken.Single().Detail, Does.Contain("isn't staged"));
    }

    [FUnitStepTest(typeof(VerifyCoverageXmlStep))]
    public void FileNotAtCommit_BreaksPaths()
    {
      var report = Report("/repo/src/core/Pkg/", ("Gone.cs", 3, 1));
      var broken = Broken(Judge([("Pkg.Tests", report)], [Entry("Pkg.Tests", 1, 1)], [Package("Pkg.Tests", 1, 1)]));
      Assert.That(broken.Single().Point, Is.EqualTo(ContractPoints.Paths));
      Assert.That(broken.Single().Detail, Does.Contain("src/core/Pkg/Gone.cs"));
    }

    [FUnitStepTest(typeof(VerifyCoverageXmlStep))]
    public void LinePastEndOfFile_BreaksPaths()
    {
      var report = Report("/repo/src/core/Pkg/", ("A.cs", 21, 1));
      var broken = Broken(Judge([("Pkg.Tests", report)], [Entry("Pkg.Tests", 1, 1)], [Package("Pkg.Tests", 1, 1)]));
      Assert.That(broken.Single().Detail, Does.Contain("has a line 21, but the file has 20"));
    }

    [FUnitStepTest(typeof(VerifyCoverageXmlStep))]
    public void UrlFilename_BreaksPaths()
    {
      var report = Report("/repo/src/core/Pkg/", ("https://raw.githubusercontent.com/o/r/abc/src/core/Pkg/A.cs", 3, 1));
      var broken = Broken(Judge([("Pkg.Tests", report)], [Entry("Pkg.Tests", 1, 1)], [Package("Pkg.Tests", 1, 1)]));
      Assert.That(broken.Single().Point, Is.EqualTo(ContractPoints.Paths));
    }

    [FUnitStepTest(typeof(VerifyCoverageXmlStep))]
    public void DifferentInstrumentation_BreaksSameBuild()
    {
      var a = Report("/repo/src/core/Pkg/", ("A.cs", 3, 1), ("A.cs", 4, 0));
      var b = Report("/repo/src/core/Pkg/", ("A.cs", 3, 1));
      var broken = Broken(
        Judge(
          [("Pkg.Tests", a), ("Other.Tests", b)],
          [Entry("Pkg.Tests", 2, 1), Entry("Other.Tests", 1, 1)],
          [Package("Pkg.Tests", 2, 1), Package("Other.Tests", 1, 1)]
        )
      );
      Assert.That(broken.Single().Point, Is.EqualTo(ContractPoints.SameBuild));
    }

    [FUnitStepTest(typeof(VerifyCoverageXmlStep))]
    public void TargetNeverHit_BreaksCollection()
    {
      var report = Report("/repo/src/core/Pkg/", ("A.cs", 3, 0));
      var broken = Broken(Judge([("Pkg.Tests", report)], [Entry("Pkg.Tests", 1, 0)], [Package("Pkg.Tests", 1, 0)]));
      Assert.That(broken.Single().Point, Is.EqualTo(ContractPoints.Collection));
    }

    [FUnitStepTest(typeof(VerifyCoverageXmlStep))]
    public void SourceElsewhere_BreaksPaths()
    {
      var report = Report("/repo/src/core/Other/", ("A.cs", 3, 1));
      var broken = Broken(Judge([("Pkg.Tests", report)], [Entry("Pkg.Tests", 1, 1)], [Package("Pkg.Tests", 1, 1)]));
      Assert.That(broken.Single().Detail, Does.Contain("is not the manifest's src/core/Pkg/"));
    }
  }
#endif
}
