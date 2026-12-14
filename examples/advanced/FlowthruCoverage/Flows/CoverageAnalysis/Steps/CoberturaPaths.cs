using System.Text.RegularExpressions;

namespace FlowthruCoverage.Flows.Coverage.Steps;

/// <summary>
/// How a Cobertura class filename becomes a repo-relative path, and how a
/// line's branch summary is read. Shared by the contract gate and the flatten
/// step so both resolve paths the same way.
/// </summary>
public static partial class CoberturaPaths
{
  /// <summary>
  /// The repo-relative path of <paramref name="filename"/>: the report's source
  /// directory (repo-relative, from the run manifest) joined with it, with
  /// <c>.</c> segments removed and <c>\</c> turned into <c>/</c>. Returns
  /// <c>null</c> for a URL, an absolute path, or a path that climbs out of the
  /// source directory: none of those name a file of the repository.
  /// </summary>
  public static string? RepoPath(string sourceDir, string filename)
  {
    if (filename.Length == 0 || filename.Contains("://", StringComparison.Ordinal))
      return null;
    var name = filename.Replace('\\', '/');
    if (name.StartsWith('/') || Path.IsPathRooted(name))
      return null;
    var segments = new List<string>();
    foreach (var part in (sourceDir.TrimEnd('/') + "/" + name).Split('/'))
    {
      if (part is "" or ".")
        continue;
      if (part == "..")
        return null;
      segments.Add(part);
    }
    return string.Join('/', segments);
  }

  /// <summary>
  /// Whether a report's absolute <c>&lt;source&gt;</c> is the manifest's
  /// repo-relative <paramref name="sourceDir"/> under some checkout.
  /// </summary>
  public static bool SourceMatches(string absoluteSource, string sourceDir) =>
    ("/" + absoluteSource.Replace('\\', '/').Trim('/') + "/").EndsWith(
      "/" + sourceDir.Trim('/') + "/",
      StringComparison.Ordinal
    );

  /// <summary>
  /// Branches taken and branches in total from the report's
  /// <c>condition-coverage</c> (<c>50% (1/2)</c>); (0, 0) without branches.
  /// </summary>
  public static (int Covered, int Valid) Branches(string conditionCoverage)
  {
    var m = ConditionPattern().Match(conditionCoverage);
    return m.Success ? (int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value)) : (0, 0);
  }

  [GeneratedRegex(@"\((\d+)/(\d+)\)")]
  private static partial Regex ConditionPattern();
}
