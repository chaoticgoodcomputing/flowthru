using System.Globalization;
using System.Text.RegularExpressions;
using Flowthru.Step;
using FlowthruCoverage.Catalogs._01_Raw.Schemas;
using FlowthruCoverage.Catalogs._02_Intermediate.Schemas;
using FlowthruCoverage.Catalogs._04_Reporting.Schemas;
using FlowthruCoverage.Flows.Coverage.Steps;
#if FUNIT_ENABLED
using Flowthru.Step.Testing;
#endif

namespace FlowthruCoverage.Flows.Reporting.Steps;

/// <summary>
/// Builds the <see cref="ReportHeader"/> every report prints: how the data was
/// staged and against which tree, which run supplied each entry and how old it
/// is, collection time, coverage tool and settings hash, the gated test tiers
/// that ran and the tests that didn't (with their reasons), the input
/// contract's verdict with its declared skips and accepted empty reports, and
/// the dropped assemblies. An uncommitted tree, an entry whose latest attempt
/// failed, stale entries, entries with no data, filtered entries, tests that
/// did not run, unmeasured integration coverage and stale declared skips each
/// become a warning at the top.
/// </summary>
[FlowthruStep]
public static class BuildReportHeaderStep
{
  public static Func<
    (
      CoverageRunRecord,
      IEnumerable<CoverageRunInfo>,
      IEnumerable<CoverageEntryRow>,
      IEnumerable<ProjectManifestEntry>,
      IEnumerable<DroppedCoverageRow>
    ),
    ReportHeader
  > Create()
  {
    return inputs =>
    {
      var (run, runRows, entryRows, projectRows, dropped) = inputs;
      var runs = runRows.ToList();
      var entries = entryRows
        .OrderBy(e => e.Kind, StringComparer.Ordinal)
        .ThenBy(e => e.Name, StringComparer.Ordinal)
        .ToList();
      var projects = projectRows.ToList();
      var counted = entries.Where(CoverageDefinition.Counts).ToList();
      var reference = run.ReferenceRun;
      var stagedAt = Instant(run.StagedAt);

      var declared = projects
        .Where(p => p.DeclaredSkip.Length > 0)
        .OrderBy(p => p.AssemblyName, StringComparer.Ordinal)
        .ToList();
      var staleSkips = run
        .UnknownDeclaredSkips.Select(s => $"{s}: names no project of the solution")
        .Concat(
          declared
            .Where(p => p.Measured)
            .Select(p => $"{p.AssemblyName}: declared skipped, but the run measured it")
        )
        .ToList();

      var skipped = counted
        .Where(e => e.TestsNotRun > 0)
        .SelectMany(e =>
          Reasons(e.NotRunReasons)
            .Select(r => new SkippedTests
            {
              Entry = e.Name,
              Count = r.Count,
              Tier = TierOf(r.Reason),
              Reason = r.Reason,
            })
        )
        .OrderBy(s => s.Entry, StringComparer.Ordinal)
        .ThenByDescending(s => s.Count)
        .ToList();
      var notRun = counted.Sum(e => e.TestsNotRun);
      var inactive = reference.GatedTiers.Where(t => !t.Active).Select(t => t.Name).ToList();

      var stale = entries.Where(e => e.Stale).ToList();
      var partly = counted.Where(e => e.DroppedFiles > 0).ToList();
      var lostFiles = partly
        .SelectMany(e => e.DroppedPaths.Split(';', StringSplitOptions.RemoveEmptyEntries))
        .Distinct(StringComparer.Ordinal)
        .Order(StringComparer.Ordinal)
        .ToList();
      var noData = projects
        .Where(p => p.NoDataReason.Length > 0)
        .OrderBy(p => p.AssemblyName, StringComparer.Ordinal)
        .ToList();
      var failedSince = entries.Where(e => e.NewerFailureRunId.Length > 0).ToList();
      var filtered = counted.Where(e => e.Filtered).ToList();

      var warnings = new List<string>();
      if (run.Dirty)
        warnings.Add(
          $"DIRTY TREE: staged against uncommitted changes on top of {Short(run.CommitSha)} "
            + $"(tree {Short(run.StagedTree)}); no commit holds the measured code."
        );
      if (failedSince.Count > 0)
        warnings.Add(
          $"LATEST ATTEMPT FAILED: {List(failedSince.Select(e => $"{e.Name} (run {e.NewerFailureRunId}: {e.NewerFailure})"))}. "
            + "Each shows its last passing result instead."
        );
      if (stale.Count > 0)
        warnings.Add(
          $"STALE: {stale.Count} entr{(stale.Count == 1 ? "y" : "ies")} ({List(stale.Select(e => e.Name))}) whose tests, settings or build changed since, or measured with other coverage settings: "
            + "greyed, and excluded from every total. Re-run them to count them."
        );
      if (partly.Count > 0)
        warnings.Add(
          $"PARTLY STALE: {partly.Count} entr{(partly.Count == 1 ? "y" : "ies")} lost {partly.Sum(e => e.DroppedFiles)} changed file(s) "
            + $"({List(partly.Select(e => e.Name))}); {lostFiles.Count} file(s) are counted from fewer entries than measured them "
            + $"({List(lostFiles)}). Re-run them to count them."
        );
      if (noData.Count > 0)
        warnings.Add(
          $"NO DATA: {noData.Count} test project(s) or example(s) have no passing run ({List(noData.Select(p => p.AssemblyName))}). "
            + "Lines only they reach count as uncovered."
        );
      if (filtered.Count > 0)
        warnings.Add(
          $"FILTERED: {List(filtered.Select(e => $"{e.Name} ({FilterNote(e.Filter)})"))}. Lines only the excluded tests reach count as uncovered."
        );
      if (notRun > 0)
        warnings.Add(
          $"PARTIAL: {notRun} test(s) in {counted.Count(e => e.TestsNotRun > 0)} test project(s) did not run"
            + (
              inactive.Count > 0
                ? $"; gated tiers not configured: {TierCounts(inactive, skipped)}"
                : ""
            )
            + ". Lines only they reach count as uncovered."
        );
      if (!run.ExamplesMeasured)
        warnings.Add(
          "INTEGRATION NOT MEASURED: no counted example entry, so integration coverage is shown as —, never 0%."
        );
      foreach (var s in staleSkips)
        warnings.Add($"CONTRACT WARNING [stale-skip] {s}");

      var verdict = warnings.Count > 0 ? "passed with warnings" : "passed";
      var tool =
        $"{reference.CoverageTool} {reference.CoverageToolVersion} ({reference.Instrumentation})";
      var collecting = runs.Where(r => counted.Any(e => e.RunId == r.RunId))
        .DefaultIfEmpty(reference)
        .ToList();
      var from = collecting.Select(r => r.StartedAt).Min(StringComparer.Ordinal) ?? "";
      var to = collecting.Select(r => r.FinishedAt).Max(StringComparer.Ordinal) ?? "";

      var provenance = entries
        .Select(e => new EntryProvenance
        {
          Entry = e.Name,
          Kind = e.Kind,
          State = e.Stale ? "stale" : "counted",
          RunId = e.RunId,
          Age = Age(stagedAt, e.RunStartedAt),
          Filter = FilterNote(e.Filter),
          LatestFailure =
            e.NewerFailureRunId.Length > 0 ? $"{e.NewerFailureRunId} ({e.NewerFailure})" : "",
          DroppedFiles = e.DroppedFiles,
          Note =
            e.Stale ? e.StaleReason
            : e.DroppedFiles > 0
              ? $"{e.DroppedFiles} changed file(s) not counted: {List(e.DroppedPaths.Split(';', StringSplitOptions.RemoveEmptyEntries))}"
            : "",
        })
        .Concat(
          noData.Select(p => new EntryProvenance
          {
            Entry = p.AssemblyName,
            Kind = p.ProjectType == "Example" ? "example" : "project",
            State = "no data",
            RunId = "",
            Age = "",
            Filter = "",
            LatestFailure = "",
            DroppedFiles = 0,
            Note = p.NoDataReason,
          })
        )
        .OrderBy(e => e.Kind == "example")
        .ThenBy(e => e.Entry, StringComparer.Ordinal)
        .ToList();

      var overlay = run.Mode == "overlay";
      var dirty = run.Dirty ? " + uncommitted changes (DIRTY)" : "";
      var banner = new List<string>
      {
        overlay
          ? $"overlay of {runs.Count} run(s) · commit {Short(run.CommitSha)}{dirty} · collected {from} → {to}"
          : $"run {run.StagedId} · commit {Short(run.CommitSha)}{dirty} · collected {from}",
        $"{tool} · settings {Short(run.RunSettings.Sha256)} · examples {(run.ExamplesMeasured ? "measured" : "not measured")}"
          + $" · contract {verdict}"
          + (
            notRun > 0
              ? $" · {notRun} tests not run (tiers off: {(inactive.Count > 0 ? string.Join(", ", inactive) : "none")})"
              : ""
          ),
      };
      if (stale.Count + partly.Count + noData.Count + filtered.Count + failedSince.Count > 0)
        banner.Add(
          $"{counted.Count} entries counted · {partly.Count} partly stale ({lostFiles.Count} file(s) lost) · {stale.Count} stale (grey) · {noData.Count} no data · "
            + $"{filtered.Count} filtered · {failedSince.Count} latest attempt failed"
        );

      return new ReportHeader
      {
        RunId = run.StagedId,
        Mode = run.Mode,
        StagedTree = run.StagedTree,
        StagedAt = run.StagedAt,
        CommitSha = run.CommitSha,
        Branch = run.Branch,
        Dirty = run.Dirty,
        CollectedFrom = from,
        CollectedTo = to,
        Runs = runs.Select(r =>
            $"{r.RunId} ({r.ScopeKind}{(r.Filtered ? $", {FilterNote(r.Filter)}" : "")}; "
            + $"{r.Supplies} entr{(r.Supplies == 1 ? "y" : "ies")}; {Age(stagedAt, r.StartedAt)} old)"
          )
          .ToList(),
        Entries = provenance,
        IntegrationMeasured = run.ExamplesMeasured,
        IgnoredRuns = run.IgnoredRuns.Select(i => $"{i.RunId}: {i.Reason}").ToList(),
        CoverageTool = tool,
        Toolchain = $".NET SDK {reference.DotnetSdk}, {reference.Configuration}",
        RunSettings = run.RunSettings,
        GatedTiers = reference.GatedTiers,
        SkippedTests = skipped,
        ContractVerdict = verdict,
        DeclaredSkips = declared.Select(p => $"{p.AssemblyName}: {p.DeclaredSkip}").ToList(),
        EmptyReportsAccepted = run.EmptyReportsAccepted,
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
        Banner = banner,
      };
    };
  }

