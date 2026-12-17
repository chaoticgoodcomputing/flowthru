using Flowthru.Data.Schema;

namespace FlowthruCoverage.Catalogs._01_Raw.Schemas;

/// <summary>
/// One project of the repository (<c>projects.csv</c>), derived by
/// <c>scripts/stage-coverage.mjs</c> from <c>Flowthru.slnx</c> and the csproj
/// files of the staged tree. Example executables are found the way the
/// coverage runner finds them (every <c>OutputType=Exe</c> csproj under
/// <c>examples/</c>), so a few sit outside the solution.
/// </summary>
[FlowthruSchema]
public partial record ProjectManifestEntry
{
  /// <summary>Assembly name (the csproj's <c>AssemblyName</c>, or its file name).</summary>
  public required string AssemblyName { get; init; }

  /// <summary>
  /// Role of the project, from where the solution places it:
  /// <list type="bullet">
  ///   <item><c>Library</c>: <c>src/core|extensions|misc</c></item>
  ///   <item><c>LibraryTest</c>: <c>tests/core|extensions|misc</c></item>
  ///   <item><c>IntegrationTest</c>: <c>tests/integration</c></item>
  ///   <item><c>TestSupport</c>: <c>tests/helpers</c> (libraries tests use; never measured)</item>
  ///   <item><c>Example</c>: an example executable under <c>examples/</c></item>
  ///   <item><c>ExampleSupport</c>: a library an example uses</item>
  /// </list>
  /// </summary>
  public required string ProjectType { get; init; }

  /// <summary><c>Core</c>, <c>Extensions</c> or <c>Misc</c> for libraries and their tests; empty otherwise.</summary>
  public required string Subgroup { get; init; }

  /// <summary>Repo-relative path of the csproj.</summary>
  public required string Csproj { get; init; }

  /// <summary>Repo-relative directory of the project, with a trailing <c>/</c>.</summary>
  public required string ProjectDir { get; init; }

  /// <summary>Whether <c>Flowthru.slnx</c> lists it.</summary>
  public required bool InSolution { get; init; }

  /// <summary>Whether its directory holds any C# source.</summary>
  public required bool HasCode { get; init; }

  /// <summary>
  /// Whether it must be measured: every test project in the solution
  /// (<c>LibraryTest</c>, <c>IntegrationTest</c>) and every <c>Example</c>.
  /// </summary>
  public required bool CoverageExpected { get; init; }

  /// <summary>Whether a staged entry (fresh or stale) measures it.</summary>
  public required bool Measured { get; init; }

  /// <summary>
  /// Why no coverage run measures it, from <c>appsettings.json</c>
  /// (<c>Flowthru:Flows:Coverage:InputContract:DeclaredSkips</c>); empty when not skipped.
  /// </summary>
  public required string DeclaredSkip { get; init; }

  /// <summary>The staged record's <see cref="CoverageRunRecord.Mode"/>: <c>overlay</c> or <c>single-run</c>.</summary>
  public required string StagedMode { get; init; }

  /// <summary>
  /// In the overlay, why a project that must be measured has no data (no run
  /// measured it, or none passed); empty otherwise. The reports show it as
  /// <em>no data</em>, never as 0%.
  /// </summary>
  public required string NoDataReason { get; init; }

  /// <summary>
  /// For a library, how many distinct libraries of the solution depend on it,
  /// transitively, through ProjectReference (0 for any other project). Every
  /// library counts as a dependent, the umbrella <c>Flowthru</c> package
  /// included though it has no code. The heatmap orders libraries by it, most
  /// dependents first.
  /// </summary>
  public required int LibraryDependents { get; init; }
}
