using System.Globalization;
using System.Text;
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
/// Fills the coverage report template: the run header and its warnings, a
/// scoreboard of every library (line and branch coverage by unit, integration,
/// peer and combined provenance), what was not measured, drill-downs for
/// libraries below the unit threshold, a method checklist of cold spots and
/// quick wins, and an exclusions appendix.
/// </summary>
/// <remarks>
/// <para>
/// Every number is read from <see cref="LibraryCoverageRow"/> and
/// <see cref="ProvenanceIcicleNode"/> rows, which count the canonical fact table
/// through <see cref="CoverageDefinition"/>; this step formats, it never counts
/// lines. A percent that was not measured renders as an em dash, never 0%.
/// </para>
/// <para>
/// Methods are ranked by real fractions of their coverable lines. A <b>cold
/// spot</b> is a method whose combined coverage (any entry) is below the
/// threshold, least covered first, then most uncovered lines. A <b>quick win</b>
/// is a method other tests already cover to the threshold but whose unit
/// coverage is below it, lowest unit fraction first, then most lines to gain.
/// </para>
/// <para>
/// Tokens of the form <c>{{name}}</c> are replaced (see <see cref="SupportedTokens"/>);
/// unknown tokens are left untouched.
/// </para>
/// </remarks>
[FlowthruStep]
public static class BuildUnitCoverageReportStep
{
  /// <summary>
  /// Report options, bound from <c>Flowthru:Flows:Reporting:UnitCoverageReportOptions</c>;
  /// changing them invalidates the step's cached output.
  /// </summary>
  public record Options
  {
    /// <summary>Coverage fraction below which a library or method is flagged.</summary>
    public double UnitThreshold { get; init; } = 0.80;

    /// <summary>Cold spots and quick wins listed per library; the rest are counted and left to the CSVs.</summary>
    public int MethodsPerLibrary { get; init; } = 10;
  }

  /// <summary>Token names this step substitutes.</summary>
  public static readonly IReadOnlyList<string> SupportedTokens =
  [
    "report_header",
    "threshold_pct",
    "total_libraries",
    "failing_count",
    "quick_wins_count",
    "cold_spots_count",
    "scoreboard_table",
    "not_measured_section",
    "drilldown_sections",
    "quick_wins_sections",
    "cold_spots_sections",
    "exclusions_appendix",
  ];

  public static Func<
    (
      IEnumerable<LibraryCoverageRow>,
      IEnumerable<ProvenanceIcicleNode>,
      ReportHeader,
      string,
      Options
    ),
    byte[]
  > Create()
  {
    return inputs =>
    {
      var (libraryRows, nodeRows, header, template, options) = inputs;
      var threshold = options.UnitThreshold;
      var libraries = libraryRows.ToList();
      var nodes = nodeRows.ToList();
      var measured = libraries.Where(l => l.State == CoverageStates.Measured).ToList();
      var methods = nodes.Where(n => n.Level == "Method" && n.TotalLines > 0).ToList();
      var coldSpots = methods.Where(m => IsColdSpot(m, threshold)).ToList();
      var quickWins = methods.Where(m => IsQuickWin(m, threshold)).ToList();

      var subs = new Dictionary<string, string>(StringComparer.Ordinal)
      {
        ["report_header"] = RenderHeader(header),
        ["threshold_pct"] = Int((int)Math.Round(threshold * 100)),
        ["total_libraries"] = Int(measured.Count),
        ["failing_count"] = Int(measured.Count(l => FailsUnit(l, threshold))),
        ["quick_wins_count"] = Int(quickWins.Count),
        ["cold_spots_count"] = Int(coldSpots.Count),
        ["scoreboard_table"] = RenderScoreboard(measured, threshold),
        ["not_measured_section"] = RenderNotMeasured(libraries, nodes, header),
        ["drilldown_sections"] = RenderDrilldown(nodes, measured, threshold),
        ["cold_spots_sections"] = RenderMethods(
          coldSpots
            .OrderBy(m => Fraction(m.CombinedCovered, m.TotalLines))
            .ThenByDescending(m => m.TotalLines - m.CombinedCovered),
          options.MethodsPerLibrary,
          m =>
            $"{Lines(m.TotalLines)} lines, **{CoverageDefinition.Format(m.CombinedCovered, m.TotalLines)}** covered"
            + $" (unit {UnitPct(m)}){Branches(m.CombinedBranchesCovered, m.BranchesValid)}, {Lines(m.TotalLines - m.CombinedCovered)} uncovered"
        ),
        ["quick_wins_sections"] = RenderMethods(
          quickWins
            .OrderBy(m => Fraction(m.UnitCovered, m.TotalLines))
            .ThenByDescending(m => m.CombinedCovered - m.UnitCovered),
          options.MethodsPerLibrary,
          m =>
            $"{Lines(m.TotalLines)} lines, unit **{UnitPct(m)}**, combined {CoverageDefinition.Format(m.CombinedCovered, m.TotalLines)}"
            + $" (integration {IntegrationPct(m)}, peer {CoverageDefinition.Format(m.PeerCovered, m.TotalLines)})"
        ),
        ["exclusions_appendix"] = RenderAppendix(libraries, nodes, header),
      };

      return Encoding.UTF8.GetBytes(Substitute(template, subs));
    };
  }

  internal static string Substitute(string template, IReadOnlyDictionary<string, string> subs)
  {
    var output = template;
    foreach (var (token, value) in subs)
      output = output.Replace("{{" + token + "}}", value);
    return output;
  }

  // ── Definitions ────────────────────────────────────────────────────

