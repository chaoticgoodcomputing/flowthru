using Flowthru.Step;
using FlowthruCoverage.Catalogs._01_Raw.Schemas;
using FlowthruCoverage.Catalogs._03_Primary.Schemas;
using FlowthruCoverage.Catalogs._04_Reporting.Schemas;
using FlowthruCoverage.Flows.Coverage.Steps;
#if FUNIT_ENABLED
using Flowthru.Step.Testing;
#endif

namespace FlowthruCoverage.Flows.Reporting.Steps;

/// <summary>
/// One <see cref="LibraryCoverageRow"/> per library in the solution: line and
/// branch coverage by unit, integration, peer and combined provenance, counted
/// from the canonical fact table, plus the library's state and its files'
/// states. What was not measured has no percent; it is never 0%.
/// </summary>
/// <remarks>
/// <para>
/// A library is <c>measured</c> when some report instrumented it, <c>no-code</c>
/// when it has no C# source, and <c>unmeasured</c> otherwise. Its unit coverage
/// is measured only when a counted entry declares it as its target; its
/// integration coverage only when a counted example was staged.
/// </para>
/// <para>
/// Each row carries the run manifest's own count of the unit entry's target and
/// the linked-source lines that move to another owner, so the catalog can check
/// that the unit figures reconcile with the runner's.
/// </para>
/// </remarks>
[FlowthruStep]
public static class BuildLibraryCoverageStep
{
  public static Func<
    (
      IEnumerable<LineFact>,
      IEnumerable<UnitReconciliationRow>,
      IEnumerable<ProjectManifestEntry>,
      CoverageRunRecord,
      IEnumerable<SrcInventoryEntry>
    ),
    IEnumerable<LibraryCoverageRow>
  > Create()
  {
    return inputs =>
    {
      var (factRows, reconciliationRows, manifest, run, inventory) = inputs;
      var facts = factRows.ToLookup(f => f.Library, StringComparer.Ordinal);
      var linesByFile = factRows.Select(f => f.RepoPath).ToHashSet(StringComparer.Ordinal);
      var reconciliation = reconciliationRows.ToDictionary(r => r.Library, StringComparer.Ordinal);
      var files = inventory.ToLookup(i => i.AssemblyName, StringComparer.Ordinal);
      var examplesRan = run.ExamplesMeasured;

      return manifest
        .Where(p => p.ProjectType == "Library")
        .OrderBy(p => p.AssemblyName, StringComparer.Ordinal)
        .Select(p =>
        {
          var c = CoverageDefinition.Count(facts[p.AssemblyName]);
          var state =
            !p.HasCode ? CoverageStates.NoCode
            : c.Lines > 0 ? CoverageStates.Measured
            : CoverageStates.Unmeasured;
          var measured = state == CoverageStates.Measured;
          var unit = reconciliation.GetValueOrDefault(p.AssemblyName);
          var unitMeasured = measured && unit is not null;
          var integrationMeasured = measured && examplesRan;
          var fileStates = files[p.AssemblyName]
            .Select(f =>
              CoverageStates.OfFile(
                linesByFile.Contains(f.RepoPath),
                f.ExcludedByFile,
                f.ExcludeAttributes,
                measured
              )
            )
            .ToList();

          return new LibraryCoverageRow
          {
            RunId = run.StagedId,
            Library = p.AssemblyName,
            Subgroup = p.Subgroup,
            State = state,
            Lines = c.Lines,
            UnitEntry = unit?.UnitEntry ?? "",
            UnitState = StateOf(p.HasCode, unitMeasured),
            UnitCovered = c.Unit,
            UnitPercent = unitMeasured ? CoverageDefinition.Percent(c.Unit, c.Lines) : null,
            IntegrationState = StateOf(p.HasCode, integrationMeasured),
            IntegrationCovered = c.Integration,
            IntegrationPercent = integrationMeasured
              ? CoverageDefinition.Percent(c.Integration, c.Lines)
              : null,
            PeerCovered = c.Peer,
            PeerPercent = measured ? CoverageDefinition.Percent(c.Peer, c.Lines) : null,
            CombinedCovered = c.Combined,
            CombinedPercent = measured ? CoverageDefinition.Percent(c.Combined, c.Lines) : null,
            BranchesValid = c.BranchesValid,
            UnitBranchesCovered = c.UnitBranches,
            UnitBranchPercent = unitMeasured
              ? CoverageDefinition.Percent(c.UnitBranches, c.BranchesValid)
              : null,
            CombinedBranchesCovered = c.CombinedBranches,
            CombinedBranchPercent = measured
              ? CoverageDefinition.Percent(c.CombinedBranches, c.BranchesValid)
              : null,
            GeneratedLines = c.GeneratedLines,
            Files = fileStates.Count,
            MeasuredFiles = fileStates.Count(s => s == CoverageStates.Measured),
            NoCoverableFiles = fileStates.Count(s => s == CoverageStates.NoCoverableLines),
            ExcludedFiles = fileStates.Count(s =>
              s is CoverageStates.ExcludedByFile or CoverageStates.ExcludedByAttribute
            ),
            UnmeasuredFiles = fileStates.Count(s => s == CoverageStates.Unmeasured),
            ManifestTargetLines = unit?.ManifestLines ?? 0,
            ManifestTargetCovered = unit?.ManifestCovered ?? 0,
            LinkedInLines = unit?.LinkedInLines ?? 0,
            LinkedInCovered = unit?.LinkedInCovered ?? 0,
            TestsNotRun = unit?.TestsNotRun ?? 0,
            NotRunReasons = unit?.NotRunReasons ?? "",
            UnitDroppedFiles = unit?.UnitDroppedFiles ?? 0,
          };
        })
        .ToList();
    };
  }