  /// <summary>A filter said plainly: <c>TestCategory!=RequiresDocker</c> is "RequiresDocker tests excluded".</summary>
  internal static string FilterNote(string filter)
  {
    if (filter.Length == 0)
      return "";
    var m = ExcludedCategory.Match(filter);
    return m.Success ? $"{m.Groups[1].Value} tests excluded" : $"filter {filter}";
  }

  /// <summary>How long before <paramref name="stagedAt"/> a run started: <c>12m</c>, <c>5h</c>, <c>3d</c>.</summary>
  internal static string Age(DateTimeOffset? stagedAt, string startedAt)
  {
    var started = Instant(startedAt);
    if (stagedAt is null || started is null)
      return "";
    var age = stagedAt.Value - started.Value;
    if (age < TimeSpan.Zero)
      age = TimeSpan.Zero;
    return age.TotalHours < 1 ? $"{(int)age.TotalMinutes}m"
      : age.TotalHours < 48 ? $"{(int)age.TotalHours}h"
      : $"{(int)age.TotalDays}d";
  }

  private static DateTimeOffset? Instant(string iso) =>
    DateTimeOffset.TryParse(
      iso,
      CultureInfo.InvariantCulture,
      DateTimeStyles.AssumeUniversal,
      out var t
    )
      ? t
      : null;

