using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;
using FlowthruCoverage.Data._02_Intermediate.Schemas;
using FlowthruCoverage.Flows.Coverage.Steps;
#if FUNIT_ENABLED
using Flowthru.Step.Testing;
#endif

namespace FlowthruCoverage.Data;

public partial class Catalog
{
  /// <summary>
  /// The contract rules that compare the run record, the entries and the
  /// solution's projects, one finding per rule and subject. It is always
  /// written, so the findings can be read; its checks run when the next gate
  /// loads it (<c>BeforeRead</c>), so a violation fails that step and nothing
  /// downstream runs.
  /// </summary>
  public IItem<IEnumerable<ContractFinding>> RunScopeFindings =>
    Declare(
      Item.Of<IEnumerable<ContractFinding>>("RunScopeFindings")
        .CheckGroup(
          at: CheckAt.BeforeRead,
          group: g =>
            g.CheckEach(
                condition: f => f.Point != ContractPoints.SingleSha || f.Holds,
                label: "inputs should come from one commit"
              )
              .CheckEach(
                condition: f => f.Point != ContractPoints.CompleteSet || f.Holds,
                label: "every test project should be measured or declared skipped"
              )
              .CheckEach(
                condition: f => f.Point != ContractPoints.RunStatus || f.Holds,
                label: "every expected entry should have passed"
              )
              .CheckEach(
                condition: f => f.Point != ContractPoints.Exclusions || f.Holds,
                label: "exclusion settings should be shared by every run"
              )
              .CheckEach(
                condition: f => f.Point != ContractPoints.StaleSkip || f.Holds,
                label: "declared skips should name solution projects",
                severity: CheckSeverity.Warn
              )
        )
        .Observe(metric: Violations, label: "violations", at: CheckAt.BeforeRead)
        .Bind(b =>
          b.Csv().OnLocal(LocalRoot.Data).At("_02_Intermediate/Datasets/run_scope_findings.csv")
        )
    );

  /// <summary>
  /// The whole coverage input contract, one finding per rule and subject: the
  /// run-scope findings plus the rules that read the reports themselves.
  /// Always written to <c>_02_Intermediate/Datasets/coverage_contract.csv</c>,
  /// the record of what was verified; its checks run when
  /// <c>FlattenCobertura</c> loads it (<c>BeforeRead</c>), so a violation stops
  /// the flow before any analysis step.
  /// </summary>
  public IItem<IEnumerable<ContractFinding>> CoverageContract =>
    Declare(
      Item.Of<IEnumerable<ContractFinding>>("CoverageContract")
        .CheckGroup(
          at: CheckAt.BeforeRead,
          group: g =>
            g.CheckEach(
                condition: f => f.Point != ContractPoints.SingleSha || f.Holds,
                label: "inputs should come from one commit"
              )
              .CheckEach(
                condition: f => f.Point != ContractPoints.CompleteSet || f.Holds,
                label: "every test project should be measured or declared skipped"
              )
              .CheckEach(
                condition: f => f.Point != ContractPoints.RunStatus || f.Holds,
                label: "every expected entry should have passed"
              )
              .CheckEach(
                condition: f => f.Point != ContractPoints.Exclusions || f.Holds,
                label: "exclusion settings should be shared by every run"
              )
              .CheckEach(
                condition: f => f.Point != ContractPoints.XmlReconciles || f.Holds,
                label: "reports should reconcile with the run manifest"
              )
              .CheckEach(
                condition: f => f.Point != ContractPoints.Paths || f.Holds,
                label: "every covered line should resolve to its file at the commit"
              )
              .CheckEach(
                condition: f => f.Point != ContractPoints.SameBuild || f.Holds,
                label: "each assembly should be instrumented identically in every report"
              )
              .CheckEach(
                condition: f => f.Point != ContractPoints.Collection || f.Holds,
                label: "every report should carry a measurement"
              )
              .CheckEach(
                condition: f => f.Point != ContractPoints.StaleSkip || f.Holds,
                label: "declared skips should name solution projects",
                severity: CheckSeverity.Warn
              )
        )
        .Observe(metric: Violations, label: "violations", at: CheckAt.BeforeRead)
        .Bind(b =>
          b.Csv().OnLocal(LocalRoot.Data).At("_02_Intermediate/Datasets/coverage_contract.csv")
        )
    );