  /// <summary>Combined (any entry) coverage below the threshold.</summary>
  internal static bool IsColdSpot(ProvenanceIcicleNode m, double threshold) =>
    CoverageDefinition.Below(m.CombinedCovered, m.TotalLines, threshold);

  /// <summary>Combined coverage at the threshold, measured unit coverage below it.</summary>
  internal static bool IsQuickWin(ProvenanceIcicleNode m, double threshold) =>
    m.UnitMeasured
    && !IsColdSpot(m, threshold)
    && CoverageDefinition.Below(m.UnitCovered, m.TotalLines, threshold);

  /// <summary>Unit coverage measured and below the threshold, or not measured at all.</summary>
  internal static bool FailsUnit(LibraryCoverageRow l, double threshold) =>
    l.UnitState != CoverageStates.Measured
    || CoverageDefinition.Below(l.UnitCovered, l.Lines, threshold);

  private static int LinesToThreshold(int covered, int total, double threshold) =>
    total <= 0 ? 0 : (int)Math.Ceiling(Math.Max(0.0, threshold * total - covered));

  private static double Fraction(int covered, int total) =>
    total > 0 ? (double)covered / total : 1.0;

  private static string Int(int n) => n.ToString(CultureInfo.InvariantCulture);

  private static string Lines(int n) => n.ToString("N0", CultureInfo.InvariantCulture);

  private static string UnitPct(ProvenanceIcicleNode n) =>
    n.UnitMeasured ? CoverageDefinition.Format(n.UnitCovered, n.TotalLines) : "—";

  private static string IntegrationPct(ProvenanceIcicleNode n) =>
    n.IntegrationMeasured ? CoverageDefinition.Format(n.IntegrationCovered, n.TotalLines) : "—";

  private static string Branches(int covered, int valid) =>
    valid > 0 ? $", branches {CoverageDefinition.Format(covered, valid)} ({covered}/{valid})" : "";

  private static string Short(string sha) => sha.Length > 8 ? sha[..8] : sha;

  private static string Cell(string text) => text.Replace("|", "\\|").Replace("\n", " ");

  // ── Header ─────────────────────────────────────────────────────────

  internal static string RenderHeader(ReportHeader h)
  {
    var sb = new StringBuilder();
    if (h.Warnings.Count > 0)
    {
      sb.AppendLine("> **Read before trusting any number below:**");
      sb.AppendLine(">");
      foreach (var w in h.Warnings)
        sb.AppendLine($"> - **{w}**");
      sb.AppendLine();
    }

    var tiersOn = h.GatedTiers.Where(t => t.Active).Select(t => t.Name).ToList();
    var tiersOff = h
      .GatedTiers.Where(t => !t.Active)
      .Select(t =>
        $"{t.Name} ({BuildReportHeaderStep.TierNote(h.SkippedTests.Where(s => s.Tier == t.Name).Sum(s => s.Count))})"
      )
      .ToList();
    var notRun = h.SkippedTests.Sum(s => s.Count);

    var overlay = h.Mode == "overlay";
    sb.AppendLine("| Run | |");
    sb.AppendLine("|---|---|");
    sb.AppendLine($"| Run id | `{h.RunId}` |");
    sb.AppendLine(
      $"| Staged | {h.StagedAt}, "
        + (
          overlay
            ? $"the overlay of {h.Runs.Count} run(s): each entry from the newest run in which it passed that still measures the staged files"
            : "one run"
        )
        + " |"
    );
    sb.AppendLine(
      $"| Commit | `{h.CommitSha}` on `{h.Branch}`, tree `{Short(h.StagedTree)}`, "
        + (h.Dirty ? "**dirty** (uncommitted changes)" : "clean")
        + " |"
    );
    sb.AppendLine($"| Collected | {h.CollectedFrom} → {h.CollectedTo} |");
    if (overlay)
      sb.AppendLine($"| Runs | {Cell(string.Join("; ", h.Runs))} |");
    sb.AppendLine(
      $"| Examples | {(h.IntegrationMeasured ? "measured" : "**not measured**: integration coverage not measured")} |"
    );
    sb.AppendLine($"| Coverage tool | {h.CoverageTool}; {h.Toolchain} |");
    sb.AppendLine(
      $"| Settings | `{h.RunSettings.Path}` sha256 `{h.RunSettings.Sha256}` (rules in the appendix) |"
    );
    sb.AppendLine(
      $"| Gated test tiers | ran: {(tiersOn.Count > 0 ? string.Join(", ", tiersOn) : "none")}; "
        + $"not configured: {(tiersOff.Count > 0 ? string.Join(", ", tiersOff) : "none")} |"
    );
    sb.AppendLine($"| Tests not run | {notRun} |");
    sb.AppendLine(
      $"| Input contract | **{h.ContractVerdict}**: every contract check on the staged inputs passed |"
    );
    sb.AppendLine(
      $"| Declared skips | {(h.DeclaredSkips.Count > 0 ? Cell(string.Join("; ", h.DeclaredSkips)) : "none")} |"
    );
    sb.AppendLine(
      $"| Empty reports accepted | {(h.EmptyReportsAccepted.Count > 0 ? string.Join(", ", h.EmptyReportsAccepted) + " (target has no code, so its tests load nothing measured)" : "none")} |"
    );
    if (h.IgnoredRuns.Count > 0)
      sb.AppendLine($"| Ignored runs | {Cell(string.Join("; ", h.IgnoredRuns))} |");

    RenderEntries(sb, h);

    if (h.SkippedTests.Count > 0)
    {
      sb.AppendLine();
      sb.AppendLine("Tests that did not run (lines only they reach are counted as uncovered):");
      sb.AppendLine();
      sb.AppendLine("| Test project | Tests | Tier | Reason |");
      sb.AppendLine("|---|---:|---|---|");
      foreach (var s in h.SkippedTests)
        sb.AppendLine(
          $"| {s.Entry} | {s.Count} | {(s.Tier.Length > 0 ? s.Tier : "opt-in")} | {Cell(Truncate(s.Reason, 140))} |"
        );
    }
    return sb.ToString().TrimEnd();
  }

