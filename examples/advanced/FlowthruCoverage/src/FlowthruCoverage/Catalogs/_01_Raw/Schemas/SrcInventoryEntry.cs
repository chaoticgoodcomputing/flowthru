using Flowthru.Data.Schema;

namespace FlowthruCoverage.Catalogs._01_Raw.Schemas;

/// <summary>
/// One <c>.cs</c> file under <c>src/</c> in the staged tree
/// (<c>src_inventory.csv</c>), with the Library project that owns it and the
/// highest line any staged (fresh) report instruments in it.
/// </summary>
/// <remarks>
/// <para>
/// The coverage contract's path rules are checks on this item: staging joins
/// every report's files onto it, so a reported file must be a row here that
/// exists in the staged tree (<see cref="InSource"/>), is owned by a library, and is
/// at least <see cref="ReportedMaxLine"/> lines long. A reported path that is
/// not a source file gets a row of its own with <see cref="InSource"/> false.
/// Line attribution keys on <see cref="AssemblyName"/> (the file's owner), not
/// on the assembly a report found it in, so a file compiled into several
/// assemblies (linked sources) is one file.
/// </para>
/// <para>
/// <strong>Not a denominator:</strong> <see cref="TotalLines"/> counts every
/// line, blank and comment lines included, not the instrumentable lines.
/// The reports use it only to size the tile of a file no report measured, and
/// never compute a percentage from it.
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

  /// <summary>The settings' <c>Sources/Exclude</c> pattern that excludes the file from coverage, or empty.</summary>
  public required string ExcludedByFile { get; init; }

  /// <summary>
  /// The settings' <c>Attributes/Exclude</c> attributes the file's source
  /// applies, with how often (<c>ExcludeFromCodeCoverage:2;Obsolete:1</c>), found
  /// by a text match on <c>[Name</c> / <c>[NameAttribute</c>; empty if none. The
  /// collector drops the members they mark, so a file of a measured library with
  /// no instrumented lines and an entry here is reported as excluded, not uncovered.
  /// </summary>
  public required string ExcludeAttributes { get; init; }

  /// <summary>Whether the path is a <c>.cs</c> file under <c>src/</c> in the staged tree; false only for a reported path that is not.</summary>
  public required bool InSource { get; init; }

  /// <summary>The highest line number any staged report instruments in the file; 0 when no report names it.</summary>
  public required int ReportedMaxLine { get; init; }
}
