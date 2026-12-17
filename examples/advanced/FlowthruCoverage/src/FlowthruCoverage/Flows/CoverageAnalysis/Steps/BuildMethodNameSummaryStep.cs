using Flowthru.Step;
using FlowthruCoverage.Catalogs._01_Raw.Schemas;
using FlowthruCoverage.Catalogs._03_Primary.Schemas;
#if FUNIT_ENABLED
using Flowthru.Step.Testing;
#endif

namespace FlowthruCoverage.Flows.Coverage.Steps;

/// <summary>
/// Variant of <see cref="BuildMethodHitSummaryStep"/> with one row per method
/// name: <c>{namespace}.{class}.{method}</c>, its overloads (and any ordinal
/// <c>#N</c> bodies) merged. Lines and covered lines are summed, so the fraction
/// is over all overloads; <see cref="MethodHitSummaryRow.UncoveredOverloads"/>
/// counts the overloads no entry ran, so merging never hides one.
/// </summary>
[FlowthruStep]
public static class BuildMethodNameSummaryStep
{
  public static Func<
    (IEnumerable<PackageCoverageReport>, IEnumerable<ProjectManifestEntry>),
    IEnumerable<MethodHitSummaryRow>
  > Create()
  {
    return inputs =>
    {
      var (reports, manifest) = inputs;
      return BuildMethodHitSummaryStep.Order(
        BuildMethodHitSummaryStep
          .Flatten(reports, manifest)
          .GroupBy(m => (m.Row.Library, m.NameId))
          .Select(g =>
          {
            var rows = g.Select(m => m.Row).ToList();
            var first = rows[0];
            int lines = rows.Sum(r => r.LineCount),
              covered = rows.Sum(r => r.CoveredLines),
              unit = rows.Sum(r => r.UnitCoveredLines),
              branches = rows.Sum(r => r.BranchesValid),
              branchesCovered = rows.Sum(r => r.CombinedBranchesCovered);
            return first with
            {
              Id = g.Key.NameId,
              SourceFile =
                rows.Select(r => r.SourceFile).FirstOrDefault(s => s.Length > 0) ?? string.Empty,
              Overloads = rows.Count,
              UncoveredOverloads = rows.Sum(r => r.UncoveredOverloads),
              LineCount = lines,
              CoveredLines = covered,
              CoveredPercent = CoverageDefinition.Percent(covered, lines),
              UnitCoveredLines = unit,
              UnitPercent = CoverageDefinition.Percent(unit, lines),
              BranchesValid = branches,
              CombinedBranchesCovered = branchesCovered,
              BranchPercent = CoverageDefinition.Percent(branchesCovered, branches),
              CoveringEntries = g.SelectMany(m => m.Entries)
                .Distinct(StringComparer.Ordinal)
                .Count(),
            };
          })
      );
    };
  }

#if FUNIT_ENABLED
  /// <summary>FUnit tests for <see cref="BuildMethodNameSummaryStep"/>.</summary>
  public class Tests : FUnitContext
  {
    private static LineFact Fact(
      string cls,
      string method,
      int line,
      string coveredBy = "",
      string signature = "()"
    ) => BuildMethodCoverageStep.Tests.Fact(cls, method, line, coveredBy, signature);

    private List<MethodHitSummaryRow> Run(params LineFact[] facts) =>
      Invoke(
          BuildMethodNameSummaryStep.Create(),
          (
            BuildMethodHitSummaryStep.Tests.Reports(facts),
            new[] { BuildMethodHitSummaryStep.Tests.Manifest("Pkg", "Core") }
          )
        )
        .ToList();

    /// <summary>
    /// Overloads merge into one row whose fraction is over all their lines, and an
    /// overload nobody ran is still counted, so merging can't hide it.
    /// </summary>
    [FUnitStepTest(typeof(BuildMethodNameSummaryStep))]
    public void Overloads_MergeButUncoveredOverloadsStayCounted()
    {
      var row = Run(
          Fact("Ns.Foo", "Bar", 1, "A", "(int)"),
          Fact("Ns.Foo", "Bar", 2, "A", "(int)"),
          Fact("Ns.Foo", "Bar", 5, "", "(string)"),
          Fact("Ns.Foo", "Bar", 9, "B", "#4")
        )
        .Single();

      Assert.That(row.Id, Is.EqualTo("Ns.Foo.Bar"));
      Assert.That(
        (
          row.Overloads,
          row.UncoveredOverloads,
          row.LineCount,
          row.CoveredLines,
          row.CoveringEntries
        ),
        Is.EqualTo((3, 1, 4, 3, 2))
      );
      Assert.That(row.CoveredPercent, Is.EqualTo(75.0));
    }

    /// <summary>Same-named methods of different classes stay apart.</summary>
    [FUnitStepTest(typeof(BuildMethodNameSummaryStep))]
    public void DifferentClasses_KeepSameNameMethodsSeparate()
    {
      var rows = Run(Fact("Ns.Foo", "Bar", 1), Fact("Ns.Baz", "Bar", 1));

      Assert.That(rows.Select(r => r.Id), Is.EquivalentTo(new[] { "Ns.Foo.Bar", "Ns.Baz.Bar" }));
    }
  }
#endif
}
