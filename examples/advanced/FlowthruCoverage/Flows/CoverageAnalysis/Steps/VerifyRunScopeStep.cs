using Flowthru.Step;
using FlowthruCoverage.Data._01_Raw.Schemas;
using FlowthruCoverage.Data._02_Intermediate.Schemas;
#if FUNIT_ENABLED
using Flowthru.Step.Testing;
#endif

namespace FlowthruCoverage.Flows.Coverage.Steps;

/// <summary>
/// The first contract gate: compares the run record, the entries and the
/// solution's projects, and judges one-commit, complete-set, run-status and
/// shared-exclusions. Its findings' checks fail the step that loads them
/// (<see cref="VerifyCoverageXmlStep"/>) on any violation, so nothing
/// downstream runs.
/// </summary>
[FlowthruStep]
public static class VerifyRunScopeStep
{
  /// <summary>
  /// Bound from <c>Flowthru:Flows:Coverage:InputContract</c>.
  /// </summary>
  public record Options
  {
    /// <summary>
    /// Test projects in the solution that no coverage run measures, keyed by
    /// assembly name, each with the reason. Anything else missing from the run
    /// breaks the contract.
    /// </summary>
    public Dictionary<string, string> DeclaredSkips { get; init; } = new(StringComparer.Ordinal);
  }

  private static readonly string[] TestTypes = ["LibraryTest", "IntegrationTest"];

