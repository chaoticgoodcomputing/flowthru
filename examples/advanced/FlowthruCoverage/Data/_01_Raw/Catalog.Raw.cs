using System.Collections.Generic;
using System.Text.RegularExpressions;
using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;
using Flowthru.Data.Storage;
using FlowthruCoverage.Data._01_Raw.Schemas;
#if FUNIT_ENABLED
using Flowthru.Step.Testing;
#endif

namespace FlowthruCoverage.Data;

/// <summary>
/// Raw layer: one staged coverage run, exactly as <c>scripts/stage-coverage.mjs</c>
/// copied and derived it from the run's manifest, plus the report template.
/// </summary>
/// <remarks>
/// <para>
/// These items carry the whole coverage input contract. No flow writes them,
/// so their checks run at pre-flight and again before a step reads them
/// (<c>BeforeRead</c>): a failed, unfinished, filtered or incomplete run, runs
/// from two commits or two builds, a profiler that never attached, URL or
/// unresolvable source paths, and reports with nothing instrumented all stop
/// the flow before any step runs.
/// </para>
/// <para>
/// Every check judges one item. Where a rule relates two inputs, staging
/// writes the facts it needs into the item the rule is about: each entry row
/// carries its own commit and build id next to the staged run's, each solution
/// project says whether it was measured or declared skipped, and each source
/// file carries the highest line any report instruments in it. The labels open
/// with the contract point they enforce, in brackets.
/// </para>
/// </remarks>
public partial class Catalog
{
  /// <summary>
  /// When a contract rule runs: at pre-flight, on a sample of the rows (the
  /// whole value for a single-value item, every row at <c>--validation-depth
  /// deep</c>), and on every row again before the first step reads the item.
  /// </summary>
  private const CheckAt Contract = CheckAt.PreFlightSample | CheckAt.PreFlightFull | CheckAt.BeforeRead;

  private static readonly Regex Sha1 = new("^[0-9a-f]{40}$", RegexOptions.Compiled);
  private static readonly Regex Sha256 = new("^[0-9a-f]{64}$", RegexOptions.Compiled);

  /// <summary>The staged run record: which runs, which commit, which tool and settings.</summary>
  public IItem<CoverageRunRecord> CoverageRun =>
    Declare(
      Item.Of<CoverageRunRecord>("CoverageRun")
        .ReadOnly()
        .CheckConformsToSchema()
        .Check(
          condition: r => r.Schema == "flowthru.coverage-staged/v2",
          label: "staged data should use a known schema"
        )
        .Check(condition: r => r.LibraryRun.Status == "passed", label: "[run-status] library run should have passed", at: Contract)
        .Check(
          condition: r => r.LibraryRun.FinishedAt.Length > 0,
          label: "[run-status] library run should have finished", at: Contract
        )
        .Check(condition: r => !r.LibraryRun.Filtered, label: "[run-status] library run should not be filtered", at: Contract)
        .Check(
          condition: r => r.LibraryRun.CompleteLibrarySet,
          label: "[complete-set] library run should measure every library test project", at: Contract
        )
        .Check(
          condition: r =>
            r.ExamplesRun is null
            || (
              r.ExamplesRun.Status == "passed"
              && r.ExamplesRun.FinishedAt.Length > 0
              && !r.ExamplesRun.Filtered
            ),
          label: "[run-status] examples run should have passed", at: Contract
        )
        .Check(
          condition: r => r.ExamplesRun is null || r.ExamplesRun.ExampleSelection == "all",
          label: "[complete-set] examples run should measure every example", at: Contract
        )
        .Check(
          condition: r =>
            Sha1.IsMatch(r.CommitSha)
            && r.LibraryRun.CommitSha == r.CommitSha
            && (r.ExamplesRun is null || r.ExamplesRun.CommitSha == r.CommitSha),
          label: "[single-sha] runs should measure one commit", at: Contract
        )
        .Check(
          condition: r =>
            r.LibraryRun.BuildId.Length > 0 && (r.ExamplesRun is null || SameBuild(r.LibraryRun, r.ExamplesRun)),
          label: "[same-build] runs should measure one build", at: Contract
        )
        .Check(
          condition: r =>
            Sha256.IsMatch(r.RunSettings.Sha256)
            && r.RunSettings.Sha256 == r.LibraryRun.RunSettingsSha256
            && r.RunSettings.ModuleInclude.Count > 0
            && r.LibraryRun.CoverageTool.Length > 0
            && r.LibraryRun.CoverageToolVersion.Length > 0,
          label: "[exclusions] coverage tool and settings should be disclosed", at: Contract
        )
        // Static instrumentation rewrites the assemblies under test on disk; a
        // run that used it may have measured a half-restored build.
        .Check(
          condition: r =>
            r.RunSettings.DynamicManagedInstrumentation
            && !r.RunSettings.StaticManagedInstrumentation
            && r.LibraryRun.Instrumentation == "dynamic",
          label: "[exclusions] instrumentation should be dynamic only", at: Contract
        )
        // A dirty tree is measured honestly (the digest says exactly what was
        // measured), but the numbers describe code no commit holds.
        .Check(
          condition: r => !r.Dirty,
          label: "measured tree should be clean",
          severity: CheckSeverity.Warn
        )
        .Check(
          condition: r => r.UnknownDeclaredSkips.Count == 0,
          label: "[stale-skip] declared skips should name projects of the solution", at: Contract,
          severity: CheckSeverity.Warn
        )
        .Observe(metric: r => r.LibraryRun.RunId, label: "library run")
        .Observe(metric: r => r.ExamplesRun?.RunId ?? "none", label: "examples run")
        .Observe(
          metric: r => $"{r.LibraryRun.CoverageTool} {r.LibraryRun.CoverageToolVersion} ({r.LibraryRun.Instrumentation})",
          label: "coverage tool"
        )
        .Observe(
          metric: r => string.Join(", ", r.LibraryRun.EmptyReportsAccepted.DefaultIfEmpty("none")),
          label: "empty reports accepted (target has no code)"
        )
        .Observe(
          metric: r =>
            string.Join(
              ", ",
              r.LibraryRun.GatedTiers.Where(t => !t.Active).Select(t => t.Name).DefaultIfEmpty("none")
            ),
          label: "gated tiers that did not run"
        )
        .Bind(b => b.Json().OnLocal(Roots.Staged).At("staged.json"))
    );

