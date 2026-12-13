using Flowthru.Data.Schema;

namespace FlowthruCoverage.Data._01_Raw.Schemas;

/// <summary>
/// One <c>.cs</c> file under <c>src/</c> at the measured commit
/// (<c>src_inventory.csv</c>), with the Library project that owns it.
/// </summary>
/// <remarks>
/// <para>
/// The coverage contract resolves every covered line against this list: the
/// file must exist at the commit and the line must be within it. Line
/// attribution keys on <see cref="AssemblyName"/> (the file's owner), not on the
/// assembly coverlet found it in, so a file compiled into several assemblies
/// (linked sources) is one file.
/// </para>
/// <para>
/// <strong>Denominator caveat:</strong> <see cref="TotalLines"/> counts every
/// line, blank and comment lines included, not coverlet's instrumentable lines.
/// The report's fallback for a library with no coverage at all uses it.
/// </para>
/// </remarks>
[FlowthruSchema]
public partial record SrcInventoryEntry
{
  /// <summary>The Library project that owns the file (longest project directory prefix); empty if none does.</summary>
  public required string AssemblyName { get; init; }

  /// <summary>Path relative to the owning project's directory, using <c>/</c>.</summary>
  public required string RelativePath { get; init; }

  /// <summary>Lines in the file, as an editor numbers them.</summary>
  public required int TotalLines { get; init; }

  /// <summary>Repo-relative path: the identity every coverage row is keyed by.</summary>
  public required string RepoPath { get; init; }

  /// <summary>The runsettings <c>ExcludeByFile</c> glob that excludes the file from coverage, or empty.</summary>
  public required string ExcludedByFile { get; init; }
}
