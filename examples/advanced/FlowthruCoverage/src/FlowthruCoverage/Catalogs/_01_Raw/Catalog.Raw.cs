using System.Collections.Generic;
using System.Text.RegularExpressions;
using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;
using Flowthru.Data.Storage;
using FlowthruCoverage.Catalogs._01_Raw.Schemas;
using FlowthruCoverage.Flows.Reporting.Steps;
#if FUNIT_ENABLED
using Flowthru.Step.Testing;
#endif

namespace FlowthruCoverage.Catalogs;

/// <summary>
/// Raw layer: the staged coverage data (the overlay of every run, or one run),
/// exactly as <c>scripts/stage-coverage.mjs</c> copied and derived it from the
/// runs' manifests and the working tree, plus the report template.
/// </summary>
/// <remarks>
/// <para>
/// These items carry the whole coverage input contract. No flow writes them,
/// so their checks run at pre-flight and again before a step reads them
/// (<c>BeforeRead</c>): a full run that failed, didn't finish, was filtered or
/// is incomplete, a single staged run that is not full, a counted fact that
/// measured other source than the staged file, a counted entry of another
/// build, a profiler that never attached, URL
/// or unresolvable source paths, and reports with nothing instrumented all
/// stop the flow before any step runs. None of them depends on where the flow
/// runs: CI is strict because it stages one full run.
/// </para>
/// <para>
/// Every check judges one item. Where a rule relates two inputs, staging
/// writes the facts it needs into the item the rule is about: each entry row
/// carries its run's tree, how many of its files changed since and its build
/// id beside the staged ones, each run its scope, each solution project
/// whether it was measured, declared skipped or (in the overlay) has no data,
/// and each source file the highest line any staged report instruments in it.
/// The labels open with the contract point they enforce, in brackets.
/// </para>
/// </remarks>
public partial class Catalog
{
  /// <summary>
  /// When a contract rule runs: at pre-flight, on a sample of the rows (the
  /// whole value for a single-value item, every row at <c>--validation-depth
  /// deep</c>), and on every row again before the first step reads the item.
  /// </summary>
  private const CheckAt Contract =
    CheckAt.PreFlightSample | CheckAt.PreFlightFull | CheckAt.BeforeRead;

  /// <summary>The contract's timings for a dataset check, which a sample can only fail, never pass.</summary>
  private const CheckAt ContractFull = CheckAt.PreFlightFull | CheckAt.BeforeRead;

  private static readonly Regex Sha1 = new("^[0-9a-f]{40}$", RegexOptions.Compiled);
  private static readonly Regex Sha256 = new("^[0-9a-f]{64}$", RegexOptions.Compiled);
  private static readonly Regex TemplateToken = new("{{(.*?)}}", RegexOptions.Compiled);

  /// <summary>
  /// The staged record: overlay or single run, the staged tree, the reference
  /// run whose build and settings every counted entry shares.
  /// </summary>
  public IItem<CoverageRunRecord> CoverageRun =>
    Declare(
      Item.Of<CoverageRunRecord>("CoverageRun")
        .ReadOnly()
        .CheckConformsToSchema()
        .Check(
          condition: r => r.Schema == "flowthru.coverage-staged/v3",
          label: "staged data should use a known schema"
        )
        .Check(
          condition: r => r.Mode is "overlay" or "single-run",
          label: "staged data should be an overlay or a single run"
        )
        // How CI stays strict: a single staged run must be a full one, and the
        // CoverageRuns checks hold it to passed (a run staged alone), and to
        // finished, unfiltered and complete (any full run). In the overlay the rule holds trivially; there, what
        // is missing is recorded per project instead (ProjectManifest).
        .Check(
          condition: r => r.Mode != "single-run" || r.SingleRunScope == "full",
          label: "[complete-set] a single staged run should be a full run",
          at: Contract
        )
        .Check(
          condition: r => Sha1.IsMatch(r.StagedTree) && Sha1.IsMatch(r.CommitSha),
          label: "[single-sha] the staged tree and commit should be named",
          at: Contract
        )
        .Check(
          condition: r => r.BuildId.Length > 0 && r.BuildId == r.ReferenceRun.BuildId,
          label: "[same-build] the staged build should be the reference run's",
          at: Contract
        )
        .Check(
          condition: r =>
            Sha256.IsMatch(r.RunSettings.Sha256)
            && r.RunSettings.Sha256 == r.ReferenceRun.RunSettingsSha256
            && r.RunSettings.ModuleInclude.Count > 0
            && r.ReferenceRun.CoverageTool.Length > 0
            && r.ReferenceRun.CoverageToolVersion.Length > 0,
          label: "[exclusions] coverage tool and settings should be disclosed",
          at: Contract
        )
        // Static instrumentation rewrites the assemblies under test on disk; a
        // run that used it may have measured a half-restored build.
        .Check(
          condition: r =>
            r.RunSettings.DynamicManagedInstrumentation
            && !r.RunSettings.StaticManagedInstrumentation
            && r.ReferenceRun.Instrumentation == "dynamic",
          label: "[exclusions] instrumentation should be dynamic only",
          at: Contract
        )
        // An uncommitted tree is measured honestly (the staged tree says exactly
        // what), but the numbers describe code no commit holds.
        .Check(
          condition: r => !r.Dirty,
          label: "staged tree should be clean",
          severity: CheckSeverity.Warn
        )
        .Check(
          condition: r => r.UnknownDeclaredSkips.Count == 0,
          label: "[stale-skip] declared skips should name projects of the solution",
          at: Contract,
          severity: CheckSeverity.Warn
        )
        .Observe(metric: r => r.StagedId, label: "staged")
        .Observe(metric: r => r.ReferenceRun.RunId, label: "reference run")
        .Observe(
          metric: r =>
            $"{r.ReferenceRun.CoverageTool} {r.ReferenceRun.CoverageToolVersion} ({r.ReferenceRun.Instrumentation})",
          label: "coverage tool"
        )
        .Observe(
          metric: r => string.Join(", ", r.EmptyReportsAccepted.DefaultIfEmpty("none")),
          label: "empty reports accepted (target has no code)"
        )
        .Observe(
          metric: r =>
            string.Join(
              ", ",
              r.ReferenceRun.GatedTiers.Where(t => !t.Active)
                .Select(t => t.Name)
                .DefaultIfEmpty("none")
            ),
          label: "gated tiers that did not run"
        )
        .Observe(
          metric: r => string.Join(", ", r.IgnoredRuns.Select(i => i.RunId).DefaultIfEmpty("none")),
          label: "ignored runs"
        )
        .Bind(b => b.Json().OnLocal(Roots.Staged).At("staged.json"))
    );