  /// <summary>One row per measured test project or example.</summary>
  public IItem<IEnumerable<CoverageEntryRow>> CoverageEntries =>
    Declare(
      Item.Of<IEnumerable<CoverageEntryRow>>("CoverageEntries")
        .ReadOnly()
        .CheckConformsToSchema()
        .CheckEach(condition: e => e.Status == "ok", label: "[run-status] every entry should have passed", at: Contract)
        .CheckEach(condition: e => !e.Filtered, label: "[run-status] no entry should be filtered", at: Contract)
        .CheckEach(
          condition: e => Sha1.IsMatch(e.CommitSha) && e.CommitSha == e.StagedCommitSha,
          label: "[single-sha] every entry should measure the staged commit", at: Contract
        )
        .CheckEach(
          condition: e => e.BuildId.Length > 0 && e.BuildId == e.StagedBuildId,
          label: "[same-build] every entry should measure the library run's build", at: Contract
        )
        .CheckEach(
          condition: e => e.Kind is "project" or "example",
          label: "every entry should be a project or an example"
        )
        .CheckEach(
          condition: e =>
            e.Kind == "example" ? e.ProjectType == "Example" : e.ProjectType is "LibraryTest" or "IntegrationTest",
          label: "[complete-set] every entry should be a test project or example of the solution", at: Contract
        )
        .CheckEach(
          condition: e => e.ProfilerInitialized,
          label: "[collection] the coverage profiler should have attached", at: Contract
        )
        .CheckEach(
          condition: e => e.LinesValid > 0 || e.EmptyReportAccepted,
          label: "[collection] every report should have instrumented lines", at: Contract
        )
        // The profiler reports only the assemblies a test loads, so the tests
        // of a target with no code (the umbrella package) may load none. That
        // is the one empty report the runner accepts; it is never staged.
        .CheckEach(
          condition: e =>
            !e.EmptyReportAccepted
            || (e.TargetState == "target-has-no-code" && e.LinesValid == 0 && e.XmlFile.Length == 0),
          label: "[collection] only a test project whose target has no code may have an empty report", at: Contract
        )
        .CheckEach(
          condition: e => e.TargetState != "measured" || e.TargetLinesCovered > 0,
          label: "[collection] every target with code should be hit", at: Contract
        )
        .CheckEach(
          condition: e => e.Kind != "example" || e.LinesCovered > 0,
          label: "[collection] every example should hit library code", at: Contract
        )
        .Check(
          condition: r => r.DuplicateValues(e => e.Name).MustBe(0),
          label: "entry names should be unique"
        )
        .Check(condition: r => r.RowCount().MustBeGreaterThan(0), label: "should not be empty")
        .Observe(
          metric: rows => rows.Count(e => e.TestsNotRun > 0),
          label: "entries with tests that did not run"
        )
        .Bind(b => b.Csv().OnLocal(Roots.Staged).At("entries.csv"))
    );

  /// <summary>One row per (entry, instrumented assembly), as the runner counted it.</summary>
  public IItem<IEnumerable<CoveragePackageRow>> CoveragePackages =>
    Declare(
      Item.Of<IEnumerable<CoveragePackageRow>>("CoveragePackages")
        .ReadOnly()
        .CheckConformsToSchema()
        .Check(
          condition: r => r.DuplicateValues(p => (p.Entry, p.Package)).MustBe(0),
          label: "assemblies should be listed once per entry"
        )
        .CheckEach(
          condition: p => !p.IsTarget || p.LinesValid == 0 || !p.ZeroHit,
          label: "[collection] no target assembly with code should be zero-hit", at: Contract
        )
        .Bind(b => b.Csv().OnLocal(Roots.Staged).At("packages.csv"))
    );