  public static Func<
    (CoverageRunRecord, IEnumerable<CoverageEntryRow>, IEnumerable<ProjectManifestEntry>, Options),
    IEnumerable<ContractFinding>
  > Create()
  {
    return inputs =>
    {
      var (run, entryRows, projectRows, options) = inputs;
      var entries = entryRows.ToList();
      var projects = projectRows.ToList();
      var skips = options.DeclaredSkips ?? new Dictionary<string, string>();
      var findings = new List<ContractFinding>();
      void Add(string point, string subject, bool holds, string detail) =>
        findings.Add(
          new ContractFinding
          {
            Point = point,
            Subject = subject,
            Holds = holds,
            Detail = detail,
          }
        );

      // ── One commit ────────────────────────────────────────────────────
      var stagedRuns = new HashSet<string>(StringComparer.Ordinal) { run.LibraryRun.RunId };
      if (run.ExamplesRun is not null)
        stagedRuns.Add(run.ExamplesRun.RunId);
      foreach (var e in entries)
      {
        var sameCommit = e.CommitSha == run.CommitSha;
        var knownRun = stagedRuns.Contains(e.RunId);
        Add(
          ContractPoints.SingleSha,
          e.Name,
          sameCommit && knownRun,
          !sameCommit ? $"measured commit {e.CommitSha}, the staged run is for {run.CommitSha}"
            : !knownRun ? $"came from run {e.RunId}, which the run record doesn't name"
            : $"commit {e.CommitSha[..8]}, run {e.RunId}"
        );
      }

      // ── Complete set ──────────────────────────────────────────────────
      var measuredProjects = entries
        .Where(e => e.Kind == "project")
        .Select(e => e.Name)
        .ToHashSet(StringComparer.Ordinal);
      var measuredExamples = entries
        .Where(e => e.Kind == "example")
        .Select(e => e.Name)
        .ToHashSet(StringComparer.Ordinal);
      var byName = projects.ToDictionary(p => p.AssemblyName, StringComparer.Ordinal);

      foreach (var p in projects.Where(p => p.InSolution && TestTypes.Contains(p.ProjectType)))
      {
        var measured = measuredProjects.Contains(p.AssemblyName);
        var skip = skips.GetValueOrDefault(p.AssemblyName);
        Add(
          ContractPoints.CompleteSet,
          p.AssemblyName,
          measured || skip is not null,
          measured ? "measured"
            : skip is not null ? $"declared skip: {skip}"
            : $"{p.ProjectType} in the solution with no entry in run {run.LibraryRun.RunId} and no declared skip"
        );
      }

      if (run.ExamplesRun is null)
      {
        Add(
          ContractPoints.CompleteSet,
          "examples",
          true,
          "no examples staged: integration coverage is not measured"
        );
      }
      else
      {
        foreach (var p in projects.Where(p => p.ProjectType == "Example"))
        {
          var measured = measuredExamples.Contains(p.AssemblyName);
          var skip = skips.GetValueOrDefault(p.AssemblyName);
          Add(
            ContractPoints.CompleteSet,
            p.AssemblyName,
            measured || skip is not null,
            measured ? "measured"
              : skip is not null ? $"declared skip: {skip}"
              : $"example with no entry in run {run.ExamplesRun.RunId} and no declared skip"
          );
        }
      }

      foreach (var e in entries)
      {
        var expected = e.Kind == "example" ? new[] { "Example" } : TestTypes;
        var known = byName.TryGetValue(e.Name, out var p) && expected.Contains(p.ProjectType);
        if (!known)
          Add(
            ContractPoints.CompleteSet,
            e.Name,
            false,
            $"{e.Kind} entry that is not a {string.Join(" or ", expected)} project of the solution"
          );
      }

      // ── Run status ────────────────────────────────────────────────────
      var okEntries = entries
        .Where(e => e.Status == "ok")
        .Select(e => (e.Kind, e.Name))
        .ToHashSet();
      foreach (var name in run.LibraryRun.ExpectedLibraryProjects)
        Add(
          ContractPoints.RunStatus,
          name,
          okEntries.Contains(("project", name)),
          okEntries.Contains(("project", name))
            ? "ok"
            : $"run {run.LibraryRun.RunId} expected it, but it has no ok entry"
        );
      foreach (var name in run.ExamplesRun?.SelectedExamples ?? [])
        Add(
          ContractPoints.RunStatus,
          name,
          okEntries.Contains(("example", name)),
          okEntries.Contains(("example", name))
            ? "ok"
            : $"run {run.ExamplesRun!.RunId} selected it, but it has no ok entry"
        );

      // ── Exclusions ────────────────────────────────────────────────────
      var rs = run.RunSettings;
      var shared =
        rs.Sha256 == run.LibraryRun.RunSettingsSha256
        && (run.ExamplesRun is null || rs.Sha256 == run.ExamplesRun.RunSettingsSha256);
      Add(
        ContractPoints.Exclusions,
        rs.Path,
        shared,
        shared
          ? $"sha256 {rs.Sha256[..Math.Min(12, rs.Sha256.Length)]}; Exclude={rs.Exclude}; "
            + $"ExcludeByAttribute={rs.ExcludeByAttribute}; ExcludeByFile={rs.ExcludeByFile}; "
            + $"SkipAutoProps={rs.SkipAutoProps}"
          : $"runs used different runsettings (record {rs.Sha256}, library {run.LibraryRun.RunSettingsSha256}, "
            + $"examples {run.ExamplesRun?.RunSettingsSha256 ?? "none"})"
      );

      // ── Declared skips that no longer mean anything ───────────────────
      foreach (var (name, reason) in skips)
      {
        var known = byName.ContainsKey(name);
        var measured = measuredProjects.Contains(name) || measuredExamples.Contains(name);
        Add(
          ContractPoints.StaleSkip,
          name,
          known && !measured,
          !known ? "declared skip names a project that isn't in the solution"
            : measured ? "declared skip names a project the run measured"
            : $"skipped: {reason}"
        );
      }

      return findings;
    };
  }

#if FUNIT_ENABLED
  /// <summary>FUnit tests for <see cref="VerifyRunScopeStep"/>.</summary>
  public class Tests : FUnitContext
  {
    private static ProjectManifestEntry Project(string name, string type) =>
      new()
      {
        AssemblyName = name,
        ProjectType = type,
        Subgroup = "Core",
        Csproj = $"x/{name}/{name}.csproj",
        ProjectDir = $"x/{name}/",
        InSolution = true,
        HasCode = true,
      };

    private static readonly ProjectManifestEntry[] Solution =
    [
      Project("Pkg", "Library"),
      Project("Pkg.Tests", "LibraryTest"),
      Project("Flowthru.Tests.Packaging", "IntegrationTest"),
      Project("Ex", "Example"),
    ];