  private static string Truncate(string s, int max) => s.Length <= max ? s : s[..(max - 1)] + "…";

  /// <summary>
  /// Where each entry's numbers come from, collapsed: its run and age, and what
  /// a reader must know about it. Stale entries and entries with no data are
  /// in italics: neither counts toward any figure in the report.
  /// </summary>
  private static void RenderEntries(StringBuilder sb, ReportHeader h)
  {
    if (h.Entries.Count == 0)
      return;
    var counted = h.Entries.Count(e => e.State == "counted");
    var partly = h.Entries.Count(e => e.State == "counted" && e.DroppedFiles > 0);
    var stale = h.Entries.Count(e => e.State == "stale");
    var noData = h.Entries.Count(e => e.State == "no data");
    sb.AppendLine();
    sb.AppendLine(
      $"<details><summary>Entries: {counted} counted ({partly} partly stale), {stale} stale, {noData} no data</summary>"
    );
    sb.AppendLine();
    sb.AppendLine(
      "Only counted entries reach any figure below. A file that changed since an entry's run is not counted from that entry (its other files are); "
        + "a stale entry's tests, settings or build changed since, or it measured with other coverage settings: it is shown, not counted."
    );
    sb.AppendLine();
    sb.AppendLine("| Entry | Kind | State | Run | Age | Files not counted | Notes |");
    sb.AppendLine("|---|---|---|---|---:|---:|---|");
    foreach (var e in h.Entries)
    {
      var name = e.State == "counted" ? e.Entry : $"_{e.Entry}_";
      var notes = new[]
      {
        e.Filter,
        e.Note,
        e.LatestFailure.Length > 0 ? $"**latest attempt failed**: {e.LatestFailure}" : "",
      }.Where(n => n.Length > 0);
      sb.AppendLine(
        $"| {name} | {e.Kind} | {e.State} | {(e.RunId.Length > 0 ? $"`{e.RunId}`" : "")} | {e.Age} | {(e.DroppedFiles > 0 ? e.DroppedFiles : "")} | {Cell(string.Join("; ", notes))} |"
      );
    }
    sb.AppendLine();
    sb.AppendLine("</details>");
  }

  // ── Scoreboard ─────────────────────────────────────────────────────

  private static string RenderScoreboard(List<LibraryCoverageRow> measured, double threshold)
  {
    if (measured.Count == 0)
      return "_No library was measured._";

    var rows = measured
      .OrderBy(l => l.UnitState == CoverageStates.Measured ? Fraction(l.UnitCovered, l.Lines) : -1)
      .ThenBy(l => l.Library, StringComparer.Ordinal)
      .ToList();

    var sb = new StringBuilder();
    sb.AppendLine(
      "| Library | Lines | Unit line | Unit branch | Integration | Peer | Combined line | Combined branch | Lines to threshold |"
    );
    sb.AppendLine("|---|---:|---:|---:|---:|---:|---:|---:|---:|");
    foreach (var l in rows)
    {
      var fails = FailsUnit(l, threshold);
      var name =
        l.Library
        + (l.TestsNotRun > 0 ? " †" : "")
        + (l.UnitState != CoverageStates.Measured ? " (no unit entry)" : "");
      var label = fails ? $"**{name}**" : $"✓ {name}";
      var gap =
        l.UnitState != CoverageStates.Measured ? "—"
        : fails ? Lines(LinesToThreshold(l.UnitCovered, l.Lines, threshold))
        : "";
      sb.AppendLine(
        $"| {label} | {Lines(l.Lines)} "
          + $"| {CoverageDefinition.Format(l.UnitPercent)} | {CoverageDefinition.Format(l.UnitBranchPercent)} "
          + $"| {CoverageDefinition.Format(l.IntegrationPercent)} | {CoverageDefinition.Format(l.PeerPercent)} "
          + $"| {CoverageDefinition.Format(l.CombinedPercent)} | {CoverageDefinition.Format(l.CombinedBranchPercent)} "
          + $"| {gap} |"
      );
    }

    var notRun = rows.Where(l => l.TestsNotRun > 0).ToList();
    if (notRun.Count > 0)
    {
      sb.AppendLine();
      sb.AppendLine(
        "† Some of the unit entry's tests did not run: "
          + string.Join("; ", notRun.Select(l => $"{l.Library} {l.TestsNotRun}"))
          + ". Their lines count as uncovered; see the header."
      );
    }
    return sb.ToString().TrimEnd();
  }

  // ── Not measured ───────────────────────────────────────────────────