  /// <summary>Each entry's Cobertura report, named <c>{Entry}.xml</c>.</summary>
  #region docs:item-xml
  public IItem<DirectoryOf<CoberturaReport>> CoverageXmlFiles =>
    Declare(
      Item.Of<DirectoryOf<CoberturaReport>>("CoverageXmlFiles")
        .ReadOnly()
        .Check(
          condition: d => d.Values.All(r => r.Sources.Count == 1),
          label: "[paths] each report should name one source directory", at: Contract
        )
        .Check(
          condition: d => d.Values.All(r => r.LinesValid > 0),
          label: "[collection] each report should have instrumented lines", at: Contract
        )
        .Check(
          condition: d => !Filenames(d).Any(IsUrl),
          label: "[paths] class filenames should not be urls", at: Contract
        )
        .Check(
          condition: d => Filenames(d).All(f => IsUrl(f) || IsRelative(f)),
          label: "[paths] class filenames should be relative to their report's source", at: Contract
        )
        .Check(
          condition: d => d.Values.All(TotalsCountUniqueLines),
          label: "[xml-reconciles] each report's totals should count its own unique lines", at: Contract
        )
        .Check(
          condition: d => AssembliesMeasuredDifferently(d).Count == 0,
          label: "[same-build] each assembly should have the same instrumented lines in every report", at: Contract
        )
        .Observe(metric: d => d.Count, label: "reports")
        .Observe(
          metric: d => string.Join(", ", AssembliesMeasuredDifferently(d).DefaultIfEmpty("none")),
          label: "assemblies measured differently between reports"
        )
        .Bind(b =>
          b.Directory(file => file.Xml())
            .OnLocal(Roots.Staged)
            .At("coverage")
            .WithFilePattern("*.xml")
        )
    );
  #endregion

  /// <summary>
  /// The solution's projects, from <c>Flowthru.slnx</c> and the csproj files,
  /// with whether the staged run had to measure each and whether it did.
  /// </summary>
  public IItem<IEnumerable<ProjectManifestEntry>> ProjectManifest =>
    Declare(
      Item.Of<IEnumerable<ProjectManifestEntry>>("ProjectManifest")
        .ReadOnly()
        .CheckConformsToSchema()
        .Check(
          condition: r => r.DuplicateValues(p => p.AssemblyName).MustBe(0),
          label: "assembly names should be unique"
        )
        .CheckEach(
          condition: p =>
            p.ProjectType
              is "Library"
                or "LibraryTest"
                or "IntegrationTest"
                or "TestSupport"
                or "Example"
                or "ExampleSupport",
          label: "every project type should be known"
        )
        .CheckEach(
          condition: p => !p.CoverageExpected || p.Measured || p.DeclaredSkip.Length > 0,
          label: "[complete-set] every test project and staged example should be measured or declared skipped", at: Contract
        )
        .CheckEach(
          condition: p => p.DeclaredSkip.Length == 0 || !p.Measured,
          label: "[stale-skip] a declared skip should not name a measured project", at: Contract,
          severity: CheckSeverity.Warn
        )
        .Bind(b => b.Csv().OnLocal(Roots.Staged).At("projects.csv"))
    );

  /// <summary>
  /// Every <c>.cs</c> file under <c>src/</c> at the measured commit, with its
  /// owning Library project, exact line count and the highest line any report
  /// instruments in it.
  /// </summary>
  public IItem<IEnumerable<SrcInventoryEntry>> SrcInventory =>
    Declare(
      Item.Of<IEnumerable<SrcInventoryEntry>>("SrcInventory")
        .ReadOnly()
        .CheckConformsToSchema()
        .Check(
          condition: r => r.DuplicateValues(e => e.RepoPath).MustBe(0),
          label: "repo paths should be unique"
        )
        .CheckEach(
          condition: e => e.InSource,
          label: "[paths] every reported file should be a source file at the measured commit", at: Contract
        )
        .CheckEach(
          condition: e => e.ReportedMaxLine == 0 || e.AssemblyName.Length > 0,
          label: "[paths] every reported file should be owned by a library", at: Contract
        )
        .CheckEach(
          condition: e => e.ReportedMaxLine <= e.TotalLines,
          label: "[paths] no reported line should be past the end of its file", at: Contract
        )
        .Bind(b => b.Csv().OnLocal(Roots.Staged).At("src_inventory.csv"))
    );

  /// <summary>
  /// Markdown template for the unit-coverage report — agent instructions and
  /// report structure live here, separate from the pipeline source. The step
  /// substitutes <c>{{token}}</c> placeholders with computed data fragments.
  /// </summary>
  public IItem<string> UnitCoverageReportTemplate =>
    Declare(
      Item.Of<string>("UnitCoverageReportTemplate")
        .CheckConformsToSchema()
        .Bind(b => b.Text().OnLocal(Roots.Templates).At("unit_coverage_report.md"))
    );

  private static bool SameBuild(CoverageRunInfo library, CoverageRunInfo examples) =>
    library.BuildId == examples.BuildId
    && library.Dirty == examples.Dirty
    && library.DiffSha256 == examples.DiffSha256
    && library.Configuration == examples.Configuration
    && library.CoverageTool == examples.CoverageTool
    && library.CoverageToolVersion == examples.CoverageToolVersion
    && library.RunSettingsSha256 == examples.RunSettingsSha256;

