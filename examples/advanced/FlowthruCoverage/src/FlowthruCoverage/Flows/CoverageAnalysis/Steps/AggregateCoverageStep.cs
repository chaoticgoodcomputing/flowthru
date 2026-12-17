using Flowthru.Step;
using FlowthruCoverage.Catalogs._03_Primary.Schemas;
#if FUNIT_ENABLED
using Flowthru.Step.Testing;
#endif

namespace FlowthruCoverage.Flows.Coverage.Steps;

/// <summary>
/// Counts, for each entry and library, the library's coverable lines the entry
/// ran: tidy rows, pivot-ready for the heatmap. The denominator is the
/// library's coverable line set from <see cref="LineFact"/>, the same one every
/// other figure uses, so the cell for a library's unit entry equals its unit
/// coverage. An entry that ran no line of a library has no row.
/// </summary>
[FlowthruStep]
public static class AggregateCoverageStep
{
  public static Func<IEnumerable<LineFact>, IEnumerable<PackageCoverageRow>> Create()
  {
    return facts =>
      facts
        .GroupBy(f => f.Library, StringComparer.Ordinal)
        .SelectMany(library =>
        {
          var lines = library.ToList();
          var total = CoverageDefinition.Count(lines).Lines;
          var runId = lines[0].RunId;
          return lines
            .SelectMany(f => CoverageDefinition.Entries(f.CoveredBy))
            .GroupBy(entry => entry, StringComparer.Ordinal)
            .Select(g => new PackageCoverageRow
            {
              RunId = runId,
              TestProject = g.Key,
              Library = library.Key,
              CoveredLines = g.Count(),
              TotalLines = total,
              CoveragePercent = CoverageDefinition.Percent(g.Count(), total) ?? 0,
            });
        })
        .OrderBy(r => r.Library, StringComparer.Ordinal)
        .ThenBy(r => r.TestProject, StringComparer.Ordinal);
  }

#if FUNIT_ENABLED
  /// <summary>FUnit tests for <see cref="AggregateCoverageStep"/>.</summary>
  public class Tests : FUnitContext
  {
    private static LineFact Fact(string library, int line, string coveredBy) =>
      new()
      {
        RunId = "lib",
        Library = library,
        RepoPath = $"src/{library}/A.cs",
        RelativePath = "A.cs",
        LineNumber = line,
        OwnerClass = "A",
        OwnerMethod = "M",
        OwnerSignature = "()",
        CompilerGenerated = false,
        Assemblies = library,
        UnitEntry = library + ".Tests",
        UnitCovered = coveredBy.Contains(library + ".Tests"),
        IntegrationEntries = 0,
        PeerEntries = 0,
        BranchesValid = 0,
        UnitBranchesCovered = 0,
        IntegrationBranchesCovered = 0,
        PeerBranchesCovered = 0,
        CoveredBy = coveredBy,
      };

    private List<PackageCoverageRow> Run(params LineFact[] facts) =>
      Invoke(AggregateCoverageStep.Create(), facts).ToList();

    /// <summary>Every cell of a library shares the library's denominator, uncovered lines included.</summary>
    [FUnitStepTest(typeof(AggregateCoverageStep))]
    public void Cells_ShareTheLibrarysDenominator()
    {
      var rows = Run(Fact("P", 1, "P.Tests|Ex"), Fact("P", 2, "Ex"), Fact("P", 3, ""));

      Assert.That(
        rows.Select(r => (r.TestProject, r.CoveredLines, r.TotalLines, r.CoveragePercent)),
        Is.EqualTo(new[] { ("Ex", 2, 3, 66.7), ("P.Tests", 1, 3, 33.3) })
      );
    }

    /// <summary>An entry that ran nothing of a library has no cell for it.</summary>
    [FUnitStepTest(typeof(AggregateCoverageStep))]
    public void EntryThatRanNothing_HasNoRow()
    {
      var rows = Run(Fact("P", 1, ""), Fact("Q", 1, "Q.Tests"));

      Assert.That(
        rows.Select(r => (r.Library, r.TestProject)),
        Is.EqualTo(new[] { ("Q", "Q.Tests") })
      );
    }

    /// <summary>Rows are ordered by library, then entry.</summary>
    [FUnitStepTest(typeof(AggregateCoverageStep))]
    public void Output_IsSortedByLibraryThenEntry()
    {
      var rows = Run(Fact("Z", 1, "B"), Fact("A", 1, "C|A"));

      Assert.That(
        rows.Select(r => (r.Library, r.TestProject)),
        Is.EqualTo(new[] { ("A", "A"), ("A", "C"), ("Z", "B") })
      );
    }
  }
#endif
}
