using System.Text.RegularExpressions;

namespace Flowthru.Step.Python.Internal;

/// <summary>Python distribution names as the packaging tools compare them.</summary>
internal static partial class PythonPackageNames
{
  /// <summary>
  /// <paramref name="name"/> normalized per PEP 503: runs of <c>-</c>,
  /// <c>_</c> and <c>.</c> become one <c>-</c>, lower-cased. So
  /// <c>typing_extensions</c>, <c>Typing-Extensions</c> and
  /// <c>typing.extensions</c> name one distribution.
  /// </summary>
  internal static string Normalize(string name) =>
    Separators().Replace(name.Trim(), "-").ToLowerInvariant();

  [GeneratedRegex("[-_.]+")]
  private static partial Regex Separators();
}