  private static IEnumerable<string> Filenames(DirectoryOf<CoberturaReport> reports) =>
    reports.Values.SelectMany(r => r.Packages).SelectMany(p => p.Classes).Select(c => c.Filename);

  private static bool IsUrl(string filename) =>
    filename.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
    || filename.StartsWith("http://", StringComparison.OrdinalIgnoreCase);

  private static bool IsRelative(string filename) =>
    filename.Length > 0
    && !Path.IsPathRooted(filename)
    && !filename.Split('/', '\\').Contains("..");

  /// <summary>
  /// Whether a report's root totals are what its own lines add up to: per
  /// assembly, unique (file, line) pairs, covered when any of them ran.
  /// </summary>
  private static bool TotalsCountUniqueLines(CoberturaReport report)
  {
    var valid = 0;
    var covered = 0;
    foreach (var package in report.Packages)
    {
      var lines = new Dictionary<(string, int), bool>();
      foreach (var cls in package.Classes)
      foreach (var line in cls.Lines)
        lines[(cls.Filename, line.Number)] = lines.GetValueOrDefault((cls.Filename, line.Number)) || line.Hits > 0;
      valid += lines.Count;
      covered += lines.Values.Count(ran => ran);
    }
    return valid == report.LinesValid && covered == report.LinesCovered;
  }

  /// <summary>
  /// Assemblies whose instrumented (absolute file, line) set differs between
  /// two reports that contain them. One build instruments an assembly the same
  /// way in every test process that loads it.
  /// </summary>
  private static List<string> AssembliesMeasuredDifferently(DirectoryOf<CoberturaReport> reports)
  {
    var seen = new Dictionary<string, HashSet<(string, int)>>(StringComparer.Ordinal);
    var differ = new SortedSet<string>(StringComparer.Ordinal);
    foreach (var report in reports.Values)
    {
      var source = report.Sources.Count == 1 ? report.Sources[0] : "";
      foreach (var package in report.Packages)
      {
        var set = new HashSet<(string, int)>();
        foreach (var cls in package.Classes)
        foreach (var line in cls.Lines)
          set.Add((Path.Join(source, cls.Filename), line.Number));
        if (!seen.TryGetValue(package.Name, out var first))
          seen[package.Name] = set;
        else if (!first.SetEquals(set))
          differ.Add(package.Name);
      }
    }
    return [.. differ];
  }

#if FUNIT_ENABLED
  // ── Item tests ──────────────────────────────────────────────────────────
  //
  // Each contract rule above has a test that breaks it, so a rule that could
  // never fail can't hide here. Each fixture under Fixtures/contract/ is a
  // valid baseline (the item's valid.json) with one fact changed, and its
  // [Fails] attributes are the exact set of checks that change breaks.
  //
  // The reports are the exception: a fixture file can't hold a directory of
  // reports, so CoverageXmlFiles' tests build the reports in code and assert
  // the failures in the body, still by message. Fixtures below also builds
  // the rows other steps' tests start from.

  internal static class Fixtures
  {
    /// <summary>True when exactly these checks failed.</summary>
    public static bool FailedExactly(ItemReport report, params string[] labels) =>
      labels.All(report.Failed) && report.Failures.Count == labels.Length;

    public const string Commit = "785054b6c7f1d2e3a4b5c6d7e8f90a1b2c3d4e5f";
    public const string RunSettingsSha =
      "62a9eca9754687a9c1e3f082f306ef2246b18849df1ba8da45de32df111378cd";
    public const string Build = "785054b6+clean/Debug/Microsoft Code Coverage 18.13.0/62a9eca9";

    public static CoverageRunInfo Run(string runId = "lib") =>
      new()
      {
        RunId = runId,
        Status = "passed",
        StartedAt = "2026-12-13T01:39:23Z",
        FinishedAt = "2026-12-13T01:51:01Z",
        CommitSha = Commit,
        Branch = "main",
        Dirty = false,
        DiffSha256 = "",
        Configuration = "Debug",
        Build = "performed",
        CoverageTool = "Microsoft Code Coverage",
        CoverageToolVersion = "18.13.0",
        Instrumentation = "dynamic",
        BuildId = Build,
        DotnetSdk = "10.0.405",
        Filtered = false,
        Filter = "",
        ProjectSelection = "default",
        ExampleSelection = "all",
        CompleteLibrarySet = true,
        ExpectedLibraryProjects = ["Pkg.Tests"],
        UnselectedLibraryProjects = [],
        SelectedExamples = ["Ex"],
        EmptyReportsAccepted = [],
        RunSettingsSha256 = RunSettingsSha,
        GatedTiers = [new GatedTierState { Name = "postgres", Active = false }],
      };