  /// <summary>Up to eight names, then how many more.</summary>
  private static string List(IEnumerable<string> names)
  {
    var all = names.ToList();
    return all.Count <= 8
      ? string.Join(", ", all)
      : $"{string.Join(", ", all.Take(8))} and {all.Count - 8} more";
  }

  private static readonly Regex ExcludedCategory =
    new(@"^\s*TestCategory\s*!=\s*(\w+)\s*$", RegexOptions.Compiled);

  private static string Short(string sha) => sha.Length > 8 ? sha[..8] : sha;

  private static readonly Regex Count = new(@"\s*\(x(\d+)\)\s*$", RegexOptions.Compiled);
  private static readonly Regex Prefix =
    new(@"^(?:\w+:\s*)?(?:OneTimeSetUp:\s*)?", RegexOptions.Compiled);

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
    : reason.Contains("FLOWTHRU_S3_TEST", StringComparison.Ordinal)
    || reason.Contains("[aws-s3]", StringComparison.Ordinal)
      ? "s3_live"
    : reason.Contains("SPARK_HOME", StringComparison.Ordinal) ? "spark"
    : "";

  private static string TierCounts(List<string> inactive, List<SkippedTests> skipped) =>
    string.Join(
      ", ",
      inactive.Select(t => $"{t} ({TierNote(skipped.Where(s => s.Tier == t).Sum(s => s.Count))})")
    );