  private static string StateOf(bool hasCode, bool measured) =>
    !hasCode ? "n/a"
    : measured ? CoverageStates.Measured
    : CoverageStates.Unmeasured;

  /// <summary>
  /// Whether a row's unit figures equal the runner's count of its target, less
  /// the linked-in lines. A unit entry that dropped files of its target as
  /// changed since its run counts less than the runner did; the report says so.
  /// </summary>
  public static bool Reconciles(LibraryCoverageRow r) =>
    r.UnitState != CoverageStates.Measured
    || r.UnitDroppedFiles > 0
    || (
      r.Lines + r.LinkedInLines == r.ManifestTargetLines
      && r.UnitCovered + r.LinkedInCovered == r.ManifestTargetCovered
    );

  /// <summary>Whether a row shows a percent exactly for what was measured.</summary>
  public static bool PercentsMatchStates(LibraryCoverageRow r) =>
    (r.UnitPercent is null) == (r.UnitState != CoverageStates.Measured)
    && (r.IntegrationPercent is null) == (r.IntegrationState != CoverageStates.Measured)
    && (r.CombinedPercent is null) == (r.State != CoverageStates.Measured);

#if FUNIT_ENABLED
  /// <summary>FUnit tests for <see cref="BuildLibraryCoverageStep"/>.</summary>
  public class Tests : FUnitContext
  {
    private static LineFact Fact(
      string library,
      int line,
      string coveredBy,
      string file = "A.cs"
    ) =>
      BuildMethodCoverageStep.Tests.Fact(
        library + "." + file[..^3],
        "M",
        line,
        coveredBy,
        library: library
      ) with
      {
        RepoPath = $"src/core/{library}/{file}",
        RelativePath = file,
      };

    internal static UnitReconciliationRow Unit(
      string library,
      int lines,
      int covered,
      int linkedLines = 0,
      int linkedCovered = 0
    ) =>
      new()
      {
        Library = library,
        UnitEntry = library + ".Tests",
        ManifestLines = lines,
        ManifestCovered = covered,
        LinkedInLines = linkedLines,
        LinkedInCovered = linkedCovered,
        TestsNotRun = 0,
        NotRunReasons = "",
        UnitDroppedFiles = 0,
      };

    private List<LibraryCoverageRow> Run(
      LineFact[] facts,
      UnitReconciliationRow[] units,
      ProjectManifestEntry[] libraries,
      SrcInventoryEntry[] files,
      bool examples = true
    ) =>
      Invoke(
          BuildLibraryCoverageStep.Create(),
          (facts, units, libraries, Catalogs.Catalog.Fixtures.Record(examples: examples), files)
        )
        .ToList();

    [FUnitStepTest(typeof(BuildLibraryCoverageStep))]
    public void MeasuredLibrary_HasEveryProvenanceAndReconciles()
    {
      var row = Run(
          [
            Fact("Pkg", 1, "Pkg.Tests|Ex"),
            Fact("Pkg", 2, "Peer.Tests"),
            Fact("Pkg", 3, ""),
            Fact("Pkg", 4, "Pkg.Tests"),
          ],
          [Unit("Pkg", 4, 2)],
          [BuildLineFactsStep.Tests.Library("Pkg")],
          [BuildLineFactsStep.Tests.File("Pkg", "A.cs")]
        )
        .Single();

      Assert.That(
        (row.State, row.UnitState, row.IntegrationState),
        Is.EqualTo(("measured", "measured", "measured"))
      );
      Assert.That(
        (row.Lines, row.UnitPercent, row.IntegrationPercent, row.PeerPercent, row.CombinedPercent),
        Is.EqualTo((4, (double?)50.0, (double?)25.0, (double?)25.0, (double?)75.0))
      );
      Assert.That(Reconciles(row) && PercentsMatchStates(row));
    }