    public static CoverageRunSettings Settings() =>
      new()
      {
        Path = "coverage.runsettings",
        Sha256 = RunSettingsSha,
        ModuleInclude = [@".*[\\/]Flowthru[^\\/]*\.dll$"],
        ModuleExclude = [@".*[\\/][^\\/]*\.Tests\.dll$"],
        AttributeExclude = [@"^System\.ObsoleteAttribute$"],
        SourceExclude = [@".*[\\/]obj[\\/].*\.cs$"],
        MergeDefaults = "module_paths=false; attributes=false; sources=false",
        SkipAutoProperties = true,
        DynamicManagedInstrumentation = true,
        StaticManagedInstrumentation = false,
        CollectFromChildProcesses = false,
      };

    public static CoverageRunRecord Record(
      CoverageRunInfo? library = null,
      CoverageRunInfo? examples = null
    ) =>
      new()
      {
        Schema = "flowthru.coverage-staged/v2",
        StagedAt = "2026-12-13T02:00:00Z",
        CommitSha = Commit,
        Dirty = false,
        DiffSha256 = "",
        TreeMode = "commit",
        ExamplesSource = examples is null ? "none" : "separate-run",
        LibraryRun = library ?? Run(),
        ExamplesRun = examples,
        RunSettings = Settings(),
        UnknownDeclaredSkips = [],
      };

    public static CoverageEntryRow Entry(string name = "Pkg.Tests", string kind = "project") =>
      new()
      {
        RunId = "lib",
        CommitSha = Commit,
        StagedCommitSha = Commit,
        BuildId = Build,
        StagedBuildId = Build,
        Kind = kind,
        Name = name,
        Csproj = kind == "project" ? $"tests/core/{name}/{name}.csproj" : "",
        ProjectType = kind == "project" ? "LibraryTest" : "Example",
        Status = "ok",
        Errors = "",
        Warnings = "",
        Filtered = false,
        TargetAssembly = kind == "project" ? "Pkg" : "",
        TargetProject = kind == "project" ? "src/core/Pkg/Pkg.csproj" : "",
        TargetHasCode = kind == "project",
        TargetLinesValid = kind == "project" ? 10 : 0,
        TargetLinesCovered = kind == "project" ? 8 : 0,
        TargetState = kind == "project" ? "measured" : "example",
        ProfilerInitialized = true,
        EmptyReportAccepted = false,
        XmlFile = $"{name}.xml",
        XmlSha256 = RunSettingsSha,
        LinesValid = 10,
        LinesCovered = 8,
        BranchesValid = 0,
        BranchesCovered = 0,
        SourceDir = "src/core/Pkg/",
        TestsPassed = 3,
        TestsFailed = 0,
        TestsNotRun = 0,
        NotRunReasons = "",
        DurationS = 1,
      };

    /// <summary>The umbrella's tests: a target with no code, an accepted empty report, no XML.</summary>
    public static CoverageEntryRow EmptyUmbrella() =>
      Entry("Umbrella.Tests") with
      {
        TargetAssembly = "Umbrella",
        TargetHasCode = false,
        TargetLinesValid = 0,
        TargetLinesCovered = 0,
        TargetState = "target-has-no-code",
        EmptyReportAccepted = true,
        XmlFile = "",
        XmlSha256 = "",
        LinesValid = 0,
        LinesCovered = 0,
        SourceDir = "",
      };

    public static ProjectManifestEntry Project(string name, string type = "LibraryTest") =>
      new()
      {
        AssemblyName = name,
        ProjectType = type,
        Subgroup = type is "Library" or "LibraryTest" ? "Core" : "",
        Csproj = $"tests/core/{name}/{name}.csproj",
        ProjectDir = $"tests/core/{name}/",
        InSolution = true,
        HasCode = true,
        CoverageExpected = type is "LibraryTest" or "IntegrationTest",
        Measured = type is "LibraryTest" or "IntegrationTest",
        DeclaredSkip = "",
      };

    public static SrcInventoryEntry File(string repoPath = "src/core/Pkg/A.cs", int reportedMaxLine = 12) =>
      new()
      {
        AssemblyName = "Pkg",
        RelativePath = repoPath["src/core/Pkg/".Length..],
        TotalLines = 20,
        RepoPath = repoPath,
        ExcludedByFile = "",
        ExcludeAttributes = "",
        InSource = true,
        ReportedMaxLine = reportedMaxLine,
      };

    /// <summary>A one-assembly report whose classes each hold lines 1 (covered) and 2 (not).</summary>
    public static CoberturaReport Report(params string[] filenames) =>
      Report(filenames, sources: ["/repo/src/core/Pkg/"]);

    public static CoberturaReport Report(string[] filenames, List<string> sources, string package = "Pkg") =>
      new()
      {
        LinesValid = 2 * filenames.Length,
        LinesCovered = filenames.Length,
        Sources = sources,
        Packages =
        [
          new CoberturaPackage
          {
            Name = package,
            Classes = filenames
              .Select(f => new CoberturaClass
              {
                Name = "Pkg.A",
                Filename = f,
                Lines = [new CoberturaLine { Number = 1, Hits = 1 }, new CoberturaLine { Number = 2, Hits = 0 }],
              })
              .ToList(),
          },
        ],
      };
  }

