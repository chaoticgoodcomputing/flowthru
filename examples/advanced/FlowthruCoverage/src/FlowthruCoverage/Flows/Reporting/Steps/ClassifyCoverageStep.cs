using Flowthru.Step;
using FlowthruCoverage.Catalogs._01_Raw.Schemas;
using FlowthruCoverage.Catalogs._03_Primary.Schemas;
using FlowthruCoverage.Catalogs._04_Reporting.Schemas;
using FlowthruCoverage.Flows.Coverage.Steps;
#if FUNIT_ENABLED
using Flowthru.Step.Testing;
#endif

namespace FlowthruCoverage.Flows.Reporting.Steps;

/// <summary>
/// Lays out the heatmap: annotates each (entry, library) cell with its section
/// and subgroups, and adds grey ghost anchors for entries that measured
/// nothing, stale entries (in no total), test projects and examples with no
/// data, and libraries no report measured. Columns are paired with libraries
/// by each entry's declared target from the run manifest, never by name.
/// </summary>
/// <remarks>
/// Sections: <c>Library Tests</c> (a test project whose target is a library with
/// code), <c>Other Tests</c> (no target, or a target with no code) and
/// <c>Examples</c>; a test project with no data has no declared target to pair
/// by, so it sits in <c>Other Tests</c>. Rows are ordered section → target
/// subgroup → (for Library Tests) the target's count of library dependents,
/// most first → target (or entry) name → library, so each Library Tests column
/// lines up with its library on the Y axis, which the heatmap orders the same
/// way (subgroup, then dependents, most first, then name).
/// </remarks>
[FlowthruStep]
public static class ClassifyCoverageStep
{
  public static Func<
    (
      IEnumerable<PackageCoverageRow>,
      IEnumerable<CoverageEntryRow>,
      IEnumerable<ProjectManifestEntry>,
      IEnumerable<LibraryCoverageRow>
    ),
    IEnumerable<PivotCoverageRow>
  > Create()
  {
    return inputs =>
    {
      var (cells, entryRows, projectRows, libraryRows) = inputs;
      var libraries = libraryRows
        .Where(l => l.State != CoverageStates.NoCode)
        .ToDictionary(l => l.Library, StringComparer.Ordinal);
      var entries = entryRows
        .Where(e => e.Status == "ok")
        .ToDictionary(e => e.Name, StringComparer.Ordinal);
      var runId = libraryRows.Select(l => l.RunId).FirstOrDefault() ?? "";

      var dependents = projectRows
        .Where(p => p.ProjectType == "Library")
        .ToDictionary(p => p.AssemblyName, p => p.LibraryDependents, StringComparer.Ordinal);
      int DependentsOf(string library) => dependents.GetValueOrDefault(library);

      var noData = projectRows
        .Where(p => p.NoDataReason.Length > 0 && !entries.ContainsKey(p.AssemblyName))
        .ToDictionary(p => p.AssemblyName, StringComparer.Ordinal);

      (string Section, string Subgroup, string Order) Column(CoverageEntryRow e) =>
        e.Kind == "example" ? ("Examples", "", e.Name)
        : libraries.TryGetValue(e.TargetAssembly, out var target)
        && target.State == CoverageStates.Measured
          ? ("Library Tests", target.Subgroup, e.TargetAssembly)
        : ("Other Tests", "", e.Name);

      var real = cells
        .Where(c =>
          libraries.ContainsKey(c.Library)
          && entries.TryGetValue(c.TestProject, out var e)
          && CoverageDefinition.Counts(e)
          && c.CoveredLines > 0
        )
        .Select(c =>
        {
          var (section, subgroup, _) = Column(entries[c.TestProject]);
          return new PivotCoverageRow
          {
            RunId = runId,
            Section = section,
            Subgroup = subgroup,
            SrcSubgroup = libraries[c.Library].Subgroup,
            SrcDependentCount = DependentsOf(c.Library),
            TestProject = c.TestProject,
            Library = c.Library,
            CoveredLines = c.CoveredLines,
            TotalLines = c.TotalLines,
            CoveragePercent = c.CoveragePercent,
            IsGhost = false,
            GhostReason = "",
          };
        })
        .ToList();

      var withCells = real.Select(r => r.TestProject).ToHashSet(StringComparer.Ordinal);
      var anchorLibrary =
        real.Select(r => r.Library).OrderBy(l => l, StringComparer.Ordinal).FirstOrDefault()
        ?? libraries.Keys.OrderBy(l => l, StringComparer.Ordinal).FirstOrDefault()
        ?? "";
      var anchorEntry =
        real.Select(r => r.TestProject).OrderBy(e => e, StringComparer.Ordinal).FirstOrDefault()
        ?? "";

      PivotCoverageRow Ghost(string entry, string library, string reason)
      {
        var (section, subgroup, _) =
          entries.TryGetValue(entry, out var e) ? Column(e)
          : noData.TryGetValue(entry, out var p)
            ? (p.ProjectType == "Example" ? "Examples" : "Other Tests", "", entry)
          : ("Library Tests", "", entry);
        return new PivotCoverageRow
        {
          RunId = runId,
          Section = section,
          Subgroup = subgroup,
          SrcSubgroup = libraries.TryGetValue(library, out var l) ? l.Subgroup : "",
          SrcDependentCount = DependentsOf(library),
          TestProject = entry,
          Library = library,
          CoveredLines = 0,
          TotalLines = 0,
          CoveragePercent = -1,
          IsGhost = true,
          GhostReason = reason,
        };
      }

      var ghostColumns = entries
        .Values.Where(e => !withCells.Contains(e.Name) && anchorLibrary.Length > 0)
        .Select(e =>
          Ghost(
            e.Name,
            anchorLibrary,
            e.Stale ? $"stale: run {e.RunId} is stale ({e.StaleReason}); in no total"
              : e.TargetState == FlattenCoberturaStep.TargetHasNoCode
                ? $"target {e.TargetAssembly} has no code: this entry measures nothing"
              : "ran no line of any library"
          )
        )
        .Concat(
          noData
            .Values.Where(_ => anchorLibrary.Length > 0)
            .Select(p => Ghost(p.AssemblyName, anchorLibrary, $"no data: {p.NoDataReason}"))
        );
      var ghostRows = libraries
        .Values.Where(l => l.State != CoverageStates.Measured && anchorEntry.Length > 0)
        .Select(l =>
          Ghost(anchorEntry, l.Library, "not measured: no report instrumented this library")
        );

      return real.Concat(ghostColumns)
        .Concat(ghostRows)
        .Select(r =>
          (
            Row: r,
            Order: entries.TryGetValue(r.TestProject, out var e) ? Column(e).Order : r.TestProject
          )
        )
        .OrderBy(t => SectionOrder(t.Row.Section))
        .ThenBy(t => SubgroupOrder(t.Row.Subgroup))
        .ThenByDescending(t => t.Row.Section == "Library Tests" ? DependentsOf(t.Order) : 0)
        .ThenBy(t => t.Order, StringComparer.Ordinal)
        .ThenBy(t => t.Row.TestProject, StringComparer.Ordinal)
        .ThenBy(t => t.Row.Library, StringComparer.Ordinal)
        .Select(t => t.Row)
        .ToList();
    };
  }