  /// <summary>How many tests an unconfigured tier kept from running.</summary>
  internal static string TierNote(int count) => count > 0 ? $"{count} tests" : "no test needed it";

#if FUNIT_ENABLED
  /// <summary>FUnit tests for <see cref="BuildReportHeaderStep"/>.</summary>
  public class Tests : FUnitContext
  {
    private static CoverageEntryRow Entry(string name, int notRun = 0, string reasons = "") =>
      BuildLineFactsStep.Tests.Entry(name, notRun: notRun) with
      {
        NotRunReasons = reasons,
      };

    private ReportHeader Run(
      CoverageRunRecord run,
      CoverageEntryRow[] entries,
      params ProjectManifestEntry[] projects
    ) => Run(run, [run.ReferenceRun], entries, projects);

    private ReportHeader Run(
      CoverageRunRecord run,
      CoverageRunInfo[] runs,
      CoverageEntryRow[] entries,
      params ProjectManifestEntry[] projects
    ) =>
      Invoke(
        BuildReportHeaderStep.Create(),
        (run, runs, entries, projects, Array.Empty<DroppedCoverageRow>())
      );

    [FUnitStepTest(typeof(BuildReportHeaderStep))]
    public void CleanCompleteRun_PassesWithoutWarnings()
    {
      var run = Catalogs.Catalog.Fixtures.Record(examples: true);
      var header = Run(run, [Entry("Pkg.Tests")], Catalogs.Catalog.Fixtures.Project("Pkg.Tests"));

      Assert.That(
        (header.ContractVerdict, header.Warnings.Count, header.Mode),
        Is.EqualTo(("passed", 0, "single-run"))
      );
      Assert.That(header.Banner[0], Does.StartWith("run lib · commit 785054b6 · collected"));
      Assert.That(
        header.Banner[1],
        Does.StartWith("Microsoft Code Coverage 18.13.0 (dynamic) · settings 62a9eca9")
      );
      Assert.That(header.Banner.Count, Is.EqualTo(2));
      Assert.That(
        header.Entries.Select(e => (e.Entry, e.State, e.RunId, e.Age)),
        Is.EqualTo(new[] { ("Pkg.Tests", "counted", "lib", "20m") })
      );
    }