  [FUnitItemTests(nameof(CoverageRun))]
  public class CoverageRunTests : FUnitCatalogContext
  {
    [JsonFixture("Fixtures/contract/coverage_run/valid.json")]
    public void PassedCleanRun_PassesEveryRule(ItemReport<CoverageRunRecord> report) =>
      Assert.That(report.Observed<string>(label: "coverage tool"), Is.EqualTo("Microsoft Code Coverage 18.13.0 (dynamic)"));

    [JsonFixture("Fixtures/contract/coverage_run/unknown_schema.json")]
    [Fails(label: "staged data should use a known schema")]
    public void UnknownSchema_Fails() { }

    [JsonFixture("Fixtures/contract/coverage_run/failed_run.json")]
    [Fails(label: "[run-status] library run should have passed")]
    public void FailedRun_Fails() { }

    [JsonFixture("Fixtures/contract/coverage_run/unfinished_run.json")]
    [Fails(label: "[run-status] library run should have passed")]
    [Fails(label: "[run-status] library run should have finished")]
    public void UnfinishedRun_Fails() { }

    [JsonFixture("Fixtures/contract/coverage_run/filtered_run.json")]
    [Fails(label: "[run-status] library run should not be filtered")]
    public void FilteredRun_Fails() { }

    [JsonFixture("Fixtures/contract/coverage_run/partial_library_set.json")]
    [Fails(label: "[complete-set] library run should measure every library test project")]
    public void PartialLibrarySet_Fails() { }

    [JsonFixture("Fixtures/contract/coverage_run/failed_examples_run.json")]
    [Fails(label: "[run-status] examples run should have passed")]
    public void FailedExamplesRun_Fails() { }

    [JsonFixture("Fixtures/contract/coverage_run/partial_examples_run.json")]
    [Fails(label: "[complete-set] examples run should measure every example")]
    public void PartialExamplesRun_Fails() { }

    [JsonFixture("Fixtures/contract/coverage_run/record_other_commit.json")]
    [Fails(label: "[single-sha] runs should measure one commit")]
    public void RecordFromAnotherCommit_Fails() { }

    [JsonFixture("Fixtures/contract/coverage_run/examples_other_commit.json")]
    [Fails(label: "[single-sha] runs should measure one commit")]
    public void ExamplesFromAnotherCommit_Fail() { }

    [JsonFixture("Fixtures/contract/coverage_run/examples_other_tree.json")]
    [Fails(label: "[same-build] runs should measure one build")]
    public void ExamplesFromAnotherTree_Fail() { }

    [JsonFixture("Fixtures/contract/coverage_run/examples_other_tool_version.json")]
    [Fails(label: "[same-build] runs should measure one build")]
    public void ExamplesWithAnotherToolVersion_Fail() { }

    [JsonFixture("Fixtures/contract/coverage_run/undisclosed_settings.json")]
    [Fails(label: "[exclusions] coverage tool and settings should be disclosed")]
    public void UndisclosedRunSettings_Fail() { }

    [JsonFixture("Fixtures/contract/coverage_run/unnamed_tool_version.json")]
    [Fails(label: "[exclusions] coverage tool and settings should be disclosed")]
    public void UnnamedToolVersion_Fails() { }

    [JsonFixture("Fixtures/contract/coverage_run/static_instrumentation.json")]
    [Fails(label: "[exclusions] instrumentation should be dynamic only")]
    public void StaticInstrumentation_Fails() { }

    [JsonFixture("Fixtures/contract/coverage_run/dirty_tree.json")]
    [Fails(label: "measured tree should be clean")]
    public void DirtyTree_OnlyWarns(ItemReport<CoverageRunRecord> report) =>
      Assert.That(report.Errors, Is.Empty);

    [JsonFixture("Fixtures/contract/coverage_run/unknown_declared_skip.json")]
    [Fails(label: "[stale-skip] declared skips should name projects of the solution")]
    public void UnknownDeclaredSkip_OnlyWarns(ItemReport<CoverageRunRecord> report) =>
      Assert.That(report.Errors, Is.Empty);

    [JsonFixture("Fixtures/contract/coverage_run/valid.json")]
    public void ObservesTheAcceptedEmptyReportsAndTiersThatDidNotRun(ItemReport<CoverageRunRecord> report)
    {
      Assert.That(report.Observed<string>(label: "empty reports accepted (target has no code)"), Is.EqualTo("Umbrella.Tests"));
      Assert.That(report.Observed<string>(label: "gated tiers that did not run"), Is.EqualTo("postgres"));
    }
  }

  [FUnitItemTests(nameof(CoverageEntries))]
  public class CoverageEntriesTests : FUnitCatalogContext
  {
    [JsonFixture("Fixtures/contract/coverage_entries/valid.json")]
    public void ValidEntries_PassEveryRule() { }

    [JsonFixture("Fixtures/contract/coverage_entries/errored_entry.json")]
    [Fails(label: "[run-status] every entry should have passed")]
    public void ErroredEntry_Fails(ItemReport<CoverageEntryRow> report) =>
      Assert.That(report[label: "[run-status] every entry should have passed"].Offenders.Select(e => e.Name), Is.EqualTo(new[] { "Pkg.Tests" }));

