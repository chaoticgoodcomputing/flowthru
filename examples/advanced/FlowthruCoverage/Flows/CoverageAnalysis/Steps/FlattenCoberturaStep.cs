using Flowthru.Data.Storage;
using Flowthru.Step;
using FlowthruCoverage.Data._01_Raw.Schemas;
using FlowthruCoverage.Data._02_Intermediate.Schemas;
#if FUNIT_ENABLED
using Flowthru.Step.Testing;
#endif

namespace FlowthruCoverage.Flows.Coverage.Steps;

/// <summary>
/// Flattens the staged reports into one row per instrumented method line per
/// entry, keyed by repo-relative path and carrying run, commit and declared
/// target. Assemblies a test loaded but never ran (zero-hit, not its target)
/// are dropped and recorded in <c>DroppedCoverage</c>, and so is the target of
/// an entry whose target has no code (its accepted empty report has no XML).
/// </summary>
[FlowthruStep]
public static class FlattenCoberturaStep
{
  /// <summary>Why a package's rows were not kept.</summary>
  public const string ZeroHitNonTarget = "zero-hit-non-target";

  /// <summary>Why an entry measures nothing of its target.</summary>
  public const string TargetHasNoCode = "target-has-no-code";

  public static Func<
    (
      DirectoryOf<CoberturaReport>,
      IEnumerable<CoverageEntryRow>,
      IEnumerable<CoveragePackageRow>,
      IEnumerable<SrcInventoryEntry>
    ),
    (IEnumerable<LineCoverageRow>, IEnumerable<DroppedCoverageRow>)
  > Create()
  {
    return inputs =>
    {
      var (reports, entryRows, packageRows, inventoryRows) = inputs;
      var owners = inventoryRows.ToDictionary(i => i.RepoPath, i => i.AssemblyName, StringComparer.Ordinal);
      var dropped = packageRows
        .Where(p => !p.IsTarget && p.ZeroHit)
        .Select(p => (p.Entry, p.Package))
        .ToHashSet();
      var byFile = reports.ToDictionary(kv => Path.GetFileName(kv.Key), kv => kv.Value, StringComparer.Ordinal);
      var entries = entryRows.Where(e => e.Status == "ok").ToList();

      var rows = new List<LineCoverageRow>();
      foreach (var entry in entries.Where(e => e.XmlFile.Length > 0))
      {
        var report = byFile[entry.XmlFile];
        foreach (var pkg in report.Packages.Where(p => !dropped.Contains((entry.Name, p.Name))))
        foreach (var cls in pkg.Classes)
        {
          var repoPath = CoberturaPaths.RepoPath(entry.SourceDir, cls.Filename)!;
          var owner = owners.GetValueOrDefault(repoPath, "");
          foreach (var method in cls.Methods)
          foreach (var line in method.Lines)
          {
            var (branchesCovered, branchesValid) = CoberturaPaths.Branches(line.ConditionCoverage);
            rows.Add(
              new LineCoverageRow
              {
                RunId = entry.RunId,
                CommitSha = entry.CommitSha,
                TestProject = entry.Name,
                EntryKind = entry.Kind,
                TargetAssembly = entry.TargetAssembly,
                SrcPackage = pkg.Name,
                IsTargetPackage = pkg.Name == entry.TargetAssembly,
                FileOwner = owner,
                RepoPath = repoPath,
                ClassName = cls.Name,
                MethodName = method.Name,
                MethodSignature = method.Signature,
                LineNumber = line.Number,
                Covered = line.Hits > 0,
                BranchesCovered = branchesCovered,
                BranchesValid = branchesValid,
              }
            );
          }
        }
      }

      var runOf = entries.ToDictionary(e => e.Name, e => e.RunId, StringComparer.Ordinal);
      var drops = packageRows
        .Where(p => dropped.Contains((p.Entry, p.Package)) && runOf.ContainsKey(p.Entry))
        .Select(p => new DroppedCoverageRow
        {
          RunId = p.RunId,
          TestProject = p.Entry,
          SrcPackage = p.Package,
          Reason = ZeroHitNonTarget,
          Lines = p.LinesValid,
          Files = p.Files,
        })
        .Concat(
          entries
            .Where(e => e.TargetState == TargetHasNoCode)
            .Select(e => new DroppedCoverageRow
            {
              RunId = e.RunId,
              TestProject = e.Name,
              SrcPackage = e.TargetAssembly,
              Reason = TargetHasNoCode,
              Lines = 0,
              Files = 0,
            })
        )
        .OrderBy(d => d.TestProject, StringComparer.Ordinal)
        .ThenBy(d => d.SrcPackage, StringComparer.Ordinal)
        .ToList();

      return (rows, drops);
    };
  }

#if FUNIT_ENABLED
  /// <summary>FUnit tests for <see cref="FlattenCoberturaStep"/>.</summary>
  public class Tests : FUnitContext
  {
    private static CoberturaClass Class(string name, string file, string method, params (int Line, int Hits, string Cond)[] lines) =>
      new()
      {
        Name = name,
        Filename = file,
        Methods =
        [
          new CoberturaMethod
          {
            Name = method,
            Signature = "()",
            Lines = lines
              .Select(l => new CoberturaLine { Number = l.Line, Hits = l.Hits, ConditionCoverage = l.Cond })
              .ToList(),
          },
        ],
      };