  private static string RenderNotMeasured(
    List<LibraryCoverageRow> libraries,
    List<ProvenanceIcicleNode> nodes,
    ReportHeader header
  )
  {
    var sb = new StringBuilder();
    var unmeasured = libraries.Where(l => l.State == CoverageStates.Unmeasured).ToList();
    var noUnit = libraries
      .Where(l => l.State == CoverageStates.Measured && l.UnitState != CoverageStates.Measured)
      .ToList();
    var noCode = libraries.Where(l => l.State == CoverageStates.NoCode).ToList();

    if (unmeasured.Count > 0)
    {
      sb.AppendLine(
        "Libraries no report instrumented (no test project targets them and no other entry ran them). Nothing is known about their coverage:"
      );
      sb.AppendLine();
      sb.AppendLine("| Library | Files | Source lines | Coverage |");
      sb.AppendLine("|---|---:|---:|---|");
      foreach (var l in unmeasured)
      {
        var size = nodes.FirstOrDefault(n => n.Level == "Project" && n.Id == l.Library)?.Size ?? 0;
        sb.AppendLine($"| {l.Library} | {l.Files} | {Lines(size)} | not measured |");
      }
      sb.AppendLine();
    }
    if (noUnit.Count > 0)
    {
      sb.AppendLine(
        "Measured, but no test project declares them as its target, so unit coverage is not measured (—): "
          + string.Join(", ", noUnit.Select(l => l.Library))
          + "."
      );
      sb.AppendLine();
    }
    if (!header.IntegrationMeasured)
    {
      sb.AppendLine(
        "No counted example, so integration coverage is not measured for any library (—)."
      );
      sb.AppendLine();
    }
    if (noCode.Count > 0)
    {
      sb.AppendLine(
        $"Libraries with no C# source (nothing to cover): {string.Join(", ", noCode.Select(l => l.Library))}."
      );
      sb.AppendLine();
    }

    var files = nodes.Where(n => n.Level == "File").ToList();
    var byState = files
      .GroupBy(f => f.State)
      .ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
    sb.AppendLine(
      $"Files: {byState.GetValueOrDefault(CoverageStates.Measured)} measured, "
        + $"{byState.GetValueOrDefault(CoverageStates.Unmeasured)} not measured, "
        + $"{byState.GetValueOrDefault(CoverageStates.ExcludedByFile) + byState.GetValueOrDefault(CoverageStates.ExcludedByAttribute)} excluded by the runsettings (appendix), "
        + $"{byState.GetValueOrDefault(CoverageStates.NoCoverableLines)} with no coverable lines (declarations only: interfaces, enums, records with auto-properties). "
        + "Only measured files have a percent."
    );
    return sb.ToString().TrimEnd();
  }

  // ── Drill-down ─────────────────────────────────────────────────────

  private static string RenderDrilldown(
    List<ProvenanceIcicleNode> all,
    List<LibraryCoverageRow> measured,
    double threshold
  )
  {
    var failing = measured
      .Where(l => l.UnitState == CoverageStates.Measured && FailsUnit(l, threshold))
      .OrderBy(l => Fraction(l.UnitCovered, l.Lines))
      .ToList();
    if (failing.Count == 0)
      return "_Every library with a unit entry meets the unit threshold._";

    var sb = new StringBuilder();
    foreach (var library in failing)
    {
      sb.AppendLine($"### {library.Library}");
      sb.AppendLine();
      sb.AppendLine(
        $"Unit: **{CoverageDefinition.Format(library.UnitPercent)}** ({Lines(library.UnitCovered)} / {Lines(library.Lines)} lines), "
          + $"unit branches {CoverageDefinition.Format(library.UnitBranchPercent)}, combined {CoverageDefinition.Format(library.CombinedPercent)}. "
          + $"Needs **{Lines(LinesToThreshold(library.UnitCovered, library.Lines, threshold))}** more unit-covered lines to reach the threshold."
      );
      sb.AppendLine();

      var prefix = library.Library + "::";
      var subtrees = all.Where(n =>
          (n.Level == "Directory" || n.Level == "File")
          && n.State == CoverageStates.Measured
          && n.Id.StartsWith(prefix, StringComparison.Ordinal)
          && CoverageDefinition.Below(n.UnitCovered, n.TotalLines, threshold)
        )
        .OrderByDescending(n => LinesToThreshold(n.UnitCovered, n.TotalLines, threshold))
        .ThenBy(n => n.Id, StringComparer.Ordinal)
        .Take(10)
        .ToList();
      if (subtrees.Count == 0)
      {
        sb.AppendLine(
          "_No directory or file is itself below the threshold; the gap is spread thin._"
        );
        sb.AppendLine();
        continue;
      }

      sb.AppendLine(
        "| Path | Level | Lines | Unit line | Unit branch | Combined line | Lines to threshold |"
      );
      sb.AppendLine("|---|---|---:|---:|---:|---:|---:|");
      foreach (var n in subtrees)
        sb.AppendLine(
          $"| `{n.Id[prefix.Length..].TrimEnd('/')}` | {n.Level} | {Lines(n.TotalLines)} "
            + $"| {CoverageDefinition.Format(n.UnitCovered, n.TotalLines)} | {CoverageDefinition.Format(n.UnitBranchesCovered, n.BranchesValid)} "
            + $"| {CoverageDefinition.Format(n.CombinedCovered, n.TotalLines)} | {Lines(LinesToThreshold(n.UnitCovered, n.TotalLines, threshold))} |"
        );
      sb.AppendLine();
    }
    return sb.ToString().TrimEnd();
  }

  // ── Method checklist ───────────────────────────────────────────────

  private static string RenderMethods(
    IEnumerable<ProvenanceIcicleNode> ranked,
    int perLibrary,
    Func<ProvenanceIcicleNode, string> describe
  )
  {
    var byLibrary = ranked
      .GroupBy(m => LibraryOf(m.Id), StringComparer.Ordinal)
      .OrderBy(g => g.Key, StringComparer.Ordinal)
      .ToList();
    if (byLibrary.Count == 0)
      return "_None._";

    var sb = new StringBuilder();
    foreach (var library in byLibrary)
    {
      var list = library.ToList();
      sb.AppendLine($"#### {library.Key} ({list.Count})");
      sb.AppendLine();
      foreach (var m in list.Take(perLibrary))
        sb.AppendLine($"- `{FileOf(m.Id)}` → **{m.Label}**: {describe(m)}");
      if (list.Count > perLibrary)
        sb.AppendLine(
          $"- … and {list.Count - perLibrary} more (`03_Primary/method_hit_summary.csv`, library {library.Key})."
        );
      sb.AppendLine();
    }
    return sb.ToString().TrimEnd();
  }