  private static int SectionOrder(string section) =>
    section switch
    {
      "Library Tests" => 0,
      "Other Tests" => 1,
      _ => 2,
    };

  private static int SubgroupOrder(string subgroup) =>
    subgroup switch
    {
      "Core" => 0,
      "Extensions" => 1,
      "Misc" => 2,
      _ => 3,
    };

#if FUNIT_ENABLED
  /// <summary>FUnit tests for <see cref="ClassifyCoverageStep"/>.</summary>
  public class Tests : FUnitContext
  {
    private static PackageCoverageRow Cell(
      string entry,
      string library,
      int covered,
      int total = 10
    ) =>
      new()
      {
        RunId = "lib",
        TestProject = entry,
        Library = library,
        CoveredLines = covered,
        TotalLines = total,
        CoveragePercent = CoverageDefinition.Percent(covered, total) ?? 0,
      };

    private static LibraryCoverageRow Library(
      string name,
      string subgroup = "Core",
      string state = "measured"
    ) =>
      BuildProvenanceIcicleStep.Tests.Library(
        state == "measured"
          ? [BuildProvenanceIcicleStep.Tests.Fact("A.cs", 1, "", library: name)]
          : [],
        name,
        state: state
      ) with
      {
        Subgroup = subgroup,
      };

    private List<PivotCoverageRow> Run(
      PackageCoverageRow[] cells,
      CoverageEntryRow[] entries,
      params LibraryCoverageRow[] libraries
    ) => Run(cells, entries, [], libraries);

