using System.Text.RegularExpressions;

namespace Flowthru.Step.Python.Internal;

/// <summary>Python distribution names as the packaging tools compare them.</summary>
/// <remarks>
/// Shared with the source-generator project (netstandard2.0), so it uses a
/// plain <see cref="Regex"/> rather than a generated one.
/// </remarks>
internal static class PythonPackageNames
{
  private static readonly Regex Separators = new("[-_.]+", RegexOptions.CultureInvariant);

  /// <summary>
  /// <paramref name="name"/> normalized per PEP 503: runs of <c>-</c>,
  /// <c>_</c> and <c>.</c> become one <c>-</c>, lower-cased. So
  /// <c>typing_extensions</c>, <c>Typing-Extensions</c> and
  /// <c>typing.extensions</c> name one distribution.
  /// </summary>
  internal static string Normalize(string name) =>
    Separators.Replace(name.Trim(), "-").ToLowerInvariant();
}