  /// <summary>
  /// Every run that supplies a staged entry. A run the runner calls full must
  /// have finished, unfiltered and complete, whichever mode staged it; a run
  /// staged alone must also have passed. In the overlay, a failed run still
  /// supplies the entries that passed in it.
  /// </summary>
  public IItem<IEnumerable<CoverageRunInfo>> CoverageRuns =>
    Declare(
      Item.Of<IEnumerable<CoverageRunInfo>>("CoverageRuns")
        .ReadOnly()
        .CheckConformsToSchema()
        .CheckEach(
          condition: r => r.ScopeKind is "full" or "partial",
          label: "every run should be full or partial"
        )
        .CheckEach(
          condition: r => r.ScopeKind != "full" || r.FinishedAt.Length > 0,
          label: "[run-status] a full run should have finished",
          at: Contract
        )
        .CheckEach(
          condition: r => !r.StagedAlone || r.Status == "passed",
          label: "[run-status] a run staged alone should have passed",
          at: Contract
        )
        .CheckEach(
          condition: r => r.ScopeKind != "full" || !r.Filtered,
          label: "[run-status] a full run should not be filtered",
          at: Contract
        )
        .CheckEach(
          condition: r => r.ScopeKind != "full" || r.CompleteLibrarySet,
          label: "[complete-set] a full run should measure every library test project",
          at: Contract
        )
        .CheckEach(
          condition: r => r.ScopeKind != "full" || r.CompleteExampleSet,
          label: "[complete-set] a full run should measure every example",
          at: Contract
        )
        .CheckEach(
          condition: r => Sha1.IsMatch(r.Tree),
          label: "[single-sha] every run should name the tree it measured",
          at: Contract
        )
        .CheckEach(
          condition: r => r.Instrumentation == "dynamic",
          label: "[exclusions] every run should instrument dynamically",
          at: Contract
        )
        .Check(
          condition: r => r.DuplicateValues(x => x.RunId).MustBe(0),
          label: "run ids should be unique"
        )
        .Check(condition: r => r.RowCount().MustBeGreaterThan(0), label: "should not be empty")
        .Observe(
          metric: rows =>
            string.Join(", ", rows.Select(r => $"{r.RunId} ({r.ScopeKind}, {r.Supplies})")),
          label: "runs"
        )
        .Bind(b => b.Json().OnLocal(Roots.Staged).At("runs.json"))
    );