    private List<PivotCoverageRow> Run(
      PackageCoverageRow[] cells,
      CoverageEntryRow[] entries,
      ProjectManifestEntry[] projects,
      params LibraryCoverageRow[] libraries
    ) => Invoke(ClassifyCoverageStep.Create(), (cells, entries, projects, libraries)).ToList();

    /// <summary>A column pairs with a library by the entry's declared target, whatever the entry is called.</summary>
    [FUnitStepTest(typeof(ClassifyCoverageStep))]
    public void Section_FollowsTheDeclaredTarget_NotTheName()
    {
      var oddlyNamed = BuildLineFactsStep.Tests.Entry("Pkg.Tests") with { Name = "PkgSpecs" };
      var rows = Run(
        [Cell("PkgSpecs", "Pkg", 5), Cell("Arch.Tests", "Pkg", 1), Cell("Ex", "Pkg", 2)],
        [
          oddlyNamed,
          BuildLineFactsStep.Tests.Entry("Arch.Tests") with
          {
            TargetAssembly = "",
            TargetState = "no-mirror-target",
          },
          BuildLineFactsStep.Tests.Entry("Ex"),
        ],
        Library("Pkg")
      );

      Assert.That(
        rows.Select(r => (r.TestProject, r.Section)),
        Is.EqualTo(
          new[] { ("PkgSpecs", "Library Tests"), ("Arch.Tests", "Other Tests"), ("Ex", "Examples") }
        )
      );
    }

    /// <summary>An entry whose target has no code becomes a grey column with the reason.</summary>
    [FUnitStepTest(typeof(ClassifyCoverageStep))]
    public void EntryWithNoCodeTarget_IsAGhostColumn()
    {
      var umbrella = BuildLineFactsStep.Tests.Entry("Umbrella.Tests") with
      {
        TargetState = "target-has-no-code",
      };
      var rows = Run(
        [Cell("Pkg.Tests", "Pkg", 5)],
        [BuildLineFactsStep.Tests.Entry("Pkg.Tests"), umbrella],
        Library("Pkg")
      );

      var ghost = rows.Single(r => r.IsGhost);
      Assert.That(
        (ghost.TestProject, ghost.Library, ghost.CoveragePercent),
        Is.EqualTo(("Umbrella.Tests", "Pkg", -1.0))
      );
      Assert.That(ghost.GhostReason, Does.Contain("Umbrella has no code"));
    }

    /// <summary>A stale entry and a test project with no data are grey columns, each with its reason.</summary>
    [FUnitStepTest(typeof(ClassifyCoverageStep))]
    public void StaleAndNoDataEntries_AreGhostColumns()
    {
      var stale = BuildLineFactsStep.Tests.Entry("Old.Tests") with
      {
        Stale = true,
        StaleReason = "1 file(s) changed since: src/core/Old/A.cs",
      };
      var rows = Run(
        [Cell("Pkg.Tests", "Pkg", 5)],
        [BuildLineFactsStep.Tests.Entry("Pkg.Tests"), stale],
        [
          Catalogs.Catalog.Fixtures.Project("Gone.Tests") with
          {
            Measured = false,
            StagedMode = "overlay",
            NoDataReason = "no run measured it",
          },
        ],
        Library("Pkg")
      );

      Assert.That(
        rows.Where(r => r.IsGhost).Select(r => (r.TestProject, r.Section, r.GhostReason)),
        Is.EqualTo(
          new[]
          {
            ("Gone.Tests", "Other Tests", "no data: no run measured it"),
            (
              "Old.Tests",
              "Other Tests",
              "stale: run lib is stale (1 file(s) changed since: src/core/Old/A.cs); in no total"
            ),
          }
        )
      );
    }