    private static CoveragePackageRow Package(string name, bool target, bool zeroHit, int lines = 1) =>
      new()
      {
        RunId = "lib",
        Entry = "Pkg.Tests",
        Package = name,
        IsTarget = target,
        ZeroHit = zeroHit,
        LinesValid = lines,
        LinesCovered = zeroHit ? 0 : lines,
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
        InSource = true,
        ReportedMaxLine = 5,
      },
      new()
      {
        AssemblyName = "Peer",
        RelativePath = "B.cs",
        TotalLines = 20,
        RepoPath = "src/core/Peer/B.cs",
        ExcludedByFile = "",
        ExcludeAttributes = "",
        InSource = true,
        ReportedMaxLine = 5,
      },
    ];

    private (List<LineCoverageRow> Rows, List<DroppedCoverageRow> Drops) Flatten(
      CoberturaReport report,
      CoverageEntryRow entry,
      params CoveragePackageRow[] packages
    )
    {
      var (rows, drops) = Invoke(
        FlattenCoberturaStep.Create(),
        (
          new DirectoryOf<CoberturaReport>(
            new Dictionary<string, CoberturaReport> { ["/staged/coverage/Pkg.Tests.xml"] = report }
          ),
          (IEnumerable<CoverageEntryRow>)[entry],
          (IEnumerable<CoveragePackageRow>)packages,
          (IEnumerable<SrcInventoryEntry>)Inventory
        )
      );
      return (rows.ToList(), drops.ToList());
    }

    private static CoverageEntryRow Entry => Data.Catalog.Fixtures.Entry() with { SourceDir = "src/core/" };

    [FUnitStepTest(typeof(FlattenCoberturaStep))]
    public void Rows_AreKeyedByRepoPath_AndCarryRunAndCommit()
    {
      var report = new CoberturaReport
      {
        Sources = ["/repo/src/core/"],
        Packages = [new CoberturaPackage { Name = "Pkg", Classes = [Class("Pkg.A", "Pkg/A.cs", "M", (3, 2, "50% (1/2)"))] }],
      };

      var row = Flatten(report, Entry, Package("Pkg", target: true, zeroHit: false)).Rows.Single();

      Assert.That(row.RepoPath, Is.EqualTo("src/core/Pkg/A.cs"));
      Assert.That(row.FileOwner, Is.EqualTo("Pkg"));
      Assert.That(row.CommitSha, Is.EqualTo(Data.Catalog.Fixtures.Commit));
      Assert.That(row.RunId, Is.EqualTo("lib"));
      Assert.That(row.TargetAssembly, Is.EqualTo("Pkg"));
      Assert.That(row.IsTargetPackage, Is.True);
      Assert.That((row.BranchesCovered, row.BranchesValid), Is.EqualTo((1, 2)));
    }

    [FUnitStepTest(typeof(FlattenCoberturaStep))]
    public void ZeroHitPeer_IsDropped_AndRecorded()
    {
      var report = new CoberturaReport
      {
        Sources = ["/repo/src/core/"],
        Packages =
        [
          new CoberturaPackage { Name = "Pkg", Classes = [Class("Pkg.A", "Pkg/A.cs", "M", (3, 1, ""))] },
          new CoberturaPackage { Name = "Peer", Classes = [Class("Peer.B", "Peer/B.cs", "N", (5, 0, ""))] },
        ],
      };

      var (rows, drops) = Flatten(
        report,
        Entry,
        Package("Pkg", target: true, zeroHit: false),
        Package("Peer", target: false, zeroHit: true)
      );

      Assert.That(rows.Select(r => r.SrcPackage), Is.EqualTo(new[] { "Pkg" }));
      Assert.That(drops.Single().SrcPackage, Is.EqualTo("Peer"));
      Assert.That(drops.Single().Reason, Is.EqualTo(FlattenCoberturaStep.ZeroHitNonTarget));
    }

    [FUnitStepTest(typeof(FlattenCoberturaStep))]
    public void HitPeer_IsKept_AsNonTarget()
    {
      var report = new CoberturaReport
      {
        Sources = ["/repo/src/core/"],
        Packages = [new CoberturaPackage { Name = "Peer", Classes = [Class("Peer.B", "Peer/B.cs", "N", (5, 1, ""))] }],
      };

      var (rows, drops) = Flatten(report, Entry, Package("Peer", target: false, zeroHit: false));

      Assert.That(rows.Single().IsTargetPackage, Is.False);
      Assert.That(rows.Single().FileOwner, Is.EqualTo("Peer"));
      Assert.That(drops, Is.Empty);
    }

    [FUnitStepTest(typeof(FlattenCoberturaStep))]
    public void LinkedSource_IsOwnedByItsProject_NotTheAssembly()
    {
      var report = new CoberturaReport
      {
        Sources = ["/repo/src/core/"],
        Packages = [new CoberturaPackage { Name = "Pkg", Classes = [Class("Pkg.B", "Peer/B.cs", "N", (5, 1, ""))] }],
      };

      var row = Flatten(report, Entry, Package("Pkg", target: true, zeroHit: false)).Rows.Single();

      Assert.That((row.SrcPackage, row.FileOwner), Is.EqualTo(("Pkg", "Peer")));
    }
  }
#endif
}