  // Method id: "{library}::{relativePath}::{class}.{method}{signature}"
  private static string LibraryOf(string id) =>
    id.IndexOf("::", StringComparison.Ordinal) is var i and >= 0 ? id[..i] : id;

  private static string FileOf(string id)
  {
    var first = id.IndexOf("::", StringComparison.Ordinal);
    if (first < 0)
      return string.Empty;
    var rest = id[(first + 2)..];
    var second = rest.IndexOf("::", StringComparison.Ordinal);
    return second < 0 ? rest : rest[..second];
  }

  // ── Exclusions appendix ────────────────────────────────────────────

  private static string RenderAppendix(
    List<LibraryCoverageRow> libraries,
    List<ProvenanceIcicleNode> nodes,
    ReportHeader h
  )
  {
    var sb = new StringBuilder();
    var rs = h.RunSettings;
    sb.AppendLine("### Coverage settings");
    sb.AppendLine();
    sb.AppendLine(
      $"Measured by {h.CoverageTool}. Every pattern is a regular expression; module and source patterns match absolute paths."
    );
    sb.AppendLine();
    sb.AppendLine("| Setting | Value |");
    sb.AppendLine("|---|---|");
    sb.AppendLine($"| File | `{rs.Path}` |");
    sb.AppendLine($"| sha256 | `{rs.Sha256}` |");
    sb.AppendLine($"| ModulePaths include | {Patterns(rs.ModuleInclude)} |");
    sb.AppendLine($"| ModulePaths exclude | {Patterns(rs.ModuleExclude)} |");
    sb.AppendLine($"| Attributes exclude | {Patterns(rs.AttributeExclude)} |");
    sb.AppendLine($"| Sources exclude | {Patterns(rs.SourceExclude)} |");
    sb.AppendLine($"| Built-in exclusion lists merged | `{rs.MergeDefaults}` |");
    sb.AppendLine($"| SkipAutoProperties | `{rs.SkipAutoProperties}` |");
    sb.AppendLine(
      $"| Instrumentation | dynamic `{rs.DynamicManagedInstrumentation}`, static `{rs.StaticManagedInstrumentation}`, child processes `{rs.CollectFromChildProcesses}` |"
    );
    sb.AppendLine();

    sb.AppendLine("### What each rule removed");
    sb.AppendLine();
    var uninstrumented = libraries
      .Where(l => l.State == CoverageStates.Unmeasured)
      .Select(l => l.Library)
      .ToList();
    sb.AppendLine(
      "- **ModulePaths** (assemblies): test assemblies, the coverage example and third-party assemblies are not instrumented by design. "
        + (
          uninstrumented.Count == 0
            ? "Every library with code was instrumented by at least one report."
            : $"Libraries no report instrumented: {string.Join(", ", uninstrumented)}."
        )
    );

    var files = nodes.Where(n => n.Level == "File").ToList();
    var byGlob = files
      .Where(f => f.State == CoverageStates.ExcludedByFile)
      .GroupBy(f => f.ExcludedBy)
      .ToList();
    sb.AppendLine(
      "- **Sources exclude**: "
        + (
          byGlob.Count == 0
            ? "no `src/` file in the staged tree matches any pattern."
            : string.Join(
              "; ",
              byGlob.Select(g =>
                $"`{g.Key}` removed {g.Count()} file(s): {string.Join(", ", g.Select(f => $"`{f.Id.Replace("::", "/")}`"))}"
              )
            )
        )
    );

    var attributed = files
      .Where(f => f.ExcludedBy.Length > 0 && f.State != CoverageStates.ExcludedByFile)
      .ToList();
    var whole = attributed.Where(f => f.State == CoverageStates.ExcludedByAttribute).ToList();
    var partial = attributed.Where(f => f.State == CoverageStates.Measured).ToList();
    sb.AppendLine(
      $"- **Attributes exclude**: {attributed.Count} file(s) apply an excluded attribute (found by a text match on the source). "
        + $"{whole.Count} have no coverable lines left and are reported as excluded, not uncovered; "
        + $"{partial.Count} keep other measured members (only the marked members are gone)."
    );
    foreach (var f in attributed.OrderBy(f => f.Id, StringComparer.Ordinal))
      sb.AppendLine(
        $"  - `{f.Id.Replace("::", "/")}`: {f.ExcludedBy.Replace(";", ", ")} ({(f.State == CoverageStates.Measured ? $"partly; {Lines(f.TotalLines)} lines still measured" : "wholly excluded")})"
      );
    sb.AppendLine(
      $"- **SkipAutoProperties = {rs.SkipAutoProperties}**: auto-property accessors are not instrumented, so they are neither covered nor uncovered. "
        + "The report does not say which; files left with nothing else are counted as having no coverable lines."
    );
    sb.AppendLine();

    sb.AppendLine("### Dropped assemblies");
    sb.AppendLine();
    if (h.Dropped.Count == 0)
      sb.AppendLine("_Nothing was dropped._");
    else
    {
      sb.AppendLine(
        $"An entry's report lists every measured assembly its test process loaded. One it loaded but never ran (no covered line, not its target) says nothing about any test, "
          + $"so it is dropped ({h.Dropped.Where(d => d.Reason == FlattenCoberturaStep.ZeroHitNonTarget).Sum(d => d.Entries)} (entry, assembly) pairs); "
          + "an entry whose target has no code measures nothing (its empty report is accepted and disclosed in the header). Every drop is a row of `02_Intermediate/dropped_coverage.csv`."
      );
      sb.AppendLine();
      sb.AppendLine("| Assembly | Reason | Entries | Instrumented lines (per report) |");
      sb.AppendLine("|---|---|---:|---:|");
      foreach (var d in h.Dropped)
        sb.AppendLine($"| {d.Package} | {d.Reason} | {d.Entries} | {Lines(d.Lines)} |");
    }
    sb.AppendLine();

    sb.AppendLine("### Compiler-generated code");
    sb.AppendLine();
    var generated = libraries.Sum(l => l.GeneratedLines);
    var ordinals = nodes
      .Where(n =>
        n.Level == "Method" && n.Label.Contains("[overload unresolved", StringComparison.Ordinal)
      )
      .ToList();
    sb.AppendLine(
      $"{Lines(generated)} coverable lines were reported under compiler-generated code (async and iterator state machines, lambdas, local functions) "
        + "and are counted in the method they were written in. "
        + (
          ordinals.Count == 0
            ? "Every such body was matched to its method."
            : $"{ordinals.Count} bodies could not be matched to one overload (several overloads share the name); each is its own method row named by the compiler's ordinal:"
        )
    );
    foreach (var m in ordinals.OrderBy(m => m.Id, StringComparer.Ordinal))
      sb.AppendLine($"- `{FileOf(m.Id)}` → {m.Label} ({Lines(m.TotalLines)} lines)");
    sb.AppendLine();

    sb.AppendLine("### Linked sources");
    sb.AppendLine();
    var linked = libraries.Where(l => l.LinkedInLines > 0).ToList();
    if (linked.Count == 0)
      sb.AppendLine("_No library compiles another library's files._");
    else
    {
      sb.AppendLine(
        "A file compiled into several assemblies is counted once, under the library that owns it. Its lines leave the compiling library's count, "
          + "and the compiling library's own tests' runs of them are peer coverage of the owner, so each library's lines and unit-covered lines are "
          + "the runner's count of its target less these:"
      );
      sb.AppendLine();
      sb.AppendLine(
        "| Library | Linked-in lines | Covered by its unit entry | Runner's target count | Report |"
      );
      sb.AppendLine("|---|---:|---:|---:|---:|");
      foreach (var l in linked)
        sb.AppendLine(
          $"| {l.Library} | {Lines(l.LinkedInLines)} | {Lines(l.LinkedInCovered)} | {Lines(l.ManifestTargetCovered)} / {Lines(l.ManifestTargetLines)} | {Lines(l.UnitCovered)} / {Lines(l.Lines)} |"
        );
    }
    sb.AppendLine();

    sb.AppendLine("### Line and branch rules");
    sb.AppendLine();
    sb.AppendLine(
      "- **Lines** are covered or not: the collector records whether each entry ran a line, never how often, so no figure here is an execution count. "
        + "A line counts once per assembly, however many methods the report lists it under."
    );
    sb.AppendLine(
      "- **Branches** are the collector's condition coverage per line (`condition-coverage`: taken of total), and its rules are not coverlet's, "
        + "so branch percentages from runs before the switch to Microsoft Code Coverage are not comparable. It counts branches inside async lambdas, "
        + "which coverlet lost, and the compiler-generated branches of async and iterator state machines, which coverlet filtered out; "
        + "it does not count switch-expression dispatch or `await foreach` branches. Across all libraries the totals land close (75.5% against "
        + "coverlet's 75.8% on the comparison run), but single libraries move both ways."
    );
    return sb.ToString().TrimEnd();
  }