    [JsonFixture("Fixtures/contract/coverage_entries/filtered_entry.json")]
    [Fails(label: "[run-status] no entry should be filtered")]
    public void FilteredEntry_Fails() { }

    [JsonFixture("Fixtures/contract/coverage_entries/other_commit.json")]
    [Fails(label: "[single-sha] every entry should measure the staged commit")]
    public void EntryFromAnotherCommit_Fails(ItemReport<CoverageEntryRow> report) =>
      Assert.That(report[label: "[single-sha] every entry should measure the staged commit"].Offenders.Select(e => e.Name), Is.EqualTo(new[] { "Ex" }));

    [JsonFixture("Fixtures/contract/coverage_entries/no_commit.json")]
    [Fails(label: "[single-sha] every entry should measure the staged commit")]
    public void EntryWithoutCommit_Fails() { }

    [JsonFixture("Fixtures/contract/coverage_entries/other_build.json")]
    [Fails(label: "[same-build] every entry should measure the library run's build")]
    public void EntryFromAnotherBuild_Fails() { }

    [JsonFixture("Fixtures/contract/coverage_entries/unknown_kind.json")]
    [Fails(label: "every entry should be a project or an example")]
    public void UnknownKind_Fails() { }

    [JsonFixture("Fixtures/contract/coverage_entries/outside_solution.json")]
    [Fails(label: "[complete-set] every entry should be a test project or example of the solution")]
    public void EntryOutsideTheSolution_Fails() { }

    [JsonFixture("Fixtures/contract/coverage_entries/profiler_not_attached.json")]
    [Fails(label: "[collection] the coverage profiler should have attached")]
    public void ProfilerNeverAttached_Fails() { }

    [JsonFixture("Fixtures/contract/coverage_entries/lines_valid_zero.json")]
    [Fails(label: "[collection] every report should have instrumented lines")]
    public void LinesValidZero_Fails() { }

    [JsonFixture("Fixtures/contract/coverage_entries/empty_report_target_with_code.json")]
    [Fails(label: "[collection] only a test project whose target has no code may have an empty report")]
    public void EmptyReportForATargetWithCode_Fails() { }

    [JsonFixture("Fixtures/contract/coverage_entries/target_not_hit.json")]
    [Fails(label: "[collection] every target with code should be hit")]
    public void TargetNeverHit_Fails() { }

    [JsonFixture("Fixtures/contract/coverage_entries/example_hit_nothing.json")]
    [Fails(label: "[collection] every example should hit library code")]
    public void ExampleThatHitNothing_Fails() { }

    [JsonFixture("Fixtures/contract/coverage_entries/duplicate_name.json")]
    [Fails(label: "entry names should be unique")]
    public void DuplicateEntry_Fails() { }

    [JsonFixture("Fixtures/contract/coverage_entries/none.json")]
    [Fails(label: "should not be empty")]
    public void NoEntries_Fail() { }
  }

  [FUnitItemTests(nameof(CoveragePackages))]
  public class CoveragePackagesTests : FUnitCatalogContext
  {
    [JsonFixture("Fixtures/contract/coverage_packages/valid.json")]
    public void ValidPackages_PassEveryRule() { }

    [JsonFixture("Fixtures/contract/coverage_packages/listed_twice.json")]
    [Fails(label: "assemblies should be listed once per entry")]
    public void PackageListedTwice_Fails() { }

    [JsonFixture("Fixtures/contract/coverage_packages/zero_hit_target.json")]
    [Fails(label: "[collection] no target assembly with code should be zero-hit")]
    public void ZeroHitTarget_Fails() { }
  }

  [FUnitItemTests(nameof(CoverageXmlFiles))]
  public class CoverageXmlFilesTests : FUnitCatalogContext
  {
    private static DirectoryOf<CoberturaReport> Dir(params CoberturaReport[] reports) =>
      new(reports.Select((r, i) => (Key: $"E{i}.xml", r)).ToDictionary(t => t.Key, t => t.r));

    [FUnitItemTest]
    public void RelativeFilenames_PassEveryRule() =>
      Assert.That(
        EvaluateValue(Dir(Fixtures.Report("A.cs", "Sub/B.cs"), Fixtures.Report("A.cs", "Sub/B.cs")))
          .Failures.Count == 0
      );

    [FUnitItemTest]
    public void SourceLinkUrl_Fails() =>
      Assert.That(
        EvaluateValue(
            Dir(Fixtures.Report("https://raw.githubusercontent.com/o/flowthru/abc/src/A.cs"))
          )
          .FailedOnly(label: "[paths] class filenames should not be urls")
      );

    [FUnitItemTest]
    public void AbsoluteFilename_Fails() =>
      Assert.That(
        EvaluateValue(Dir(Fixtures.Report("/home/user/repo/src/A.cs")))
          .FailedOnly(label: "[paths] class filenames should be relative to their report's source")
      );

