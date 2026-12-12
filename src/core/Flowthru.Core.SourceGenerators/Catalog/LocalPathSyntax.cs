using System.Text.RegularExpressions;

namespace Flowthru.Core.SourceGenerators.Catalog;

/// <summary>
/// What the analyzers and generators can tell about a local path written in
/// code, without the file system: whether it's absolute on some platform.
/// </summary>
internal static class LocalPathSyntax
{
  private static readonly Regex Drive = new(@"^[A-Za-z]:[\\/]", RegexOptions.CultureInvariant);

  private static readonly Regex Scheme =
    new(@"^[A-Za-z][A-Za-z0-9+.-]+://", RegexOptions.CultureInvariant);

  /// <summary>
  /// <c>true</c> for a rooted path (<c>/srv/a.csv</c>, <c>\\share\a.csv</c>,
  /// <c>C:\a.csv</c>) or a URI (<c>file://…</c>, <c>s3://…</c>, which isn't a
  /// relative path either).
  /// </summary>
  public static bool IsAbsoluteOrUri(string path) =>
    path.Length > 0
    && (path[0] == '/' || path[0] == '\\' || Drive.IsMatch(path) || Scheme.IsMatch(path));
}