  private static string Patterns(IReadOnlyList<string> patterns) =>
    patterns.Count == 0 ? "none" : string.Join("<br>", patterns.Select(p => $"`{Cell(p)}`"));

#if FUNIT_ENABLED
  /// <summary>FUnit tests for <see cref="BuildUnitCoverageReportStep"/>.</summary>
  public class Tests : FUnitContext
  {
    private const string EchoTemplate =
      "HEADER:\n{{report_header}}\n"
      + "threshold={{threshold_pct}}\n"
      + "total={{total_libraries}}\n"
      + "failing={{failing_count}}\n"
      + "qw_count={{quick_wins_count}}\n"
      + "cs_count={{cold_spots_count}}\n"
      + "SCOREBOARD:\n{{scoreboard_table}}\n"
      + "NOT_MEASURED:\n{{not_measured_section}}\n"
      + "DRILLDOWN:\n{{drilldown_sections}}\n"
      + "QUICK_WINS:\n{{quick_wins_sections}}\n"
      + "COLD_SPOTS:\n{{cold_spots_sections}}\n"
      + "APPENDIX:\n{{exclusions_appendix}}\n";

    internal static ReportHeader Header(
      bool dirty = false,
      bool examples = true,
      string mode = "single-run"
    ) =>
      BuildReportHeaderStep.Create()(
        (
          Catalogs.Catalog.Fixtures.Record(examples: examples, mode: mode) with
          {
            Dirty = dirty,
          },
          [Catalogs.Catalog.Fixtures.Run()],
          [BuildLineFactsStep.Tests.Entry("Pkg.Tests")],
          [],
          []
        )
      );

    private static LineFact Fact(
      string relative,
      int line,
      string coveredBy,
      string method = "M",
      string library = "Pkg"
    ) => BuildProvenanceIcicleStep.Tests.Fact(relative, line, coveredBy, method, library);