  /// <summary>One row per measured test project or example, fresh or stale.</summary>
  public IItem<IEnumerable<CoverageEntryRow>> CoverageEntries =>
    Declare(
      Item.Of<IEnumerable<CoverageEntryRow>>("CoverageEntries")
        .ReadOnly()
        .CheckConformsToSchema()
        .CheckEach(
          condition: e => e.Status == "ok",
          label: "[run-status] every entry should have passed",
          at: Contract
        )
        .CheckEach(
          condition: e => e.RunScope != "full" || !e.Filtered,
          label: "[run-status] no entry of a full run should be filtered",
          at: Contract
        )
        // Which of its files still describe the staged content is judged per
        // file, on CoverageEntryFiles; here, that there is a tree to judge by.
        .CheckEach(
          condition: e => e.Stale || (Sha1.IsMatch(e.Tree) && Sha1.IsMatch(e.StagedTree)),
          label: "[single-sha] every counted entry should name the tree it measured and the staged tree",
          at: Contract
        )
        .CheckEach(
          condition: e =>
            e.Stale == (e.StaleReason.Length > 0)
            && (!e.Stale || (e.XmlFile.Length == 0 && e.DroppedFiles == 0)),
          label: "[single-sha] a stale entry should say why and have no staged report",
          at: Contract
        )
        .CheckEach(
          condition: e => e.Stale || (e.BuildId.Length > 0 && e.BuildId == e.StagedBuildId),
          label: "[same-build] every counted entry should measure the staged build",
          at: Contract
        )
        .CheckEach(
          condition: e => e.Kind is "project" or "example",
          label: "every entry should be a project or an example"
        )
        .CheckEach(
          condition: e =>
            e.Kind == "example"
              ? e.ProjectType == "Example"
              : e.ProjectType is "LibraryTest" or "IntegrationTest",
          label: "[complete-set] every entry should be a test project or example of the solution",
          at: Contract
        )
        .CheckEach(
          condition: e => e.ProfilerInitialized,
          label: "[collection] the coverage profiler should have attached",
          at: Contract
        )
        .CheckEach(
          condition: e => e.LinesValid > 0 || e.EmptyReportAccepted,
          label: "[collection] every report should have instrumented lines",
          at: Contract
        )
        // The profiler reports only the assemblies a test loads, so the tests
        // of a target with no code (the umbrella package) may load none. That
        // is the one empty report the runner accepts; it is never staged.
        .CheckEach(
          condition: e =>
            !e.EmptyReportAccepted
            || (
              e.TargetState == "target-has-no-code" && e.LinesValid == 0 && e.XmlFile.Length == 0
            ),
          label: "[collection] only a test project whose target has no code may have an empty report",
          at: Contract
        )
        .CheckEach(
          condition: e => e.TargetState != "measured" || e.TargetLinesCovered > 0,
          label: "[collection] every target with code should be hit",
          at: Contract
        )
        .CheckEach(
          condition: e => e.Kind != "example" || e.LinesCovered > 0,
          label: "[collection] every example should hit library code",
          at: Contract
        )
        .Check(
          condition: r => r.DuplicateValues(e => e.Name).MustBe(0),
          label: "entry names should be unique"
        )
        // A library's unit coverage is what its own test project measured; two
        // counted test projects declaring one target would make that ambiguous.
        .Check(
          condition: r => r.DuplicateValues(e => UnitTarget(e)).MustBe(0),
          label: "[complete-set] no two counted test projects should target the same assembly",
          at: ContractFull
        )
        .Check(condition: r => r.RowCount().MustBeGreaterThan(0), label: "should not be empty")
        .Observe(
          metric: rows => rows.Count(e => e.TestsNotRun > 0),
          label: "entries with tests that did not run"
        )
        .Observe(metric: rows => Names(rows.Where(e => e.Stale)), label: "stale entries")
        .Observe(
          metric: rows => Names(rows.Where(e => e.DroppedFiles > 0)),
          label: "partly stale entries"
        )
        .Observe(metric: rows => Names(rows.Where(e => e.Filtered)), label: "filtered entries")
        .Observe(
          metric: rows => Names(rows.Where(e => e.NewerFailureRunId.Length > 0)),
          label: "entries whose latest attempt failed"
        )
        .Bind(b => b.Csv().OnLocal(Roots.Staged).At("entries.csv"))
    );

