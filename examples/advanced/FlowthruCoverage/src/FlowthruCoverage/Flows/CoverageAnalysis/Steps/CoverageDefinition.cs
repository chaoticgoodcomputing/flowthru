using System.Globalization;
using FlowthruCoverage.Catalogs._01_Raw.Schemas;
using FlowthruCoverage.Catalogs._03_Primary.Schemas;

namespace FlowthruCoverage.Flows.Coverage.Steps;

/// <summary>
/// The one definition of coverable and covered that every published figure uses.
/// Steps never count lines themselves: they select <see cref="LineFact"/> rows
/// and pass them to <see cref="Count"/>.
/// </summary>
/// <remarks>
/// <list type="bullet">
///   <item><b>Counted entry</b>: a staged entry that passed and is not stale
///   (it measured the staged content of every file it depends on). Only
///   counted entries reach the fact table; see <see cref="Counts"/>.</item>
///   <item><b>Coverable line</b>: a (file, line) of a library-owned file that
///   the coverage tool instrumented in at least one counted entry. One row of
///   <see cref="LineFact"/>.</item>
///   <item><b>Unit-covered</b>: the library's declared unit-test entry ran it, in
///   the library's own assembly.</item>
///   <item><b>Integration-covered</b>: an example entry ran it.</item>
///   <item><b>Peer-covered</b>: another test project ran it.</item>
///   <item><b>Combined</b>: any of the three.</item>
///   <item><b>Percent</b> = covered ÷ coverable × 100, rounded to one decimal; it
///   has no value (not 0) when nothing is coverable or the kind of coverage was
///   not measured.</item>
///   <item><b>Branches</b>: per line, Cobertura gives a count of branches taken,
///   not which ones, so branch coverage can't be unioned across entries. Unit
///   branch coverage is exact (one entry); integration, peer and combined take
///   the entry that took the most branches on each line, a lower bound.</item>
///   <item><b>No execution counts</b>: the collector records whether each
///   entry ran a line, not how often, so nothing here counts executions.</item>
/// </list>
/// </remarks>
public static class CoverageDefinition
{
  /// <summary>
  /// Whether an entry counts: it passed and is not stale. A stale entry stays
  /// visible in the reports, greyed, and is excluded from every total.
  /// </summary>
  public static bool Counts(CoverageEntryRow e) => e.Status == "ok" && !e.Stale;

  /// <summary>Whether the library's unit entry ran the line.</summary>
  public static bool IsUnit(LineFact f) => f.UnitCovered;

  /// <summary>Whether an example ran the line.</summary>
  public static bool IsIntegration(LineFact f) => f.IntegrationEntries > 0;

  /// <summary>Whether another test project ran the line.</summary>
  public static bool IsPeer(LineFact f) => f.PeerEntries > 0;

  /// <summary>Whether anything ran the line.</summary>
  public static bool IsCombined(LineFact f) => IsUnit(f) || IsIntegration(f) || IsPeer(f);

  /// <summary>Whether <paramref name="entry"/> ran the line (in any assembly).</summary>
  public static bool IsCoveredBy(LineFact f, string entry) => Entries(f.CoveredBy).Contains(entry);

  /// <summary>The entries that ran the line.</summary>
  public static string[] Entries(string coveredBy) =>
    coveredBy.Length == 0 ? [] : coveredBy.Split('|');

  /// <summary>Branches taken on the line by any entry (lower bound).</summary>
  public static int CombinedBranches(LineFact f) =>
    Math.Max(f.UnitBranchesCovered, Math.Max(f.IntegrationBranchesCovered, f.PeerBranchesCovered));

  /// <summary>Counts a set of coverable lines.</summary>
  public static CoverageCounts Count(IEnumerable<LineFact> facts)
  {
    var c = new CoverageCounts();
    foreach (var f in facts)
      c = c.Add(f);
    return c;
  }

  /// <summary>covered ÷ total × 100, one decimal; <c>null</c> when nothing is coverable.</summary>
  public static double? Percent(int covered, int total) =>
    total > 0 ? Math.Round(100.0 * covered / total, 1, MidpointRounding.AwayFromZero) : null;