    [FUnitStepTest(typeof(BuildReportHeaderStep))]
    public void DirtyPartialRunWithoutExamples_SaysSoAtTheTop()
    {
      var run = Catalogs.Catalog.Fixtures.Record() with { Dirty = true };
      var header = Run(
        run,
        [
          Entry(
            "Pkg.Tests",
            16,
            "NotExecuted: Set FLOWTHRU_PG_TEST_CONNSTRING to run. (x15) | NotExecuted: Benchmark (x1)"
          ),
        ]
      );

      Assert.That(header.ContractVerdict, Is.EqualTo("passed with warnings"));
      Assert.That(header.Warnings[0], Does.StartWith("DIRTY TREE"));
      Assert.That(
        header.Warnings[1],
        Does.Contain("16 test(s)").And.Contain("postgres (15 tests)")
      );
      Assert.That(header.Warnings[2], Does.StartWith("INTEGRATION NOT MEASURED"));
      Assert.That(
        header.SkippedTests.Select(s => (s.Count, s.Tier, s.Reason)),
        Is.EqualTo(
          new[]
          {
            (15, "postgres", "Set FLOWTHRU_PG_TEST_CONNSTRING to run."),
            (1, "", "Benchmark"),
          }
        )
      );
      Assert.That(header.Banner[0], Does.Contain("DIRTY"));
    }

    [FUnitStepTest(typeof(BuildReportHeaderStep))]
    public void StaleSkips_Warn_AndSkipsAndEmptyReportsAreDisclosed()
    {
      var run = Catalogs.Catalog.Fixtures.Record(examples: true) with
      {
        EmptyReportsAccepted = ["Umbrella.Tests"],
        UnknownDeclaredSkips = ["Gone.Tests"],
      };
      var header = Run(
        run,
        [],
        Catalogs.Catalog.Fixtures.Project("Packaging.Tests", "IntegrationTest") with
        {
          Measured = false,
          DeclaredSkip = "tests the nupkgs",
        },
        Catalogs.Catalog.Fixtures.Project("Pkg.Tests") with
        {
          DeclaredSkip = "stale",
        }
      );

      Assert.That(header.ContractVerdict, Is.EqualTo("passed with warnings"));
      Assert.That(
        header.Warnings.Where(w => w.StartsWith("CONTRACT WARNING", StringComparison.Ordinal)),
        Is.EqualTo(
          new[]
          {
            "CONTRACT WARNING [stale-skip] Gone.Tests: names no project of the solution",
            "CONTRACT WARNING [stale-skip] Pkg.Tests: declared skipped, but the run measured it",
          }
        )
      );
      Assert.That(
        header.DeclaredSkips,
        Is.EqualTo(new[] { "Packaging.Tests: tests the nupkgs", "Pkg.Tests: stale" })
      );
      Assert.That(header.EmptyReportsAccepted, Is.EqualTo(new[] { "Umbrella.Tests" }));
    }