    /// <summary>A library no report measured is a grey row, not a row of zeros.</summary>
    [FUnitStepTest(typeof(ClassifyCoverageStep))]
    public void UnmeasuredLibrary_IsAGhostRow()
    {
      var rows = Run(
        [Cell("Pkg.Tests", "Pkg", 5)],
        [BuildLineFactsStep.Tests.Entry("Pkg.Tests")],
        Library("Pkg"),
        Library("Http", state: "unmeasured")
      );

      var ghost = rows.Single(r => r.IsGhost);
      Assert.That(
        (ghost.Library, ghost.GhostReason),
        Is.EqualTo(("Http", "not measured: no report instrumented this library"))
      );
    }

    /// <summary>Cells keep the fact table's counts; library tests are ordered by subgroup.</summary>
    [FUnitStepTest(typeof(ClassifyCoverageStep))]
    public void Cells_KeepCounts_AndSortBySubgroup()
    {
      var rows = Run(
        [Cell("Ext.Tests", "Ext", 3, 4), Cell("Core.Tests", "Core", 1, 2)],
        [BuildLineFactsStep.Tests.Entry("Ext.Tests"), BuildLineFactsStep.Tests.Entry("Core.Tests")],
        Library("Core", "Core"),
        Library("Ext", "Extensions")
      );

      Assert.That(
        rows.Select(r => (r.TestProject, r.CoveredLines, r.TotalLines, r.CoveragePercent)),
        Is.EqualTo(new[] { ("Core.Tests", 1, 2, 50.0), ("Ext.Tests", 3, 4, 75.0) })
      );
    }

    /// <summary>
    /// Within a subgroup, library tests are ordered by their target's count of
    /// library dependents, most first, whatever the names; each row carries
    /// its library's count for the Y axis.
    /// </summary>
    [FUnitStepTest(typeof(ClassifyCoverageStep))]
    public void LibraryTests_SortByTheirTargetsDependents_MostFirst()
    {
      ProjectManifestEntry Lib(string name, int dependents) =>
        Catalogs.Catalog.Fixtures.Project(name, "Library") with
        {
          LibraryDependents = dependents,
        };
      var rows = Run(
        [
          Cell("A.Tests", "A", 1),
          Cell("B.Tests", "B", 1),
          Cell("C.Tests", "C", 1),
          Cell("Ext.Tests", "Ext", 1),
        ],
        [
          BuildLineFactsStep.Tests.Entry("A.Tests") with
          {
            TargetAssembly = "A",
          },
          BuildLineFactsStep.Tests.Entry("B.Tests") with
          {
            TargetAssembly = "B",
          },
          BuildLineFactsStep.Tests.Entry("C.Tests") with
          {
            TargetAssembly = "C",
          },
          BuildLineFactsStep.Tests.Entry("Ext.Tests") with
          {
            TargetAssembly = "Ext",
          },
        ],
        [Lib("A", 0), Lib("B", 2), Lib("C", 2), Lib("Ext", 0)],
        Library("A", "Core"),
        Library("B", "Core"),
        Library("C", "Core"),
        Library("Ext", "Extensions")
      );

      Assert.That(
        rows.Select(r => r.TestProject),
        Is.EqualTo(new[] { "B.Tests", "C.Tests", "A.Tests", "Ext.Tests" })
      );
      Assert.That(
        rows.Select(r => (r.Library, r.SrcDependentCount)),
        Is.EqualTo(new[] { ("B", 2), ("C", 2), ("A", 0), ("Ext", 0) })
      );
    }
  }
#endif
}
