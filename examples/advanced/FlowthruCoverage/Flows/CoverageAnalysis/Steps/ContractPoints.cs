namespace FlowthruCoverage.Flows.Coverage.Steps;

/// <summary>
/// The coverage input contract's points, as the <c>Point</c> of a
/// <see cref="Data._02_Intermediate.Schemas.ContractFinding"/>. Each has one
/// check on the contract items, labelled with the rule in a sentence.
/// </summary>
/// <remarks>
/// Where each rule is enforced:
/// <list type="table">
///   <item><term>one commit</term><description>
///     <c>CoverageRun</c> "runs should measure one commit", <c>CoverageEntries</c>
///     "every entry should name its commit" (pre-flight); <see cref="SingleSha"/>
///     (every entry against the run record).</description></item>
///   <item><term>one build</term><description>
///     <c>CoverageRun</c> "runs should measure one build" (pre-flight);
///     <see cref="SameBuild"/> (instrumented lines per assembly, across reports).</description></item>
///   <item><term>complete set</term><description>
///     <c>CoverageRun</c> "library run should measure every library test project"
///     and "examples run should measure every example" (pre-flight);
///     <see cref="CompleteSet"/> (solution projects against entries and declared skips).</description></item>
///   <item><term>run status</term><description>
///     <c>CoverageRun</c> "… should have passed / finished / not be filtered",
///     <c>CoverageEntries</c> "every entry should have passed" (pre-flight);
///     <see cref="RunStatus"/> (every expected entry is present and ok).</description></item>
///   <item><term>paths</term><description>
///     <c>CoverageXmlFiles</c> "class filenames should not be urls" and "… should be
///     relative …" (pre-flight); <see cref="Paths"/> (every line resolves to a file
///     at the commit, within its length, owned by a library).</description></item>
///   <item><term>exclusions disclosed</term><description>
///     <c>CoverageRun</c> "exclusion settings should be disclosed" (pre-flight);
///     <see cref="Exclusions"/> (every run used the same settings).</description></item>
///   <item><term>collection sanity</term><description>
///     <c>CoverageEntries</c> "every report should have instrumented lines", "every
///     target with code should be hit", <c>CoverageXmlFiles</c> "each report should
///     have instrumented lines" (pre-flight); <see cref="Collection"/> and
///     <see cref="XmlReconciles"/> (the reports themselves agree with the manifest).</description></item>
/// </list>
/// </remarks>
public static class ContractPoints
{
  /// <summary>Every entry measured the run record's commit and came from a staged run.</summary>
  public const string SingleSha = "single-sha";

  /// <summary>Every test project in the solution has an entry or a declared skip; every entry is a solution project.</summary>
  public const string CompleteSet = "complete-set";

  /// <summary>Every project the run expected, and every example it selected, has an ok entry.</summary>
  public const string RunStatus = "run-status";

  /// <summary>The runsettings every run used are the disclosed ones.</summary>
  public const string Exclusions = "exclusions";

  /// <summary>A declared skip names a project that isn't in the solution, or one that was measured anyway.</summary>
  public const string StaleSkip = "stale-skip";

  /// <summary>Each report is the one the manifest describes: present, and its totals and assemblies match.</summary>
  public const string XmlReconciles = "xml-reconciles";

  /// <summary>Every covered line is in a file that exists at the commit, within its length, owned by a library.</summary>
  public const string Paths = "paths";

  /// <summary>Each assembly has the same instrumented (file, line) set in every report that contains it.</summary>
  public const string SameBuild = "same-build";

  /// <summary>Each report instruments something, and hits its target (or, for an example, anything).</summary>
  public const string Collection = "collection";

  /// <summary>Every point, for tests and for reports.</summary>
  public static readonly IReadOnlyList<string> All =
  [
    SingleSha,
    CompleteSet,
    RunStatus,
    Exclusions,
    StaleSkip,
    XmlReconciles,
    Paths,
    SameBuild,
    Collection,
  ];
}
