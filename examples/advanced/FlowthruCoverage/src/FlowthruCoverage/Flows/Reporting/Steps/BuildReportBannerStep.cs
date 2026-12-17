using Flowthru.Step;
using FlowthruCoverage.Catalogs._04_Reporting.Schemas;
#if FUNIT_ENABLED
using Flowthru.Step.Testing;
#endif

namespace FlowthruCoverage.Flows.Reporting.Steps;

/// <summary>Projects the <see cref="ReportHeader"/> onto the flat <see cref="ReportBanner"/> the charts print.</summary>
[FlowthruStep]
public static class BuildReportBannerStep
{
  public static Func<ReportHeader, ReportBanner> Create() =>
    h => new ReportBanner
    {
      RunId = h.RunId,
      Dirty = h.Dirty,
      ContractVerdict = h.ContractVerdict,
      Lines = h.Banner,
      Warnings = h.Warnings,
    };

#if FUNIT_ENABLED
  /// <summary>FUnit tests for <see cref="BuildReportBannerStep"/>.</summary>
  public class Tests : FUnitContext
  {
    [FUnitStepTest(typeof(BuildReportBannerStep))]
    public void Banner_CarriesTheHeadersLinesAndWarnings()
    {
      var header = BuildUnitCoverageReportStep.Tests.Header(dirty: true);
      var banner = Invoke(BuildReportBannerStep.Create(), header);

      Assert.That(
        (banner.RunId, banner.Dirty, banner.Lines, banner.Warnings),
        Is.EqualTo((header.RunId, true, header.Banner, header.Warnings))
      );
    }
  }
#endif
}
