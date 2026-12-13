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
/// These items carry the coverage input contract's per-item rules. No flow
/// writes them, so their checks run at pre-flight and again before a step
/// reads them (<c>BeforeRead</c>): a failed or unfinished run, a filtered or
/// incomplete one, runs from two commits or two builds, URL or absolute
/// source paths, and reports with nothing instrumented all stop the flow
/// before any step runs. The rules that compare items with each other run in
/// the Coverage flow's first two steps (<c>VerifyRunScope</c>,
/// <c>VerifyCoverageXml</c>).
/// </remarks>
public partial class Catalog
{
  private static readonly Regex Sha1 = new("^[0-9a-f]{40}$", RegexOptions.Compiled);
  private static readonly Regex Sha256 = new("^[0-9a-f]{64}$", RegexOptions.Compiled);

  /// <summary>The staged run record: which runs, which commit, which settings.</summary>
  public IItem<CoverageRunRecord> CoverageRun =>
    Declare(
      Item.Of<CoverageRunRecord>("CoverageRun")
        .ReadOnly()
        .CheckConformsToSchema()
        .Check(
          condition: r => r.Schema == "flowthru.coverage-staged/v1",
          label: "staged data should use a known schema"
        )
        .Check(condition: r => r.LibraryRun.Status == "passed", label: "library run should have passed")
        .Check(
          condition: r => r.LibraryRun.FinishedAt.Length > 0,
          label: "library run should have finished"
        )
        .Check(condition: r => !r.LibraryRun.Filtered, label: "library run should not be filtered")
        .Check(
          condition: r => r.LibraryRun.CompleteLibrarySet,
          label: "library run should measure every library test project"
        )
        .Check(
          condition: r =>
            r.ExamplesRun is null
            || (
              r.ExamplesRun.Status == "passed"
              && r.ExamplesRun.FinishedAt.Length > 0
              && !r.ExamplesRun.Filtered
            ),
          label: "examples run should have passed"
        )
        .Check(
          condition: r => r.ExamplesRun is null || r.ExamplesRun.ExampleSelection == "all",
          label: "examples run should measure every example"
        )
        .Check(
          condition: r =>
            Sha1.IsMatch(r.CommitSha)
            && r.LibraryRun.CommitSha == r.CommitSha
            && (r.ExamplesRun is null || r.ExamplesRun.CommitSha == r.CommitSha),
          label: "runs should measure one commit"
        )
        .Check(
          condition: r => r.ExamplesRun is null || SameBuild(r.LibraryRun, r.ExamplesRun),
          label: "runs should measure one build"
        )
        .Check(
          condition: r =>
            Sha256.IsMatch(r.RunSettings.Sha256)
            && r.RunSettings.Sha256 == r.LibraryRun.RunSettingsSha256
            && r.RunSettings.Include.Length > 0,
          label: "exclusion settings should be disclosed"
        )
        .Check(
          condition: r => r.RunSettings.UseSourceLink == "false",
          label: "source paths should not be source-link urls"
        )
        // A dirty tree is measured honestly (the digest says exactly what was
        // measured), but the numbers describe code no commit holds.
        .Check(
          condition: r => !r.Dirty,
          label: "measured tree should be clean",
          severity: CheckSeverity.Warn
        )
        .Observe(metric: r => r.LibraryRun.RunId, label: "library run")
        .Observe(metric: r => r.ExamplesRun?.RunId ?? "none", label: "examples run")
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
        .CheckEach(condition: e => e.Status == "ok", label: "every entry should have passed")
        .CheckEach(condition: e => !e.Filtered, label: "no entry should be filtered")
        .CheckEach(
          condition: e => Sha1.IsMatch(e.CommitSha),
          label: "every entry should name its commit"
        )
        .CheckEach(
          condition: e => e.Kind is "project" or "example",
          label: "every entry should be a project or an example"
        )
        .CheckEach(
          condition: e => e.LinesValid > 0,
          label: "every report should have instrumented lines"
        )
        .CheckEach(
          condition: e => e.TargetState != "measured" || e.TargetLinesCovered > 0,
          label: "every target with code should be hit"
        )
        .CheckEach(
          condition: e => e.Kind != "example" || e.LinesCovered > 0,
          label: "every example should hit library code"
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
          label: "no target assembly with code should be zero-hit"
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
          label: "each report should name one source directory"
        )
        .Check(
          condition: d => d.Values.All(r => r.LinesValid > 0),
          label: "each report should have instrumented lines"
        )
        .Check(
          condition: d => !Filenames(d).Any(IsUrl),
          label: "class filenames should not be urls"
        )
        .Check(
          condition: d => Filenames(d).All(f => IsUrl(f) || IsRelative(f)),
          label: "class filenames should be relative to their report's source"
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

  /// <summary>The solution's projects, from <c>Flowthru.slnx</c> and the csproj files.</summary>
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
        .Bind(b => b.Csv().OnLocal(Roots.Staged).At("projects.csv"))
    );

  /// <summary>
  /// Every <c>.cs</c> file under <c>src/</c> at the measured commit, with its
  /// owning Library project and exact line count.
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
    library.Dirty == examples.Dirty
    && library.DiffSha256 == examples.DiffSha256
    && library.Configuration == examples.Configuration
    && library.CoverletCollector == examples.CoverletCollector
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

#if FUNIT_ENABLED
  // ── Item tests ──────────────────────────────────────────────────────────
  //
  // Each contract rule above has a test that breaks it, so a rule that could
  // never fail can't hide here. The records are built in code: they are small,
  // and each test changes one field of a valid baseline.

  internal static class Fixtures
  {
    public const string Commit = "5b936dd557d2bf9658de1749ed9f5952fa06359c";
    public const string RunSettingsSha =
      "62a9eca9754687a9c1e3f082f306ef2246b18849df1ba8da45de32df111378cd";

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
        CoverletCollector = "6.0.2",
        DotnetSdk = "10.0.405",
        Filtered = false,
        Filter = "",
        ProjectSelection = "default",
        ExampleSelection = "all",
        CompleteLibrarySet = true,
        ExpectedLibraryProjects = ["Pkg.Tests"],
        UnselectedLibraryProjects = [],
        SelectedExamples = ["Ex"],
        RunSettingsSha256 = RunSettingsSha,
        GatedTiers = [new GatedTierState { Name = "postgres", Active = false }],
      };

    public static CoverageRunRecord Record(
      CoverageRunInfo? library = null,
      CoverageRunInfo? examples = null
    ) =>
      new()
      {
        Schema = "flowthru.coverage-staged/v1",
        StagedAt = "2026-12-13T02:00:00Z",
        CommitSha = Commit,
        Dirty = false,
        DiffSha256 = "",
        TreeMode = "commit",
        ExamplesSource = examples is null ? "none" : "separate-run",
        LibraryRun = library ?? Run(),
        ExamplesRun = examples,
        RunSettings = new CoverageRunSettings
        {
          Path = "coverlet.runsettings",
          Sha256 = RunSettingsSha,
          Include = "[Flowthru*]*",
          Exclude = "[*.Tests]*",
          ExcludeByAttribute = "Obsolete,GeneratedCodeAttribute,ExcludeFromCodeCoverageAttribute",
          ExcludeByFile = "**/obj/**/*.cs",
          UseSourceLink = "false",
          SkipAutoProps = "true",
        },
      };

    public static CoverageEntryRow Entry(string name = "Pkg.Tests", string kind = "project") =>
      new()
      {
        RunId = "lib",
        CommitSha = Commit,
        Kind = kind,
        Name = name,
        Csproj = kind == "project" ? $"tests/core/{name}/{name}.csproj" : "",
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

    public static CoberturaReport Report(params string[] filenames) =>
      Report(filenames, linesValid: 1, sources: ["/repo/src/core/Pkg/"]);

    public static CoberturaReport Report(string[] filenames, int linesValid, List<string> sources) =>
      new()
      {
        LinesValid = linesValid,
        LinesCovered = linesValid,
        Sources = sources,
        Packages =
        [
          new CoberturaPackage
          {
            Name = "Pkg",
            Classes = filenames
              .Select(f => new CoberturaClass { Name = "Pkg.A", Filename = f })
              .ToList(),
          },
        ],
      };
  }

  [FUnitItemTests(nameof(CoverageRun))]
  public class CoverageRunTests : FUnitCatalogContext
  {
    [FUnitItemTest]
    public void PassedCleanRun_PassesEveryRule() =>
      Assert.That(EvaluateValue(Fixtures.Record(examples: Fixtures.Run("ex"))).Failures.Count == 0);

    [FUnitItemTest]
    public void UnknownSchema_Fails() =>
      Assert.That(
        EvaluateValue(Fixtures.Record() with { Schema = "v0" })
          .FailedOnly(label: "staged data should use a known schema")
      );

    [FUnitItemTest]
    public void FailedRun_Fails() =>
      Assert.That(
        EvaluateValue(Fixtures.Record(Fixtures.Run() with { Status = "failed" }))
          .FailedOnly(label: "library run should have passed")
      );

    [FUnitItemTest]
    public void UnfinishedRun_Fails() =>
      Assert.That(
        EvaluateValue(Fixtures.Record(Fixtures.Run() with { FinishedAt = "" }))
          .FailedOnly(label: "library run should have finished")
      );

    [FUnitItemTest]
    public void FilteredRun_Fails() =>
      Assert.That(
        EvaluateValue(Fixtures.Record(Fixtures.Run() with { Filtered = true }))
          .FailedOnly(label: "library run should not be filtered")
      );

    [FUnitItemTest]
    public void PartialLibrarySet_Fails() =>
      Assert.That(
        EvaluateValue(Fixtures.Record(Fixtures.Run() with { CompleteLibrarySet = false }))
          .FailedOnly(label: "library run should measure every library test project")
      );

    [FUnitItemTest]
    public void FailedExamplesRun_Fails() =>
      Assert.That(
        EvaluateValue(Fixtures.Record(examples: Fixtures.Run("ex") with { Status = "interrupted" }))
          .FailedOnly(label: "examples run should have passed")
      );

    [FUnitItemTest]
    public void PartialExamplesRun_Fails() =>
      Assert.That(
        EvaluateValue(
            Fixtures.Record(examples: Fixtures.Run("ex") with { ExampleSelection = "affected" })
          )
          .FailedOnly(label: "examples run should measure every example")
      );

    [FUnitItemTest]
    public void ExamplesFromAnotherCommit_Fail() =>
      Assert.That(
        EvaluateValue(
            Fixtures.Record(
              examples: Fixtures.Run("ex") with { CommitSha = new string('a', 40) }
            )
          )
          .FailedOnly(label: "runs should measure one commit")
      );

    [FUnitItemTest]
    public void ExamplesFromAnotherTree_Fail() =>
      Assert.That(
        EvaluateValue(
            Fixtures.Record(
              examples: Fixtures.Run("ex") with { Dirty = true, DiffSha256 = new string('b', 64) }
            )
          )
          .FailedOnly(label: "runs should measure one build")
      );

    [FUnitItemTest]
    public void UndisclosedRunSettings_Fail() =>
      Assert.That(
        EvaluateValue(
            Fixtures.Record() with
            {
              RunSettings = Fixtures.Record().RunSettings with { Sha256 = "" },
            }
          )
          .FailedOnly(label: "exclusion settings should be disclosed")
      );

    [FUnitItemTest]
    public void SourceLinkOn_Fails() =>
      Assert.That(
        EvaluateValue(
            Fixtures.Record() with
            {
              RunSettings = Fixtures.Record().RunSettings with { UseSourceLink = "true" },
            }
          )
          .FailedOnly(label: "source paths should not be source-link urls")
      );

    [FUnitItemTest]
    public void DirtyTree_OnlyWarns()
    {
      var report = EvaluateValue(Fixtures.Record() with { Dirty = true });
      Assert.That(report.FailedOnly(label: "measured tree should be clean"));
      Assert.That(report.Observed<string>(label: "gated tiers that did not run"), Is.EqualTo("postgres"));
    }
  }

  [FUnitItemTests(nameof(CoverageEntries))]
  public class CoverageEntriesTests : FUnitCatalogContext
  {
    [FUnitItemTest]
    public void ValidEntries_PassEveryRule() =>
      Assert.That(
        Evaluate([Fixtures.Entry(), Fixtures.Entry("Ex", kind: "example")]).Failures.Count == 0
      );

    [FUnitItemTest]
    public void ErroredEntry_Fails() =>
      Assert.That(
        Evaluate([Fixtures.Entry() with { Status = "error" }])
          .FailedOnly(label: "every entry should have passed")
      );

    [FUnitItemTest]
    public void FilteredEntry_Fails() =>
      Assert.That(
        Evaluate([Fixtures.Entry() with { Filtered = true }])
          .FailedOnly(label: "no entry should be filtered")
      );

    [FUnitItemTest]
    public void EntryWithoutCommit_Fails() =>
      Assert.That(
        Evaluate([Fixtures.Entry() with { CommitSha = "HEAD" }])
          .FailedOnly(label: "every entry should name its commit")
      );

    [FUnitItemTest]
    public void UnknownKind_Fails() =>
      Assert.That(
        Evaluate([Fixtures.Entry() with { Kind = "benchmark" }])
          .FailedOnly(label: "every entry should be a project or an example")
      );

    [FUnitItemTest]
    public void LinesValidZero_Fails() =>
      Assert.That(
        Evaluate([Fixtures.Entry() with { LinesValid = 0, LinesCovered = 0 }])
          .FailedOnly(label: "every report should have instrumented lines")
      );

    [FUnitItemTest]
    public void TargetNeverHit_Fails() =>
      Assert.That(
        Evaluate([Fixtures.Entry() with { TargetLinesCovered = 0 }])
          .FailedOnly(label: "every target with code should be hit")
      );

    [FUnitItemTest]
    public void TargetWithoutCode_IsNotAViolation() =>
      Assert.That(
        Evaluate(
            [
              Fixtures.Entry() with
              {
                TargetState = "target-has-no-code",
                TargetHasCode = false,
                TargetLinesCovered = 0,
              },
            ]
          )
          .Passed(label: "every target with code should be hit")
      );

    [FUnitItemTest]
    public void ExampleThatHitNothing_Fails() =>
      Assert.That(
        Evaluate([Fixtures.Entry("Ex", kind: "example") with { LinesCovered = 0 }])
          .FailedOnly(label: "every example should hit library code")
      );

    [FUnitItemTest]
    public void DuplicateEntry_Fails() =>
      Assert.That(
        Evaluate([Fixtures.Entry(), Fixtures.Entry()]).FailedOnly(label: "entry names should be unique")
      );

    [FUnitItemTest]
    public void NoEntries_Fail() =>
      Assert.That(Evaluate(Array.Empty<CoverageEntryRow>()).Failed(label: "should not be empty"));
  }

  [FUnitItemTests(nameof(CoverageXmlFiles))]
  public class CoverageXmlFilesTests : FUnitCatalogContext
  {
    private static DirectoryOf<CoberturaReport> Dir(params CoberturaReport[] reports) =>
      new(reports.Select((r, i) => (Key: $"E{i}.xml", r)).ToDictionary(t => t.Key, t => t.r));

    [FUnitItemTest]
    public void RelativeFilenames_PassEveryRule() =>
      Assert.That(
        EvaluateValue(Dir(Fixtures.Report("A.cs", "Sub/B.cs"))).Failures.Count == 0
      );

    [FUnitItemTest]
    public void SourceLinkUrl_Fails() =>
      Assert.That(
        EvaluateValue(
            Dir(Fixtures.Report("https://raw.githubusercontent.com/o/flowthru/abc/src/A.cs"))
          )
          .FailedOnly(label: "class filenames should not be urls")
      );

    [FUnitItemTest]
    public void AbsoluteFilename_Fails() =>
      Assert.That(
        EvaluateValue(Dir(Fixtures.Report("/home/user/repo/src/A.cs")))
          .FailedOnly(label: "class filenames should be relative to their report's source")
      );

    [FUnitItemTest]
    public void TwoSources_Fail() =>
      Assert.That(
        EvaluateValue(Dir(Fixtures.Report(["A.cs"], linesValid: 1, sources: ["/a/", "/b/"])))
          .FailedOnly(label: "each report should name one source directory")
      );

    [FUnitItemTest]
    public void LinesValidZero_Fails() =>
      Assert.That(
        EvaluateValue(Dir(Fixtures.Report(["A.cs"], linesValid: 0, sources: ["/a/"])))
          .FailedOnly(label: "each report should have instrumented lines")
      );
  }
#endif
}