    /// <summary>Runs the real library and icicle steps over the facts, then the report.</summary>
    internal static string Render(
      LineFact[] facts,
      bool unit = true,
      bool examples = true,
      bool dirty = false,
      string template = EchoTemplate,
      params SrcInventoryEntry[] files
    )
    {
      var libraries = facts
        .Select(f => f.Library)
        .Concat(files.Select(f => f.AssemblyName))
        .Append("Pkg")
        .Distinct()
        .ToArray();
      var units = unit
        ? libraries
          .Select(l =>
          {
            var lib = facts.Where(f => f.Library == l).ToList();
            return BuildLibraryCoverageStep.Tests.Unit(
              l,
              lib.Count,
              lib.Count(CoverageDefinition.IsUnit)
            );
          })
          .Where(u => u.ManifestLines > 0)
          .ToArray()
        : [];
      var rows = BuildLibraryCoverageStep
        .Create()(
          (
            facts,
            units,
            libraries.Select(l => BuildLineFactsStep.Tests.Library(l)).ToArray(),
            Catalogs.Catalog.Fixtures.Record(examples: examples),
            files
          )
        )
        .ToList();
      var nodes = BuildProvenanceIcicleStep.Create()((facts, rows, files)).ToList();
      return Encoding.UTF8.GetString(
        BuildUnitCoverageReportStep.Create()(
          (rows, nodes, Header(dirty, examples), template, new Options())
        )
      );
    }

    private static string Section(string md, string from, string to) =>
      md[
        (md.IndexOf(from, StringComparison.Ordinal) + from.Length)..md.IndexOf(
          to,
          StringComparison.Ordinal
        )
      ];

    [FUnitStepTest(typeof(BuildUnitCoverageReportStep))]
    public void PassingLibrary_HasACheckmark_AndNoDrilldown()
    {
      var md = Render(
        [.. Enumerable.Range(1, 9).Select(i => Fact("A.cs", i, "Pkg.Tests")), Fact("A.cs", 10, "")]
      );

      Assert.That(md, Does.Contain("| ✓ Pkg | 10 | 90.0% |"));
      Assert.That(md, Does.Contain("failing=0"));
      Assert.That(md, Does.Contain("meets the unit threshold"));
    }

    [FUnitStepTest(typeof(BuildUnitCoverageReportStep))]
    public void FailingLibrary_IsBold_WithItsGapAndBranches()
    {
      var facts = Enumerable
        .Range(1, 10)
        .Select(i =>
          Fact("A.cs", i, i <= 5 ? "Pkg.Tests" : "") with
          {
            BranchesValid = 2,
            UnitBranchesCovered = i <= 1 ? 1 : 0,
          }
        )
        .ToArray();
      var md = Render(facts);

      Assert.That(md, Does.Contain("| **Pkg** | 10 | 50.0% | 5.0% |"));
      Assert.That(md, Does.Contain("Needs **3** more unit-covered lines"));
      Assert.That(md, Does.Contain("failing=1"));
    }

    /// <summary>One hit doesn't take a method off the cold-spot list: it ranks on its fraction.</summary>
    [FUnitStepTest(typeof(BuildUnitCoverageReportStep))]
    public void ColdSpots_RankOnFractions_NotOnASingleHit()
    {
      var md = Render(
        [
          Fact("A.cs", 1, "Pkg.Tests", "OneHitOfFour"),
          Fact("A.cs", 2, "", "OneHitOfFour"),
          Fact("A.cs", 3, "", "OneHitOfFour"),
          Fact("A.cs", 4, "", "OneHitOfFour"),
          Fact("A.cs", 5, "", "Untouched"),
          Fact("A.cs", 6, "Pkg.Tests", "Covered"),
        ]
      );

      var cold = Section(md, "COLD_SPOTS:", "APPENDIX:");
      Assert.That(md, Does.Contain("cs_count=2"));
      Assert.That(
        cold.IndexOf("A.Untouched()", StringComparison.Ordinal),
        Is.LessThan(cold.IndexOf("A.OneHitOfFour()", StringComparison.Ordinal))
      );
      Assert.That(cold, Does.Contain("4 lines, **25.0%** covered"));
      Assert.That(cold, Does.Not.Contain("A.Covered()"));
    }

    /// <summary>A method other tests cover but unit tests don't is a quick win, not a cold spot.</summary>
    [FUnitStepTest(typeof(BuildUnitCoverageReportStep))]
    public void QuickWin_IsCoveredElsewhere_ButNotByUnitTests()
    {
      var md = Render(
        [
          Fact("A.cs", 1, "Ex", "Elsewhere"),
          Fact("A.cs", 2, "Peer.Tests", "Elsewhere"),
          Fact("B.cs", 1, "Pkg.Tests"),
        ]
      );

      Assert.That(md, Does.Contain("qw_count=1"));
      var quick = Section(md, "QUICK_WINS:", "COLD_SPOTS:");
      Assert.That(
        quick,
        Does.Contain("A.Elsewhere()")
          .And.Contain("unit **0.0%**, combined 100.0% (integration 50.0%, peer 50.0%)")
      );
    }

    /// <summary>Without a unit entry or examples, those columns are dashes and the gap is unknown.</summary>
    [FUnitStepTest(typeof(BuildUnitCoverageReportStep))]
    public void UnmeasuredKinds_RenderAsDashes_NeverZero()
    {
      var md = Render(
        [Fact("A.cs", 1, "Peer.Tests"), Fact("A.cs", 2, "")],
        unit: false,
        examples: false
      );

      Assert.That(
        md,
        Does.Contain("| **Pkg (no unit entry)** | 2 | — | — | — | 50.0% | 50.0% | — | — |")
      );
      Assert.That(md, Does.Contain("INTEGRATION NOT MEASURED"));
      Assert.That(md, Does.Contain("No counted example, so integration coverage is not measured"));
      Assert.That(md, Does.Contain("qw_count=0"));
    }