    [FUnitItemTest]
    public void TwoSources_Fail() =>
      Assert.That(
        EvaluateValue(Dir(Fixtures.Report(["A.cs"], sources: ["/a/", "/b/"])))
          .FailedOnly(label: "[paths] each report should name one source directory")
      );

    /// <summary>A report with nothing in it, not even a source directory.</summary>
    [FUnitItemTest]
    public void EmptyReport_Fails() =>
      Assert.That(
        Fixtures.FailedExactly(
          EvaluateValue(Dir(Fixtures.Report(), new CoberturaReport { Sources = [] })),
          "[paths] each report should name one source directory",
          "[collection] each report should have instrumented lines"
        )
      );

    [FUnitItemTest]
    public void TotalsThatDoubleCountLines_Fail()
    {
      var doubled = Fixtures.Report("A.cs");
      doubled.LinesValid = 4;
      Assert.That(
        EvaluateValue(Dir(doubled))
          .FailedOnly(label: "[xml-reconciles] each report's totals should count its own unique lines")
      );
    }

    /// <summary>What a profiler that never attached leaves: a report that names its source and nothing else.</summary>
    [FUnitItemTest]
    public void ReportWithNoLines_Fails() =>
      Assert.That(
        EvaluateValue(Dir(Fixtures.Report(), new CoberturaReport { Sources = ["/repo/src/"] }))
          .FailedOnly(label: "[collection] each report should have instrumented lines")
      );

    [FUnitItemTest]
    public void AssemblyBuiltTwoWays_Fails()
    {
      var report = EvaluateValue(Dir(Fixtures.Report("A.cs"), Fixtures.Report("A.cs", "B.cs")));
      Assert.That(
        report.FailedOnly(label: "[same-build] each assembly should have the same instrumented lines in every report")
      );
      Assert.That(report.Observed<string>(label: "assemblies measured differently between reports"), Is.EqualTo("Pkg"));
    }
  }

  [FUnitItemTests(nameof(ProjectManifest))]
  public class ProjectManifestTests : FUnitCatalogContext
  {
    [JsonFixture("Fixtures/contract/project_manifest/valid.json")]
    public void MeasuredAndSkippedProjects_PassEveryRule() { }

    [JsonFixture("Fixtures/contract/project_manifest/unmeasured_test_project.json")]
    [Fails(label: "[complete-set] every test project and staged example should be measured or declared skipped")]
    public void UnmeasuredTestProject_Fails(ItemReport<ProjectManifestEntry> report) =>
      Assert.That(report[label: "[complete-set] every test project and staged example should be measured or declared skipped"].Offenders.Select(p => p.AssemblyName), Is.EqualTo(new[] { "Umbrella.Tests" }));

    [JsonFixture("Fixtures/contract/project_manifest/unmeasured_example.json")]
    [Fails(label: "[complete-set] every test project and staged example should be measured or declared skipped")]
    public void UnmeasuredExample_Fails() { }

    [JsonFixture("Fixtures/contract/project_manifest/skip_of_measured_project.json")]
    [Fails(label: "[stale-skip] a declared skip should not name a measured project")]
    public void SkipOfAMeasuredProject_OnlyWarns() { }

    [JsonFixture("Fixtures/contract/project_manifest/duplicate_assembly.json")]
    [Fails(label: "assembly names should be unique")]
    public void DuplicateAssembly_Fails() { }

    [JsonFixture("Fixtures/contract/project_manifest/unknown_type.json")]
    [Fails(label: "every project type should be known")]
    public void UnknownProjectType_Fails() { }
  }

  [FUnitItemTests(nameof(SrcInventory))]
  public class SrcInventoryTests : FUnitCatalogContext
  {
    [JsonFixture("Fixtures/contract/src_inventory/valid.json")]
    public void ReportedFilesThatResolve_PassEveryRule() { }

    [JsonFixture("Fixtures/contract/src_inventory/reported_path_not_in_source.json")]
    [Fails(label: "[paths] every reported file should be a source file at the measured commit")]
    public void ReportedPathNotInSource_Fails() { }

    /// <summary>How staging writes a report that names a URL: a row of its own, in no library, with no lines.</summary>
    [JsonFixture("Fixtures/contract/src_inventory/reported_url_as_staged.json")]
    [Fails(label: "[paths] every reported file should be a source file at the measured commit")]
    [Fails(label: "[paths] every reported file should be owned by a library")]
    [Fails(label: "[paths] no reported line should be past the end of its file")]
    public void ReportedUrl_AsStaged_FailsEveryPathRule() { }

    [JsonFixture("Fixtures/contract/src_inventory/owned_by_no_library.json")]
    [Fails(label: "[paths] every reported file should be owned by a library")]
    public void ReportedFileOwnedByNoLibrary_Fails() { }

    [JsonFixture("Fixtures/contract/src_inventory/line_past_end.json")]
    [Fails(label: "[paths] no reported line should be past the end of its file")]
    public void ReportedLinePastTheEnd_Fails() { }

    [JsonFixture("Fixtures/contract/src_inventory/duplicate_path.json")]
    [Fails(label: "repo paths should be unique")]
    public void DuplicatePath_Fails() { }
  }
#endif
}
