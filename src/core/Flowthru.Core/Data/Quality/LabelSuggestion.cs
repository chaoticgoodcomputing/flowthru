using System;
using System.Collections.Generic;

namespace Flowthru.Data.Quality;

/// <summary>
/// Finds the check label a mistyped one was probably meant to be, for
/// "did you mean …?" messages.
/// </summary>
/// <remarks>
/// Also compiled into <c>Flowthru.FUnit.SourceGenerators</c> (a linked file),
/// so the build and the test run suggest the same label. Keep it to
/// netstandard2.0 APIs.
/// </remarks>
internal static class LabelSuggestion
{
  /// <summary>
  /// The candidate closest to <paramref name="label"/> by edit distance,
  /// ignoring case, or <c>null</c> when none is close: a suggestion must be
  /// within a third of the label's length, so an unrelated label suggests
  /// nothing.
  /// </summary>
  internal static string? Closest(string label, IEnumerable<string> candidates)
  {
    var threshold = Math.Max(2, label.Length / 3);
    string? best = null;
    var bestDistance = int.MaxValue;
    foreach (var candidate in candidates)
    {
      var distance = Distance(label.ToLowerInvariant(), candidate.ToLowerInvariant());
      if (distance < bestDistance)
      {
        best = candidate;
        bestDistance = distance;
      }
    }
    return bestDistance <= threshold ? best : null;
  }

  // Levenshtein distance, two rows at a time.
  private static int Distance(string a, string b)
  {
    var previous = new int[b.Length + 1];
    var current = new int[b.Length + 1];
    for (var j = 0; j <= b.Length; j++)
      previous[j] = j;
    for (var i = 1; i <= a.Length; i++)
    {
      current[0] = i;
      for (var j = 1; j <= b.Length; j++)
      {
        var substitution = previous[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1);
        current[j] = Math.Min(Math.Min(previous[j] + 1, current[j - 1] + 1), substitution);
      }
      (previous, current) = (current, previous);
    }
    return previous[b.Length];
  }
}
