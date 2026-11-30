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
}