  /// <summary>
  /// One row per (staged report, file it covers): the file's blob in the tree
  /// the entry's run measured and in the staged tree. A file that changed since
  /// is dropped from that entry's facts, so every counted fact measured the
  /// staged content of its file, and facts from different runs agree line for line.
  /// </summary>
  public IItem<IEnumerable<EntryFileRow>> CoverageEntryFiles =>
    Declare(
      Item.Of<IEnumerable<EntryFileRow>>("CoverageEntryFiles")
        .ReadOnly()
        .CheckConformsToSchema()
        .CheckEach(
          condition: f => f.Dropped || f.EntryBlob == f.StagedBlob,
          label: "[single-sha] every counted (entry, file) fact should have measured the staged tree's content of that file",
          at: Contract
        )
        .CheckEach(
          condition: f => !f.Dropped || f.EntryBlob != f.StagedBlob,
          label: "[single-sha] only a file that changed since its entry's run should be dropped",
          at: Contract
        )
        // One build instruments a file the same way in every test process that
        // loads it; a counted file whose lines differ between entries would
        // give the same line two meanings. Staging writes onto each row the
        // file's lines in the newest entry that counts it.
        .CheckEach(
          condition: f => f.Dropped || f.LinesDigest == f.ReferenceLinesDigest,
          label: "[same-build] each file should have the same instrumented lines in every entry that counts it",
          at: Contract
        )
        .Check(
          condition: r => r.DuplicateValues(f => (f.Entry, f.RepoPath)).MustBe(0),
          label: "each entry should list a file once"
        )
        .Observe(metric: rows => rows.Count(f => f.Dropped), label: "dropped (entry, file) facts")
        .Observe(
          metric: rows =>
            string.Join(
              ", ",
              rows.Where(f => f.Dropped)
                .Select(f => f.RepoPath)
                .Distinct()
                .Order(StringComparer.Ordinal)
                .DefaultIfEmpty("none")
            ),
          label: "files counted from fewer entries than measured them"
        )
        .Observe(
          metric: rows => string.Join(", ", FilesMeasuredDifferently(rows).DefaultIfEmpty("none")),
          label: "files measured differently between entries"
        )
        .Bind(b => b.Csv().OnLocal(Roots.Staged).At("entry_files.csv"))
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
          label: "[collection] no target assembly with code should be zero-hit",
          at: Contract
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
          label: "[paths] each report should name one source directory",
          at: Contract
        )
        .Check(
          condition: d => d.Values.All(r => r.LinesValid > 0),
          label: "[collection] each report should have instrumented lines",
          at: Contract
        )
        .Check(
          condition: d => !Filenames(d).Any(IsUrl),
          label: "[paths] class filenames should not be urls",
          at: Contract
        )
        .Check(
          condition: d => Filenames(d).All(f => IsUrl(f) || IsRelative(f)),
          label: "[paths] class filenames should be relative to their report's source",
          at: Contract
        )
        .Check(
          condition: d => d.Values.All(TotalsCountUniqueLines),
          label: "[xml-reconciles] each report's totals should count its own unique lines",
          at: Contract
        )
        .Observe(metric: d => d.Count, label: "reports")
        .Bind(b =>
          b.Directory(file => file.Xml())
            .OnLocal(Roots.Staged)
            .At("coverage")
            .WithFilePattern("*.xml")
        )
    );
  #endregion

  /// <summary>
  /// The solution's projects, from <c>Flowthru.slnx</c> and the csproj files of
  /// the staged tree, with whether each had to be measured, whether it was, and
  /// (in the overlay) why it has no data.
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
          condition: p =>
            !p.CoverageExpected
            || p.Measured
            || p.DeclaredSkip.Length > 0
            || (p.StagedMode == "overlay" && p.NoDataReason.Length > 0),
          label: "[complete-set] every test project and example should be measured, declared skipped, or recorded as no data by the overlay",
          at: Contract
        )
        .CheckEach(
          condition: p => p.DeclaredSkip.Length == 0 || !p.Measured,
          label: "[stale-skip] a declared skip should not name a measured project",
          at: Contract,
          severity: CheckSeverity.Warn
        )
        .Observe(
          metric: rows =>
            string.Join(
              ", ",
              rows.Where(p => p.NoDataReason.Length > 0)
                .Select(p => p.AssemblyName)
                .DefaultIfEmpty("none")
            ),
          label: "no data"
        )
        .Bind(b => b.Csv().OnLocal(Roots.Staged).At("projects.csv"))
    );

  /// <summary>
  /// Every <c>.cs</c> file under <c>src/</c> in the staged tree, with its
  /// owning Library project, exact line count and the highest line any staged
  /// report instruments in it.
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
          label: "[paths] every reported file should be a source file of the staged tree",
          at: Contract
        )
        .CheckEach(
          condition: e => e.ReportedMaxLine == 0 || e.AssemblyName.Length > 0,
          label: "[paths] every reported file should be owned by a library",
          at: Contract
        )
        .CheckEach(
          condition: e => e.ReportedMaxLine <= e.TotalLines,
          label: "[paths] no reported line should be past the end of its file",
          at: Contract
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
        // The step leaves a token it doesn't know as it is, so a misspelt one
        // would be published in the report.
        .Check(
          condition: t =>
            TemplateToken
              .Matches(t)
              .All(m => BuildUnitCoverageReportStep.SupportedTokens.Contains(m.Groups[1].Value)),
          label: "every token should be one the report step fills"
        )
        .Bind(b => b.Text().OnLocal(Roots.Templates).At("unit_coverage_report.md"))
    );

  /// <summary>The assembly an entry is the unit entry of, or null when it is none (not compared).</summary>
  private static string? UnitTarget(CoverageEntryRow e) =>
    e.Kind == "project" && e.TargetState == "measured" && !e.Stale && e.Status == "ok"
      ? e.TargetAssembly
      : null;

  private static string Names(IEnumerable<CoverageEntryRow> entries) =>
    string.Join(", ", entries.Select(e => e.Name).DefaultIfEmpty("none"));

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
        lines[(cls.Filename, line.Number)] =
          lines.GetValueOrDefault((cls.Filename, line.Number)) || line.Hits > 0;
      valid += lines.Count;
      covered += lines.Values.Count(ran => ran);
    }
    return valid == report.LinesValid && covered == report.LinesCovered;
  }

  /// <summary>Counted files whose instrumented lines differ between two entries that count them.</summary>
  private static List<string> FilesMeasuredDifferently(IEnumerable<EntryFileRow> rows) =>
    rows.Where(f => !f.Dropped && f.LinesDigest != f.ReferenceLinesDigest)
      .Select(f => f.RepoPath)
      .Distinct(StringComparer.Ordinal)
      .Order(StringComparer.Ordinal)
      .ToList();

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
    public const string Tree = "4b825dc642cb6eb9a060e54bf8d69288fbee4904";
    public const string RunSettingsSha =
      "62a9eca9754687a9c1e3f082f306ef2246b18849df1ba8da45de32df111378cd";
    public const string Build = "Debug/Microsoft Code Coverage 18.13.0/dynamic/62a9eca9";

    public static CoverageRunInfo Run(string runId = "lib", string scope = "full") =>
      new()
      {
        RunId = runId,
        Status = "passed",
        StartedAt = "2026-12-13T01:39:23Z",
        FinishedAt = "2026-12-13T01:51:01Z",
        ScopeKind = scope,
        Tree = Tree,
        CommitSha = Commit,
        Branch = "main",
        Dirty = false,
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
        CompleteExampleSet = true,
        ExpectedLibraryProjects = ["Pkg.Tests"],
        UnselectedLibraryProjects = [],
        SelectedExamples = ["Ex"],
        EmptyReportsAccepted = [],
        RunSettingsSha256 = RunSettingsSha,
        GatedTiers = [new GatedTierState { Name = "postgres", Active = false }],
        Supplies = 1,
        StagedAlone = false,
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

    /// <summary>
    /// A staged record. Single-run by default (its id is the run's); pass
    /// <c>mode: "overlay"</c> for an overlay. <paramref name="examples"/> says
    /// whether a counted example entry was staged.
    /// </summary>
    public static CoverageRunRecord Record(
      bool examples = false,
      CoverageRunInfo? reference = null,
      string mode = "single-run"
    )
    {
      var run = reference ?? Run();
      return new()
      {
        Schema = "flowthru.coverage-staged/v3",
        StagedAt = "2026-12-13T02:00:00Z",
        StagedId = mode == "overlay" ? "overlay-20261213T020000Z-4b825dc6" : run.RunId,
        Mode = mode,
        SingleRunScope = mode == "overlay" ? "" : run.ScopeKind,
        StagedTree = Tree,
        CommitSha = Commit,
        Branch = "main",
        Dirty = false,
        BuildId = run.BuildId,
        ReferenceRun = run with { StagedAlone = mode != "overlay" },
        ExamplesMeasured = examples,
        EmptyReportsAccepted = [],
        RunSettings = Settings(),
        IgnoredRuns = [],
        UnknownDeclaredSkips = [],
      };
    }

    public static CoverageEntryRow Entry(string name = "Pkg.Tests", string kind = "project") =>
      new()
      {
        RunId = "lib",
        RunStartedAt = "2026-12-13T01:39:23Z",
        RunScope = "full",
        CommitSha = Commit,
        Tree = Tree,
        StagedTree = Tree,
        DroppedFiles = 0,
        DroppedPaths = "",
        Stale = false,
        StaleReason = "",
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
        Filter = "",
        NewerFailureRunId = "",
        NewerFailure = "",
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
        StagedMode = "single-run",
        LibraryDependents = 0,
        NoDataReason = "",
      };

    public static SrcInventoryEntry File(
      string repoPath = "src/core/Pkg/A.cs",
      int reportedMaxLine = 12
    ) =>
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

    public static CoberturaReport Report(
      string[] filenames,
      List<string> sources,
      string package = "Pkg"
    ) =>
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
                Lines =
                [
                  new CoberturaLine { Number = 1, Hits = 1 },
                  new CoberturaLine { Number = 2, Hits = 0 },
                ],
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
    public void Overlay_PassesEveryRule(ItemReport<CoverageRunRecord> report) =>
      Assert.That(
        report.Observed<string>(label: "coverage tool"),
        Is.EqualTo("Microsoft Code Coverage 18.13.0 (dynamic)")
      );

    [JsonFixture("Fixtures/contract/coverage_run/single_full_run.json")]
    public void SingleFullRun_PassesEveryRule(ItemReport<CoverageRunRecord> report) =>
      Assert.That(report.Observed<string>(label: "staged"), Is.EqualTo("full"));

    [JsonFixture("Fixtures/contract/coverage_run/unknown_schema.json")]
    [Fails(label: "staged data should use a known schema")]
    public void UnknownSchema_Fails() { }

    [JsonFixture("Fixtures/contract/coverage_run/unknown_mode.json")]
    [Fails(label: "staged data should be an overlay or a single run")]
    public void UnknownMode_Fails() { }

    /// <summary>What CI stages is one run, so it must be a full one.</summary>
    [JsonFixture("Fixtures/contract/coverage_run/single_partial_run.json")]
    [Fails(label: "[complete-set] a single staged run should be a full run")]
    public void SinglePartialRun_Fails() { }

    [JsonFixture("Fixtures/contract/coverage_run/unnamed_tree.json")]
    [Fails(label: "[single-sha] the staged tree and commit should be named")]
    public void UnnamedStagedTree_Fails() { }

    [JsonFixture("Fixtures/contract/coverage_run/other_build.json")]
    [Fails(label: "[same-build] the staged build should be the reference run's")]
    public void BuildOtherThanTheReferenceRuns_Fails() { }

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
    [Fails(label: "staged tree should be clean")]
    public void DirtyTree_OnlyWarns(ItemReport<CoverageRunRecord> report) =>
      Assert.That(report.Errors, Is.Empty);

    [JsonFixture("Fixtures/contract/coverage_run/unknown_declared_skip.json")]
    [Fails(label: "[stale-skip] declared skips should name projects of the solution")]
    public void UnknownDeclaredSkip_OnlyWarns(ItemReport<CoverageRunRecord> report) =>
      Assert.That(report.Errors, Is.Empty);

    /// <summary>An older run under the run root is left out of the overlay and named, not refused.</summary>
    [JsonFixture("Fixtures/contract/coverage_run/ignored_v2_run.json")]
    public void IgnoredOldRun_IsNamed(ItemReport<CoverageRunRecord> report) =>
      Assert.That(
        report.Observed<string>(label: "ignored runs"),
        Is.EqualTo("20261210T120000Z-785054b6-4242")
      );

    [JsonFixture("Fixtures/contract/coverage_run/valid.json")]
    public void ObservesTheAcceptedEmptyReportsAndTiersThatDidNotRun(
      ItemReport<CoverageRunRecord> report
    )
    {
      Assert.That(
        report.Observed<string>(label: "empty reports accepted (target has no code)"),
        Is.EqualTo("Umbrella.Tests")
      );
      Assert.That(
        report.Observed<string>(label: "gated tiers that did not run"),
        Is.EqualTo("postgres")
      );
    }
  }

  [FUnitItemTests(nameof(CoverageRuns))]
  public class CoverageRunsTests : FUnitCatalogContext
  {
    /// <summary>A full run and a later partial one (the on-stop hook's, filtered) stack.</summary>
    [JsonFixture("Fixtures/contract/coverage_runs/valid.json")]
    public void FullAndPartialRuns_PassEveryRule(ItemReport<CoverageRunInfo> report) =>
      Assert.That(
        report.Observed<string>(label: "runs"),
        Is.EqualTo("hook (partial, 1), full (full, 3)")
      );

    /// <summary>A partial run that failed still supplies the entries that passed in it.</summary>
    [JsonFixture("Fixtures/contract/coverage_runs/failed_partial_run.json")]
    public void FailedPartialRun_PassesEveryRule() { }

    /// <summary>In the overlay, a full run that failed still supplies the entries that passed in it.</summary>
    [JsonFixture("Fixtures/contract/coverage_runs/failed_full_run_in_overlay.json")]
    public void FailedFullRunInTheOverlay_PassesEveryRule() { }

    /// <summary>A run staged alone is the whole report, so it must have passed.</summary>
    [JsonFixture("Fixtures/contract/coverage_runs/failed_run_staged_alone.json")]
    [Fails(label: "[run-status] a run staged alone should have passed")]
    public void FailedRunStagedAlone_Fails(ItemReport<CoverageRunInfo> report) =>
      Assert.That(
        report[label: "[run-status] a run staged alone should have passed"]
          .Offenders.Select(r => r.RunId),
        Is.EqualTo(new[] { "full" })
      );

    [JsonFixture("Fixtures/contract/coverage_runs/full_run_unfinished.json")]
    [Fails(label: "[run-status] a full run should have finished")]
    public void UnfinishedFullRun_Fails() { }

    [JsonFixture("Fixtures/contract/coverage_runs/full_run_filtered.json")]
    [Fails(label: "[run-status] a full run should not be filtered")]
    public void FilteredFullRun_Fails() { }

    [JsonFixture("Fixtures/contract/coverage_runs/full_run_incomplete.json")]
    [Fails(label: "[complete-set] a full run should measure every library test project")]
    public void IncompleteFullRun_Fails() { }

    [JsonFixture("Fixtures/contract/coverage_runs/full_run_without_examples.json")]
    [Fails(label: "[complete-set] a full run should measure every example")]
    public void FullRunWithoutExamples_Fails() { }

    [JsonFixture("Fixtures/contract/coverage_runs/unknown_scope.json")]
    [Fails(label: "every run should be full or partial")]
    public void UnknownScope_Fails() { }

    [JsonFixture("Fixtures/contract/coverage_runs/no_tree.json")]
    [Fails(label: "[single-sha] every run should name the tree it measured")]
    public void RunWithoutATree_Fails() { }

    [JsonFixture("Fixtures/contract/coverage_runs/static_instrumentation.json")]
    [Fails(label: "[exclusions] every run should instrument dynamically")]
    public void StaticallyInstrumentedRun_Fails() { }

    [JsonFixture("Fixtures/contract/coverage_runs/duplicate_run.json")]
    [Fails(label: "run ids should be unique")]
    public void DuplicateRun_Fails() { }

    [JsonFixture("Fixtures/contract/coverage_runs/none.json")]
    [Fails(label: "should not be empty")]
    public void NoRuns_Fail() { }
  }

  [FUnitItemTests(nameof(CoverageEntries))]
  public class CoverageEntriesTests : FUnitCatalogContext
  {
    [JsonFixture("Fixtures/contract/coverage_entries/valid.json")]
    public void ValidEntries_PassEveryRule(ItemReport<CoverageEntryRow> report) =>
      Assert.That(report.Observed<string>(label: "stale entries"), Is.EqualTo("none"));

    /// <summary>Entries from two runs of different trees count together when their own files did not change.</summary>
    [JsonFixture("Fixtures/contract/coverage_entries/stacked_runs.json")]
    public void EntriesOfTwoRuns_PassEveryRule() { }

    /// <summary>A stale entry stays a row (with its reason, without a report) and breaks no rule.</summary>
    [JsonFixture("Fixtures/contract/coverage_entries/stale_entry.json")]
    public void StaleEntry_IsKept_AndObserved(ItemReport<CoverageEntryRow> report) =>
      Assert.That(report.Observed<string>(label: "stale entries"), Is.EqualTo("Pkg.Tests"));

    [JsonFixture("Fixtures/contract/coverage_entries/newer_failure.json")]
    public void NewerFailure_IsObserved(ItemReport<CoverageEntryRow> report) =>
      Assert.That(
        report.Observed<string>(label: "entries whose latest attempt failed"),
        Is.EqualTo("Pkg.Tests")
      );

    /// <summary>The on-stop hook's runs exclude RequiresDocker tests: allowed in a partial run, and said.</summary>
    [JsonFixture("Fixtures/contract/coverage_entries/filtered_partial_entry.json")]
    public void FilteredEntryOfAPartialRun_IsObserved(ItemReport<CoverageEntryRow> report) =>
      Assert.That(report.Observed<string>(label: "filtered entries"), Is.EqualTo("Pkg.Tests"));

    [JsonFixture("Fixtures/contract/coverage_entries/errored_entry.json")]
    [Fails(label: "[run-status] every entry should have passed")]
    public void ErroredEntry_Fails(ItemReport<CoverageEntryRow> report) =>
      Assert.That(
        report[label: "[run-status] every entry should have passed"].Offenders.Select(e => e.Name),
        Is.EqualTo(new[] { "Pkg.Tests" })
      );

    [JsonFixture("Fixtures/contract/coverage_entries/filtered_entry.json")]
    [Fails(label: "[run-status] no entry of a full run should be filtered")]
    public void FilteredEntryOfAFullRun_Fails() { }

    /// <summary>An entry whose covered files changed since its run still counts, less those files.</summary>
    [JsonFixture("Fixtures/contract/coverage_entries/partly_stale_entry.json")]
    public void PartlyStaleEntry_Counts_AndIsObserved(ItemReport<CoverageEntryRow> report) =>
      Assert.That(report.Observed<string>(label: "partly stale entries"), Is.EqualTo("Ex"));

    [JsonFixture("Fixtures/contract/coverage_entries/stale_entry_with_drops.json")]
    [Fails(label: "[single-sha] a stale entry should say why and have no staged report")]
    public void StaleEntryWithDroppedFiles_Fails() { }

    [JsonFixture("Fixtures/contract/coverage_entries/no_tree.json")]
    [Fails(
      label: "[single-sha] every counted entry should name the tree it measured and the staged tree"
    )]
    public void EntryWithoutATree_Fails() { }

    [JsonFixture("Fixtures/contract/coverage_entries/stale_entry_with_report.json")]
    [Fails(label: "[single-sha] a stale entry should say why and have no staged report")]
    public void StaleEntryWithAReport_Fails() { }

    /// <summary>
    /// An entry measured with other coverage settings than the staged build is
    /// stale, like one whose source changed: greyed, in no total, not an error.
    /// </summary>
    [JsonFixture("Fixtures/contract/coverage_entries/settings_mismatch_entry.json")]
    public void EntryFromAnotherBuild_IsStale(ItemReport<CoverageEntryRow> report) =>
      Assert.That(report.Observed<string>(label: "stale entries"), Is.EqualTo("Ex"));

    /// <summary>Staging marks such an entry stale; a counted one would mix builds.</summary>
    [JsonFixture("Fixtures/contract/coverage_entries/other_build.json")]
    [Fails(label: "[same-build] every counted entry should measure the staged build")]
    public void CountedEntryFromAnotherBuild_Fails() { }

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
    [Fails(
      label: "[collection] only a test project whose target has no code may have an empty report"
    )]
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

    [JsonFixture("Fixtures/contract/coverage_entries/two_tests_one_target.json")]
    [Fails(label: "[complete-set] no two counted test projects should target the same assembly")]
    public void TwoTestProjectsOfOneTarget_Fail(ItemReport<CoverageEntryRow> report) =>
      Assert.That(
        report[label: "[complete-set] no two counted test projects should target the same assembly"]
          .Offenders.Select(e => e.Name),
        Is.EquivalentTo(new[] { "Pkg.Tests", "Pkg.MoreTests" })
      );

    /// <summary>A stale twin counts toward nothing, so it leaves the unit entry unambiguous.</summary>
    [JsonFixture("Fixtures/contract/coverage_entries/stale_twin_of_a_unit_entry.json")]
    public void StaleTwinOfAUnitEntry_PassesEveryRule() { }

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
        EvaluateValue(
          Dir(Fixtures.Report("A.cs", "Sub/B.cs"), Fixtures.Report("A.cs", "Sub/B.cs"))
        ).Failures.Count == 0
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
          .FailedOnly(
            label: "[xml-reconciles] each report's totals should count its own unique lines"
          )
      );
    }

    /// <summary>What a profiler that never attached leaves: a report that names its source and nothing else.</summary>
    [FUnitItemTest]
    public void ReportWithNoLines_Fails() =>
      Assert.That(
        EvaluateValue(Dir(Fixtures.Report(), new CoberturaReport { Sources = ["/repo/src/"] }))
          .FailedOnly(label: "[collection] each report should have instrumented lines")
      );
  }

  [FUnitItemTests(nameof(CoverageEntryFiles))]
  public class CoverageEntryFilesTests : FUnitCatalogContext
  {
    /// <summary>Two entries of runs on different trees agree on every file neither changed.</summary>
    [JsonFixture("Fixtures/contract/coverage_entry_files/valid.json")]
    public void UnchangedFiles_PassEveryRule(ItemReport<EntryFileRow> report) =>
      Assert.That(
        report.Observed<string>(label: "files counted from fewer entries than measured them"),
        Is.EqualTo("none")
      );

    /// <summary>A file changed since one entry's run is dropped from that entry only, and said.</summary>
    [JsonFixture("Fixtures/contract/coverage_entry_files/changed_file_dropped.json")]
    public void ChangedFile_IsDroppedFromThatEntry(ItemReport<EntryFileRow> report)
    {
      Assert.That(
        report.Observed<string>(label: "files counted from fewer entries than measured them"),
        Is.EqualTo("src/core/Pkg/A.cs")
      );
      Assert.That(report.Observed<int>(label: "dropped (entry, file) facts"), Is.EqualTo(1));
    }

    [JsonFixture("Fixtures/contract/coverage_entry_files/changed_file_counted.json")]
    [Fails(
      label: "[single-sha] every counted (entry, file) fact should have measured the staged tree's content of that file"
    )]
    public void ChangedFileCounted_Fails(ItemReport<EntryFileRow> report) =>
      Assert.That(
        report[
          label: "[single-sha] every counted (entry, file) fact should have measured the staged tree's content of that file"
        ]
          .Offenders.Select(f => f.Entry),
        Is.EqualTo(new[] { "Ex" })
      );

    [JsonFixture("Fixtures/contract/coverage_entry_files/unchanged_file_dropped.json")]
    [Fails(label: "[single-sha] only a file that changed since its entry's run should be dropped")]
    public void UnchangedFileDropped_Fails() { }

    /// <summary>One file instrumented two ways by entries that both count it: not one build.</summary>
    [JsonFixture("Fixtures/contract/coverage_entry_files/file_built_two_ways.json")]
    [Fails(
      label: "[same-build] each file should have the same instrumented lines in every entry that counts it"
    )]
    public void FileBuiltTwoWays_Fails(ItemReport<EntryFileRow> report) =>
      Assert.That(
        report.Observed<string>(label: "files measured differently between entries"),
        Is.EqualTo("src/core/Pkg/B.cs")
      );

    [JsonFixture("Fixtures/contract/coverage_entry_files/listed_twice.json")]
    [Fails(label: "each entry should list a file once")]
    public void FileListedTwice_Fails() { }
  }

  [FUnitItemTests(nameof(ProjectManifest))]
  public class ProjectManifestTests : FUnitCatalogContext
  {
    [JsonFixture("Fixtures/contract/project_manifest/valid.json")]
    public void MeasuredAndSkippedProjects_PassEveryRule() { }

    /// <summary>In the overlay, a project no run measured is recorded as no data, not refused.</summary>
    [JsonFixture("Fixtures/contract/project_manifest/never_measured_overlay.json")]
    public void NeverMeasuredInTheOverlay_IsNoData(ItemReport<ProjectManifestEntry> report) =>
      Assert.That(report.Observed<string>(label: "no data"), Is.EqualTo("Umbrella.Tests"));

    [JsonFixture("Fixtures/contract/project_manifest/unmeasured_test_project.json")]
    [Fails(
      label: "[complete-set] every test project and example should be measured, declared skipped, or recorded as no data by the overlay"
    )]
    public void UnmeasuredTestProject_Fails(ItemReport<ProjectManifestEntry> report) =>
      Assert.That(
        report[
          label: "[complete-set] every test project and example should be measured, declared skipped, or recorded as no data by the overlay"
        ]
          .Offenders.Select(p => p.AssemblyName),
        Is.EqualTo(new[] { "Umbrella.Tests" })
      );

    /// <summary>Only the overlay may leave a project without data; a single run must measure it.</summary>
    [JsonFixture("Fixtures/contract/project_manifest/no_data_in_single_run.json")]
    [Fails(
      label: "[complete-set] every test project and example should be measured, declared skipped, or recorded as no data by the overlay"
    )]
    public void NoDataInASingleRun_Fails() { }

    [JsonFixture("Fixtures/contract/project_manifest/unmeasured_example.json")]
    [Fails(
      label: "[complete-set] every test project and example should be measured, declared skipped, or recorded as no data by the overlay"
    )]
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
    [Fails(label: "[paths] every reported file should be a source file of the staged tree")]
    public void ReportedPathNotInSource_Fails() { }

    /// <summary>How staging writes a report that names a URL: a row of its own, in no library, with no lines.</summary>
    [JsonFixture("Fixtures/contract/src_inventory/reported_url_as_staged.json")]
    [Fails(label: "[paths] every reported file should be a source file of the staged tree")]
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

  [FUnitItemTests(nameof(UnitCoverageReportTemplate))]
  public class UnitCoverageReportTemplateTests : FUnitCatalogContext
  {
    [FUnitItemTest]
    public void SupportedTokens_Pass() =>
      Assert.That(EvaluateValue("{{report_header}} at {{threshold_pct}}%").Failures, Is.Empty);

    [FUnitItemTest]
    public void MisspeltToken_Fails() =>
      Assert.That(
        EvaluateValue("{{report_header}} at {{treshold_pct}}%")
          .Failed(label: "every token should be one the report step fills")
      );
  }
#endif
}