    private static VerifyRunScopeStep.Options Skips(params (string, string)[] skips) =>
      new() { DeclaredSkips = skips.ToDictionary(s => s.Item1, s => s.Item2) };

    private List<ContractFinding> Judge(
      CoverageRunRecord? run = null,
      IEnumerable<CoverageEntryRow>? entries = null,
      VerifyRunScopeStep.Options? options = null
    ) =>
      Invoke(
          VerifyRunScopeStep.Create(),
          (
            run ?? Data.Catalog.Fixtures.Record(examples: Data.Catalog.Fixtures.Run("lib")),
            entries
              ?? [Data.Catalog.Fixtures.Entry(), Data.Catalog.Fixtures.Entry("Ex", kind: "example")],
            (IEnumerable<ProjectManifestEntry>)Solution,
            options ?? Skips(("Flowthru.Tests.Packaging", "exercises packed nupkgs"))
          )
        )
        .ToList();

    private static IEnumerable<ContractFinding> Broken(IEnumerable<ContractFinding> f) =>
      f.Where(x => !x.Holds);

    [FUnitStepTest(typeof(VerifyRunScopeStep))]
    public void CompleteRun_HoldsEverywhere() => Assert.That(Broken(Judge()), Is.Empty);

    [FUnitStepTest(typeof(VerifyRunScopeStep))]
    public void EntryFromAnotherCommit_BreaksSingleSha()
    {
      var other = Data.Catalog.Fixtures.Entry() with { CommitSha = new string('c', 40) };
      var broken = Broken(Judge(entries: [other, Data.Catalog.Fixtures.Entry("Ex", "example")]));
      Assert.That(broken.Select(f => (f.Point, f.Subject)), Is.EqualTo(new[] { (ContractPoints.SingleSha, "Pkg.Tests") }));
    }

    [FUnitStepTest(typeof(VerifyRunScopeStep))]
    public void MissingTestProject_BreaksCompleteSet()
    {
      var broken = Broken(Judge(options: Skips())).ToList();
      Assert.That(broken.Single().Point, Is.EqualTo(ContractPoints.CompleteSet));
      Assert.That(broken.Single().Subject, Is.EqualTo("Flowthru.Tests.Packaging"));
    }

    [FUnitStepTest(typeof(VerifyRunScopeStep))]
    public void EntryOutsideTheSolution_BreaksCompleteSet()
    {
      var stray = Data.Catalog.Fixtures.Entry("Retired.Tests");
      var broken = Broken(
        Judge(entries: [Data.Catalog.Fixtures.Entry(), stray, Data.Catalog.Fixtures.Entry("Ex", "example")])
      );
      Assert.That(broken.Select(f => f.Subject), Is.EqualTo(new[] { "Retired.Tests" }));
    }

    [FUnitStepTest(typeof(VerifyRunScopeStep))]
    public void MissingExpectedEntry_BreaksRunStatus()
    {
      var broken = Broken(Judge(entries: [Data.Catalog.Fixtures.Entry("Ex", "example")])).ToList();
      Assert.That(broken.Select(f => f.Point), Does.Contain(ContractPoints.RunStatus));
    }

    [FUnitStepTest(typeof(VerifyRunScopeStep))]
    public void ExamplesWithOtherRunSettings_BreakExclusions()
    {
      var run = Data.Catalog.Fixtures.Record(
        examples: Data.Catalog.Fixtures.Run("lib") with { RunSettingsSha256 = new string('d', 64) }
      );
      Assert.That(Broken(Judge(run: run)).Single().Point, Is.EqualTo(ContractPoints.Exclusions));
    }

    [FUnitStepTest(typeof(VerifyRunScopeStep))]
    public void SkipForUnknownProject_IsStale()
    {
      var broken = Broken(
        Judge(options: Skips(("Flowthru.Tests.Packaging", "nupkgs"), ("Gone.Tests", "retired")))
      );
      Assert.That(broken.Single().Point, Is.EqualTo(ContractPoints.StaleSkip));
    }
  }
#endif
}