    /// <summary>
    /// The overlay says, per entry, which run it came from and how old it is,
    /// and warns about what is stale, missing, failing since, or filtered.
    /// </summary>
    [FUnitStepTest(typeof(BuildReportHeaderStep))]
    public void Overlay_SaysWhatIsStaleMissingFailedAndFiltered()
    {
      var hook = Catalogs.Catalog.Fixtures.Run("hook", "partial") with
      {
        StartedAt = "2026-12-13T01:55:00Z",
        FinishedAt = "2026-12-13T01:56:00Z",
        Filtered = true,
        Filter = "TestCategory!=RequiresDocker",
      };
      var full = Catalogs.Catalog.Fixtures.Run("full") with
      {
        StartedAt = "2026-12-10T02:00:00Z",
        Supplies = 2,
      };
      var run = Catalogs.Catalog.Fixtures.Record(examples: true, reference: hook, mode: "overlay");
      var header = Run(
        run,
        [hook, full],
        [
          Entry("Pkg.Tests") with
          {
            RunId = "hook",
            RunStartedAt = hook.StartedAt,
            RunScope = "partial",
            Filtered = true,
            Filter = "TestCategory!=RequiresDocker",
          },
          Entry("Peer.Tests", 4, "NotExecuted: Benchmark (x4)") with
          {
            RunId = "full",
            RunStartedAt = full.StartedAt,
            Stale = true,
            StaleReason = "1 file(s) changed since: src/core/Peer/B.cs",
            NewerFailureRunId = "hook",
            NewerFailure = "tests-failed",
          },
          Entry("Iris") with
          {
            Kind = "example",
            RunId = "hook",
            RunStartedAt = hook.StartedAt,
            DroppedFiles = 1,
            DroppedPaths = "src/core/Pkg/A.cs",
          },
        ],
        Catalogs.Catalog.Fixtures.Project("Ex", "Example") with
        {
          Measured = false,
          StagedMode = "overlay",
          NoDataReason = "no run measured it",
        }
      );

      Assert.That(
        header.Warnings,
        Is.EqualTo(
          new[]
          {
            "LATEST ATTEMPT FAILED: Peer.Tests (run hook: tests-failed). Each shows its last passing result instead.",
            "STALE: 1 entry (Peer.Tests) whose tests, settings or build changed since, or measured with other coverage settings: greyed, and excluded from every total. Re-run them to count them.",
            "PARTLY STALE: 1 entry lost 1 changed file(s) (Iris); 1 file(s) are counted from fewer entries than measured them (src/core/Pkg/A.cs). Re-run them to count them.",
            "NO DATA: 1 test project(s) or example(s) have no passing run (Ex). Lines only they reach count as uncovered.",
            "FILTERED: Pkg.Tests (RequiresDocker tests excluded). Lines only the excluded tests reach count as uncovered.",
          }
        )
      );
      Assert.That(
        header.Entries.Select(e =>
          (e.Entry, e.State, e.RunId, e.Age, e.Filter, e.LatestFailure, e.DroppedFiles)
        ),
        Is.EqualTo(
          new[]
          {
            ("Peer.Tests", "stale", "full", "3d", "", "hook (tests-failed)", 0),
            ("Pkg.Tests", "counted", "hook", "5m", "RequiresDocker tests excluded", "", 0),
            ("Ex", "no data", "", "", "", "", 0),
            ("Iris", "counted", "hook", "5m", "", "", 1),
          }
        )
      );
      Assert.That(header.SkippedTests, Is.Empty, "a stale entry's skipped tests are in no total");
      Assert.That(
        header.Banner[0],
        Does.StartWith(
          "overlay of 2 run(s) · commit 785054b6 · collected 2026-12-13T01:55:00Z → 2026-12-13T01:56:00Z"
        )
      );
      Assert.That(
        header.Banner[2],
        Is.EqualTo(
          "2 entries counted · 1 partly stale (1 file(s) lost) · 1 stale (grey) · 1 no data · 1 filtered · 1 latest attempt failed"
        )
      );
      Assert.That(
        header.Runs,
        Is.EqualTo(
          new[]
          {
            "hook (partial, RequiresDocker tests excluded; 1 entry; 5m old)",
            "full (full; 2 entries; 3d old)",
          }
        )
      );
      Assert.That(
        header.Entries.Single(e => e.Entry == "Iris").Note,
        Is.EqualTo("1 changed file(s) not counted: src/core/Pkg/A.cs")
      );
    }
  }
#endif
}