  /// <summary>The findings that don't hold, one per line, for the run log.</summary>
  private static string Violations(IEnumerable<ContractFinding> findings) =>
    string.Join(
      Environment.NewLine,
      findings
        .Where(f => !f.Holds)
        .Select(f => $"[{f.Point}] {f.Subject}: {f.Detail}")
        .DefaultIfEmpty("none")
    );

  /// <summary>
  /// Flat line-level coverage rows: one row per instrumented line per method
  /// per entry, keyed by repo-relative path, carrying run id and commit.
  /// </summary>
  public IItem<IEnumerable<LineCoverageRow>> LineCoverage =>
    Declare(
      Item.Of<IEnumerable<LineCoverageRow>>("LineCoverage")
        .Bind(b =>
          b.Csv().OnLocal(LocalRoot.Data).At("_02_Intermediate/Datasets/line_coverage.csv")
        )
    );

  /// <summary>Coverage the flow read but did not keep, with the reason for each drop.</summary>
  public IItem<IEnumerable<DroppedCoverageRow>> DroppedCoverage =>
    Declare(
      Item.Of<IEnumerable<DroppedCoverageRow>>("DroppedCoverage")
        .Bind(b =>
          b.Csv().OnLocal(LocalRoot.Data).At("_02_Intermediate/Datasets/dropped_coverage.csv")
        )
    );

  /// <summary>
  /// LineCoverage with compiler-generated rows folded into the user-written
  /// method that owns them.
  /// </summary>
  public IItem<IEnumerable<MethodLineRow>> MethodLineCoverage =>
    Declare(
      Item.Of<IEnumerable<MethodLineRow>>("MethodLineCoverage")
        .Bind(b =>
          b.Csv().OnLocal(LocalRoot.Data).At("_02_Intermediate/Datasets/method_line_coverage.csv")
        )
    );

#if FUNIT_ENABLED
  [FUnitItemTests(nameof(CoverageContract))]
  public class CoverageContractTests : FUnitCatalogContext
  {
    private static ContractFinding Finding(string point, bool holds) =>
      new()
      {
        Point = point,
        Subject = "Pkg.Tests",
        Holds = holds,
        Detail = holds ? "holds" : "broken",
      };

    private ItemReport<ContractFinding> With(string brokenPoint) =>
      Evaluate(
        ContractPoints.All.Select(p => Finding(p, holds: p != brokenPoint)).ToList()
      );

    [FUnitItemTest]
    public void EveryPointHolding_PassesEveryRule() =>
      Assert.That(With(brokenPoint: "").Failures, Is.Empty);

    [FUnitItemTest]
    public void MixedCommits_Fail() =>
      Assert.That(With(ContractPoints.SingleSha).FailedOnly(label: "inputs should come from one commit"));

    [FUnitItemTest]
    public void MissingProject_Fails() =>
      Assert.That(
        With(ContractPoints.CompleteSet)
          .FailedOnly(label: "every test project should be measured or declared skipped")
      );

    [FUnitItemTest]
    public void FailedEntry_Fails() =>
      Assert.That(
        With(ContractPoints.RunStatus).FailedOnly(label: "every expected entry should have passed")
      );

    [FUnitItemTest]
    public void DifferentRunSettings_Fail() =>
      Assert.That(
        With(ContractPoints.Exclusions)
          .FailedOnly(label: "exclusion settings should be shared by every run")
      );

    [FUnitItemTest]
    public void EditedReport_Fails() =>
      Assert.That(
        With(ContractPoints.XmlReconciles)
          .FailedOnly(label: "reports should reconcile with the run manifest")
      );

    [FUnitItemTest]
    public void UnresolvablePath_Fails() =>
      Assert.That(
        With(ContractPoints.Paths)
          .FailedOnly(label: "every covered line should resolve to its file at the commit")
      );

    [FUnitItemTest]
    public void MixedBuilds_Fail() =>
      Assert.That(
        With(ContractPoints.SameBuild)
          .FailedOnly(label: "each assembly should be instrumented identically in every report")
      );

    [FUnitItemTest]
    public void EmptyReport_Fails() =>
      Assert.That(
        With(ContractPoints.Collection).FailedOnly(label: "every report should carry a measurement")
      );

    [FUnitItemTest]
    public void StaleSkip_OnlyWarns()
    {
      var report = With(ContractPoints.StaleSkip);
      Assert.That(report.FailedOnly(label: "declared skips should name solution projects"));
      Assert.That(report.Errors, Is.Empty);
    }
  }
#endif
}