    /// <summary>No unit entry, no examples: those percents are empty, not 0%.</summary>
    [FUnitStepTest(typeof(BuildLibraryCoverageStep))]
    public void UnitAndIntegrationNotMeasured_HaveNoPercent()
    {
      var row = Run(
          [Fact("Pkg", 1, "Peer.Tests"), Fact("Pkg", 2, "")],
          [],
          [BuildLineFactsStep.Tests.Library("Pkg")],
          [BuildLineFactsStep.Tests.File("Pkg", "A.cs")],
          examples: false
        )
        .Single();

      Assert.That(
        (row.UnitState, row.UnitPercent, row.IntegrationState, row.IntegrationPercent),
        Is.EqualTo(("unmeasured", (double?)null, "unmeasured", (double?)null))
      );
      Assert.That(
        (row.CombinedPercent, row.UnitBranchPercent),
        Is.EqualTo(((double?)50.0, (double?)null))
      );
      Assert.That(PercentsMatchStates(row));
    }

    /// <summary>A library no report instrumented is unmeasured, with every file unmeasured; one with no code is no-code.</summary>
    [FUnitStepTest(typeof(BuildLibraryCoverageStep))]
    public void UninstrumentedLibrary_IsUnmeasured_NotZero()
    {
      var rows = Run(
        [],
        [],
        [
          BuildLineFactsStep.Tests.Library("Pkg"),
          BuildLineFactsStep.Tests.Library("Umbrella", hasCode: false),
        ],
        [BuildLineFactsStep.Tests.File("Pkg", "A.cs"), BuildLineFactsStep.Tests.File("Pkg", "B.cs")]
      );

      var pkg = rows.Single(r => r.Library == "Pkg");
      Assert.That(
        (pkg.State, pkg.CombinedPercent, pkg.UnitPercent, pkg.UnmeasuredFiles),
        Is.EqualTo(("unmeasured", (double?)null, (double?)null, 2))
      );
      Assert.That(rows.Single(r => r.Library == "Umbrella").State, Is.EqualTo("no-code"));
    }

    /// <summary>Files of a measured library without coverable lines are excluded (by glob or attribute) or have nothing to cover.</summary>
    [FUnitStepTest(typeof(BuildLibraryCoverageStep))]
    public void FileStates_SeparateExcludedFromNothingToCover()
    {
      var row = Run(
          [Fact("Pkg", 1, "Pkg.Tests")],
          [Unit("Pkg", 1, 1)],
          [BuildLineFactsStep.Tests.Library("Pkg")],
          [
            BuildLineFactsStep.Tests.File("Pkg", "A.cs"),
            BuildLineFactsStep.Tests.File(
              "Pkg",
              "Attr.cs",
              attributes: "ExcludeFromCodeCoverage:1"
            ),
            BuildLineFactsStep.Tests.File("Pkg", "Gen.g.cs", excludedByFile: "**/*.g.cs"),
            BuildLineFactsStep.Tests.File("Pkg", "IThing.cs"),
          ]
        )
        .Single();

      Assert.That(
        (
          row.Files,
          row.MeasuredFiles,
          row.ExcludedFiles,
          row.NoCoverableFiles,
          row.UnmeasuredFiles
        ),
        Is.EqualTo((4, 1, 2, 1, 0))
      );
    }

    /// <summary>Linked-in lines leave the library's count; the identity with the manifest still holds.</summary>
    [FUnitStepTest(typeof(BuildLibraryCoverageStep))]
    public void LinkedInLines_ReconcileWithTheManifest()
    {
      var row = Run(
          [Fact("Pkg", 1, "Pkg.Tests"), Fact("Pkg", 2, "")],
          [Unit("Pkg", 5, 3, linkedLines: 3, linkedCovered: 2)],
          [BuildLineFactsStep.Tests.Library("Pkg")],
          [BuildLineFactsStep.Tests.File("Pkg", "A.cs")]
        )
        .Single();

      Assert.That(Reconciles(row));
      Assert.That(Reconciles(row with { UnitCovered = 2 }), Is.False);
    }
  }
#endif
}
