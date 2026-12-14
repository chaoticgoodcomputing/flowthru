using System.Text.RegularExpressions;
using Flowthru.Step;
using FlowthruCoverage.Data._01_Raw.Schemas;
using FlowthruCoverage.Data._02_Intermediate.Schemas;
using FlowthruCoverage.Data._04_Reporting.Schemas;
using FlowthruCoverage.Flows.Coverage.Steps;
#if FUNIT_ENABLED
using Flowthru.Step.Testing;
#endif

namespace FlowthruCoverage.Flows.Reporting.Steps;

/// <summary>
/// Builds the <see cref="ReportHeader"/> every report prints: the run, commit
/// and tree, collection time, coverage tool and settings hash, the gated
/// test tiers that ran and the tests that didn't (with their reasons), the
/// input contract's verdict with its declared skips and accepted empty
/// reports, and the dropped assemblies. A dirty tree, tests that did not run,
/// unmeasured integration coverage and stale declared skips each become a
/// warning at the top.
/// </summary>
[FlowthruStep]
public static class BuildReportHeaderStep
{
  public static Func<
    (
      CoverageRunRecord,
      IEnumerable<CoverageEntryRow>,
      IEnumerable<ProjectManifestEntry>,
      IEnumerable<DroppedCoverageRow>
    ),
    ReportHeader
  > Create()
  {
    return inputs =>
    {
      var (run, entries, projects, dropped) = inputs;
      var lib = run.LibraryRun;
      var declared = projects.Where(p => p.DeclaredSkip.Length > 0).OrderBy(p => p.AssemblyName, StringComparer.Ordinal).ToList();
      var staleSkips = run.UnknownDeclaredSkips
        .Select(s => $"{s}: names no project of the solution")
        .Concat(declared.Where(p => p.Measured).Select(p => $"{p.AssemblyName}: declared skipped, but the run measured it"))
        .ToList();

      var skipped = entries
        .Where(e => e.TestsNotRun > 0)
        .SelectMany(e => Reasons(e.NotRunReasons).Select(r => new SkippedTests
        {
          Entry = e.Name,
          Count = r.Count,
          Tier = TierOf(r.Reason),
          Reason = r.Reason,
        }))
        .OrderBy(s => s.Entry, StringComparer.Ordinal)
        .ThenByDescending(s => s.Count)
        .ToList();
      var notRun = entries.Sum(e => e.TestsNotRun);
      var inactive = lib.GatedTiers.Where(t => !t.Active).Select(t => t.Name).ToList();

      var warnings = new List<string>();
      if (run.Dirty)
        warnings.Add(
          $"DIRTY TREE: the run measured uncommitted changes on top of {Short(run.CommitSha)} "
            + $"(diff {Short(run.DiffSha256)}); no commit holds the measured code."
        );
      if (notRun > 0)
        warnings.Add(
          $"PARTIAL: {notRun} test(s) in {entries.Count(e => e.TestsNotRun > 0)} test project(s) did not run"
            + (inactive.Count > 0 ? $"; gated tiers not configured: {TierCounts(inactive, skipped)}" : "")
            + ". Lines only they reach count as uncovered."
        );
      if (run.ExamplesSource == "none")
        warnings.Add("INTEGRATION NOT MEASURED: no examples ran, so integration coverage is shown as —, never 0%.");
      foreach (var s in staleSkips)
        warnings.Add($"CONTRACT WARNING [stale-skip] {s}");

      var verdict = warnings.Count > 0 ? "passed with warnings" : "passed";
      var tool = $"{lib.CoverageTool} {lib.CoverageToolVersion} ({lib.Instrumentation})";
      var examplesRunId = run.ExamplesRun?.RunId ?? (run.ExamplesSource == "same-run" ? lib.RunId : "");

      return new ReportHeader
      {
        RunId = lib.RunId,
        ExamplesRunId = examplesRunId,
        ExamplesSource = run.ExamplesSource,
        CommitSha = run.CommitSha,
        Branch = lib.Branch,
        Dirty = run.Dirty,
        DiffSha256 = run.DiffSha256,
        CollectedFrom = lib.StartedAt,
        CollectedTo = run.ExamplesRun is { } ex && string.CompareOrdinal(ex.FinishedAt, lib.FinishedAt) > 0 ? ex.FinishedAt : lib.FinishedAt,
        CoverageTool = tool,
        Toolchain = $".NET SDK {lib.DotnetSdk}, {lib.Configuration}",
        RunSettings = run.RunSettings,
        GatedTiers = lib.GatedTiers,
        SkippedTests = skipped,
        ContractVerdict = verdict,
        DeclaredSkips = declared.Select(p => $"{p.AssemblyName}: {p.DeclaredSkip}").ToList(),
        EmptyReportsAccepted = lib.EmptyReportsAccepted,
        Warnings = warnings,
        Dropped = dropped
          .GroupBy(d => (d.SrcPackage, d.Reason))
          .Select(g => new DroppedPackage
          {
            Package = g.Key.SrcPackage,
            Reason = g.Key.Reason,
            Entries = g.Count(),
            Lines = g.Max(d => d.Lines),
          })
          .OrderBy(d => d.Reason, StringComparer.Ordinal)
          .ThenByDescending(d => d.Entries)
          .ThenBy(d => d.Package, StringComparer.Ordinal)
          .ToList(),
        Banner =
        [
          $"run {lib.RunId} · commit {Short(run.CommitSha)}{(run.Dirty ? " + uncommitted changes (DIRTY)" : "")} · collected {lib.StartedAt}",
          $"{tool} · settings {Short(run.RunSettings.Sha256)} · examples {run.ExamplesSource}"
            + $" · contract {verdict}"
            + (notRun > 0 ? $" · {notRun} tests not run (tiers off: {(inactive.Count > 0 ? string.Join(", ", inactive) : "none")})" : ""),
        ],
      };
    };
  }