    /// <summary>A library no report instrumented is listed as not measured, not scored.</summary>
    [FUnitStepTest(typeof(BuildUnitCoverageReportStep))]
    public void UninstrumentedLibrary_IsListedAsNotMeasured()
    {
      var md = Render(
        [Fact("A.cs", 1, "Pkg.Tests")],
        files:
        [
          BuildLineFactsStep.Tests.File("Pkg", "A.cs"),
          BuildLineFactsStep.Tests.File("Http", "Client.cs", 120),
        ]
      );

      Assert.That(Section(md, "SCOREBOARD:", "NOT_MEASURED:"), Does.Not.Contain("Http"));
      Assert.That(
        Section(md, "NOT_MEASURED:", "DRILLDOWN:"),
        Does.Contain("| Http | 1 | 120 | not measured |")
      );
      Assert.That(md, Does.Contain("1 not measured"));
    }

    /// <summary>Excluded files are disclosed in the appendix with the rule that removed them.</summary>
    [FUnitStepTest(typeof(BuildUnitCoverageReportStep))]
    public void Appendix_DisclosesRulesAndExcludedFiles()
    {
      var md = Render(
        [Fact("A.cs", 1, "Pkg.Tests")],
        files:
        [
          BuildLineFactsStep.Tests.File("Pkg", "A.cs", attributes: "Obsolete:1"),
          BuildLineFactsStep.Tests.File(
            "Pkg",
            "Marker.cs",
            attributes: "ExcludeFromCodeCoverage:1"
          ),
        ]
      );

      var appendix = md[md.IndexOf("APPENDIX:", StringComparison.Ordinal)..];
      Assert.That(
        appendix,
        Does.Contain("| sha256 | `" + Catalogs.Catalog.Fixtures.RunSettingsSha + "` |")
      );
      Assert.That(
        appendix,
        Does.Contain("`Pkg/Marker.cs`: ExcludeFromCodeCoverage:1 (wholly excluded)")
      );
      Assert.That(
        appendix,
        Does.Contain("`Pkg/A.cs`: Obsolete:1 (partly; 1 lines still measured)")
      );
      Assert.That(md, Does.Contain("1 excluded by the runsettings"));
    }

    /// <summary>A dirty run says so in the header, first.</summary>
    [FUnitStepTest(typeof(BuildUnitCoverageReportStep))]
    public void DirtyRun_SaysSoAtTheTop()
    {
      var md = Render([Fact("A.cs", 1, "Pkg.Tests")], dirty: true);

      var header = Section(md, "HEADER:", "threshold=");
      Assert.That(
        header,
        Does.StartWith("\n> **Read before trusting any number below:**")
          .Or.StartWith("> **Read before")
      );
      Assert.That(header, Does.Contain("**DIRTY TREE"));
      Assert.That(header, Does.Contain("| Run id | `lib` |"));
      Assert.That(header, Does.Contain("**dirty**"));
    }

    /// <summary>The header lists every entry with its run and age; one that is not counted is in italics.</summary>
    [FUnitStepTest(typeof(BuildUnitCoverageReportStep))]
    public void Header_ListsEachEntrysRunAndAge()
    {
      var header = Header(mode: "overlay") with
      {
        Entries =
        [
          new()
          {
            Entry = "Pkg.Tests",
            Kind = "project",
            State = "counted",
            RunId = "hook",
            Age = "5m",
            Filter = "RequiresDocker tests excluded",
            LatestFailure = "",
            DroppedFiles = 0,
            Note = "",
          },
          new()
          {
            Entry = "Ex",
            Kind = "example",
            State = "counted",
            RunId = "full",
            Age = "3d",
            Filter = "",
            LatestFailure = "",
            DroppedFiles = 1,
            Note = "1 changed file(s) not counted: src/core/Pkg/A.cs",
          },
          new()
          {
            Entry = "Old.Tests",
            Kind = "project",
            State = "stale",
            RunId = "full",
            Age = "3d",
            Filter = "",
            LatestFailure = "hook (tests-failed)",
            DroppedFiles = 0,
            Note =
              "1 file(s) of its tests, settings or build changed since: tests/core/Old.Tests/A.cs",
          },
        ],
      };

      var md = RenderHeader(header);

      Assert.That(
        md,
        Does.Contain(
          "the overlay of 1 run(s): each entry from the newest run in which it passed that still measures the staged files"
        )
      );
      Assert.That(
        md,
        Does.Contain("<summary>Entries: 2 counted (1 partly stale), 1 stale, 0 no data</summary>")
      );
      Assert.That(
        md,
        Does.Contain(
          "| Pkg.Tests | project | counted | `hook` | 5m |  | RequiresDocker tests excluded |"
        )
      );
      Assert.That(
        md,
        Does.Contain(
          "| Ex | example | counted | `full` | 3d | 1 | 1 changed file(s) not counted: src/core/Pkg/A.cs |"
        )
      );
      Assert.That(
        md,
        Does.Contain(
          "| _Old.Tests_ | project | stale | `full` | 3d |  | 1 file(s) of its tests, settings or build changed since: tests/core/Old.Tests/A.cs; **latest attempt failed**: hook (tests-failed) |"
        )
      );
    }

    [FUnitStepTest(typeof(BuildUnitCoverageReportStep))]
    public void UnknownToken_IsLeftUntouched()
    {
      var md = Render(
        [Fact("A.cs", 1, "Pkg.Tests")],
        template: "Known: {{threshold_pct}} — Unknown: {{not_a_real_token}}"
      );

      Assert.That(md, Is.EqualTo("Known: 80 — Unknown: {{not_a_real_token}}"));
    }
  }
#endif
}
