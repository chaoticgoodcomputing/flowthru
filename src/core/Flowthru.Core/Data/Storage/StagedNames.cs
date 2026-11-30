namespace Flowthru.Data.Storage;

/// <summary>
/// Names for the hidden, recognizable locations file storage writes to
/// before it swaps a write into place. A crash between the two leaves them
/// behind; the shared marker lets a later run find and remove them.
/// </summary>
internal static class StagedNames
{
  /// <summary>The marker every staging name carries.</summary>
  internal const string Marker = ".flowthru-staged-";

  /// <summary>Suffix of the directory a directory save moves replaced files into.</summary>
  internal const string ReplacedSuffix = ".replaced";

  /// <summary>A fresh hidden staging directory inside <paramref name="directory"/>.</summary>
  internal static string ForDirectory(string directory) =>
    Path.Combine(directory, $"{Marker}{Guid.NewGuid():N}");

  /// <summary>The search pattern matching every staging directory inside a directory.</summary>
  internal const string DirectoryPattern = Marker + "*";

  /// <summary>
  /// A fresh hidden staging file beside <paramref name="target"/>, in the same
  /// directory so promoting it is a rename: <c>.{name}.flowthru-staged-{guid}</c>.
  /// </summary>
  internal static string ForFile(string target) =>
    Path.Combine(DirectoryOf(target), $".{Path.GetFileName(target)}{Marker}{Guid.NewGuid():N}");

  /// <summary>The search pattern matching every staging file for <paramref name="target"/>.</summary>
  internal static string FilePattern(string target) => $".{Path.GetFileName(target)}{Marker}*";

  /// <summary>The directory <paramref name="target"/> lives in (the current one when it names none).</summary>
  internal static string DirectoryOf(string target) =>
    Path.GetDirectoryName(Path.GetFullPath(target)) ?? Directory.GetCurrentDirectory();

  /// <summary>
  /// Delete the staging files left beside <paramref name="target"/> by an
  /// earlier write that never promoted or discarded.
  /// </summary>
  internal static void RemoveFileLeftovers(string target)
  {
    var directory = DirectoryOf(target);
    if (!Directory.Exists(directory))
      return;
    foreach (var leftover in Directory.EnumerateFiles(directory, FilePattern(target)))
      File.Delete(leftover);
  }

  /// <summary>
  /// Delete the staging directories left inside <paramref name="directory"/>
  /// by an earlier directory save that never finished.
  /// </summary>
  internal static void RemoveDirectoryLeftovers(string directory)
  {
    if (!Directory.Exists(directory))
      return;
    foreach (var leftover in Directory.EnumerateDirectories(directory, DirectoryPattern))
      Directory.Delete(leftover, recursive: true);
  }
}