  private static string Short(string sha) => sha.Length > 8 ? sha[..8] : sha;

  private static readonly Regex Count = new(@"\s*\(x(\d+)\)\s*$", RegexOptions.Compiled);
  private static readonly Regex Prefix = new(@"^(?:\w+:\s*)?(?:OneTimeSetUp:\s*)?", RegexOptions.Compiled);

  /// <summary>The reasons in a manifest's <c>outcome: reason (xN) | …</c> list, without the outcome.</summary>
  internal static IEnumerable<(string Reason, int Count)> Reasons(string notRunReasons) =>
    notRunReasons
      .Split(" | ", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
      .Select(part =>
      {
        var m = Count.Match(part);
        var reason = m.Success ? part[..m.Index] : part;
        return (Prefix.Replace(reason, "").Trim(), m.Success ? int.Parse(m.Groups[1].Value) : 1);
      });

  /// <summary>The gated tier a skip reason names, by the variable or marker the tier's tests print.</summary>
  internal static string TierOf(string reason) =>
    reason.Contains("FLOWTHRU_PG_TEST", StringComparison.Ordinal) ? "postgres"
    : reason.Contains("FLOWTHRU_S3_TEST", StringComparison.Ordinal) || reason.Contains("[aws-s3]", StringComparison.Ordinal) ? "s3_live"
    : reason.Contains("SPARK_HOME", StringComparison.Ordinal) ? "spark"
    : "";

  private static string TierCounts(List<string> inactive, List<SkippedTests> skipped) =>
    string.Join(", ", inactive.Select(t => $"{t} ({TierNote(skipped.Where(s => s.Tier == t).Sum(s => s.Count))})"));

  /// <summary>How many tests an unconfigured tier kept from running.</summary>
  internal static string TierNote(int count) => count > 0 ? $"{count} tests" : "no test needed it";

#if FUNIT_ENABLED
  /// <summary>FUnit tests for <see cref="BuildReportHeaderStep"/>.</summary>
  public class Tests : FUnitContext
  {
    private static CoverageEntryRow Entry(string name, int notRun = 0, string reasons = "") =>
      BuildLineFactsStep.Tests.Entry(name, notRun: notRun) with { NotRunReasons = reasons };

    private ReportHeader Run(CoverageRunRecord run, CoverageEntryRow[] entries, params ProjectManifestEntry[] projects) =>
      Invoke(BuildReportHeaderStep.Create(), (run, entries, projects, Array.Empty<DroppedCoverageRow>()));

    [FUnitStepTest(typeof(BuildReportHeaderStep))]
    public void CleanCompleteRun_PassesWithoutWarnings()
    {
      var run = Data.Catalog.Fixtures.Record(examples: Data.Catalog.Fixtures.Run("ex")) with { ExamplesSource = "separate-run" };
      var header = Run(run, [Entry("Pkg.Tests")], Data.Catalog.Fixtures.Project("Pkg.Tests"));

      Assert.That((header.ContractVerdict, header.Warnings.Count, header.ExamplesRunId), Is.EqualTo(("passed", 0, "ex")));
      Assert.That(header.Banner[0], Does.StartWith("run lib · commit 785054b6 · collected"));
      Assert.That(header.Banner[1], Does.StartWith("Microsoft Code Coverage 18.13.0 (dynamic) · settings 62a9eca9"));
    }

    [FUnitStepTest(typeof(BuildReportHeaderStep))]
    public void DirtyPartialRunWithoutExamples_SaysSoAtTheTop()
    {
      var run = Data.Catalog.Fixtures.Record() with { Dirty = true, DiffSha256 = new string('a', 64) };
      var header = Run(
        run,
        [Entry("Pkg.Tests", 16, "NotExecuted: Set FLOWTHRU_PG_TEST_CONNSTRING to run. (x15) | NotExecuted: Benchmark (x1)")]
      );

      Assert.That(header.ContractVerdict, Is.EqualTo("passed with warnings"));
      Assert.That(header.Warnings[0], Does.StartWith("DIRTY TREE"));
      Assert.That(header.Warnings[1], Does.Contain("16 test(s)").And.Contain("postgres (15 tests)"));
      Assert.That(header.Warnings[2], Does.StartWith("INTEGRATION NOT MEASURED"));
      Assert.That(
        header.SkippedTests.Select(s => (s.Count, s.Tier, s.Reason)),
        Is.EqualTo(new[] { (15, "postgres", "Set FLOWTHRU_PG_TEST_CONNSTRING to run."), (1, "", "Benchmark") })
      );
      Assert.That(header.Banner[0], Does.Contain("DIRTY"));
    }

    [FUnitStepTest(typeof(BuildReportHeaderStep))]
    public void StaleSkips_Warn_AndSkipsAndEmptyReportsAreDisclosed()
    {
      var run = Data.Catalog.Fixtures.Record(Data.Catalog.Fixtures.Run() with { EmptyReportsAccepted = ["Umbrella.Tests"] }) with
      {
        UnknownDeclaredSkips = ["Gone.Tests"],
      };
      var header = Run(
        run,
        [],
        Data.Catalog.Fixtures.Project("Packaging.Tests", "IntegrationTest") with { Measured = false, DeclaredSkip = "tests the nupkgs" },
        Data.Catalog.Fixtures.Project("Pkg.Tests") with { DeclaredSkip = "stale" }
      );

      Assert.That(header.ContractVerdict, Is.EqualTo("passed with warnings"));
      Assert.That(
        header.Warnings.Where(w => w.StartsWith("CONTRACT WARNING", StringComparison.Ordinal)),
        Is.EqualTo(new[]
        {
          "CONTRACT WARNING [stale-skip] Gone.Tests: names no project of the solution",
          "CONTRACT WARNING [stale-skip] Pkg.Tests: declared skipped, but the run measured it",
        })
      );
      Assert.That(header.DeclaredSkips, Is.EqualTo(new[] { "Packaging.Tests: tests the nupkgs", "Pkg.Tests: stale" }));
      Assert.That(header.EmptyReportsAccepted, Is.EqualTo(new[] { "Umbrella.Tests" }));
    }
  }
#endif
}