  /// <summary>Whether covered ÷ total is below <paramref name="threshold"/> (a fraction); false with nothing coverable.</summary>
  public static bool Below(int covered, int total, double threshold) =>
    total > 0 && (double)covered / total < threshold;

  /// <summary>A percent for display: <c>90.0%</c>, or an em dash when it has no value.</summary>
  public static string Format(double? percent) =>
    percent is { } p ? p.ToString("0.0", CultureInfo.InvariantCulture) + "%" : "—";

  /// <summary><see cref="Format"/> of <see cref="Percent"/>.</summary>
  public static string Format(int covered, int total) => Format(Percent(covered, total));
}

/// <summary>Counts of one set of coverable lines.</summary>
public readonly record struct CoverageCounts(
  int Lines,
  int Unit,
  int Integration,
  int Peer,
  int Combined,
  int BranchesValid,
  int UnitBranches,
  int IntegrationBranches,
  int CombinedBranches,
  int GeneratedLines
)
{
  /// <summary>Adds one line.</summary>
  public CoverageCounts Add(LineFact f) =>
    new(
      Lines + 1,
      Unit + (CoverageDefinition.IsUnit(f) ? 1 : 0),
      Integration + (CoverageDefinition.IsIntegration(f) ? 1 : 0),
      Peer + (CoverageDefinition.IsPeer(f) ? 1 : 0),
      Combined + (CoverageDefinition.IsCombined(f) ? 1 : 0),
      BranchesValid + f.BranchesValid,
      UnitBranches + f.UnitBranchesCovered,
      IntegrationBranches + f.IntegrationBranchesCovered,
      CombinedBranches + CoverageDefinition.CombinedBranches(f),
      GeneratedLines + (f.CompilerGenerated ? 1 : 0)
    );

  /// <summary>Adds another set (disjoint lines).</summary>
  public CoverageCounts Add(CoverageCounts o) =>
    new(
      Lines + o.Lines,
      Unit + o.Unit,
      Integration + o.Integration,
      Peer + o.Peer,
      Combined + o.Combined,
      BranchesValid + o.BranchesValid,
      UnitBranches + o.UnitBranches,
      IntegrationBranches + o.IntegrationBranches,
      CombinedBranches + o.CombinedBranches,
      GeneratedLines + o.GeneratedLines
    );
}

/// <summary>The states a library, file or kind of coverage can be in.</summary>
public static class CoverageStates
{
  /// <summary>The coverage tool instrumented it: it has coverable lines and a percent.</summary>
  public const string Measured = "measured";

  /// <summary>No report instrumented it, so nothing is known: never shown as 0%.</summary>
  public const string Unmeasured = "unmeasured";

  /// <summary>A library with no C# source.</summary>
  public const string NoCode = "no-code";

  /// <summary>A file a settings <c>Sources/Exclude</c> pattern removes.</summary>
  public const string ExcludedByFile = "excluded-by-file";

  /// <summary>A file with no instrumented lines whose source declares an <c>Attributes/Exclude</c> attribute.</summary>
  public const string ExcludedByAttribute = "excluded-by-attribute";

  /// <summary>A file of a measured library that the coverage tool found nothing to instrument in (declarations only, auto-properties).</summary>
  public const string NoCoverableLines = "no-coverable-lines";

  /// <summary>
  /// The state of an inventory file: measured if it has coverable lines; else
  /// excluded by a source pattern; else unmeasured if its library was not measured;
  /// else excluded by an attribute its source declares; else it has nothing to cover.
  /// </summary>
  public static string OfFile(
    bool hasLines,
    string excludedByFile,
    string excludeAttributes,
    bool libraryMeasured
  ) =>
    hasLines ? Measured
    : excludedByFile.Length > 0 ? ExcludedByFile
    : !libraryMeasured ? Unmeasured
    : excludeAttributes.Length > 0 ? ExcludedByAttribute
    : NoCoverableLines;
}
