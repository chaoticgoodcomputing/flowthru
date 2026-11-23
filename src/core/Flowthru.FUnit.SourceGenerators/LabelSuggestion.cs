using System;
using System.Collections.Generic;

namespace Flowthru.FUnit.SourceGenerators;

/// <summary>
/// Finds the check label a mistyped one was probably meant to be. Mirrors
/// Core's runtime "did you mean …?" rule (<c>Flowthru.Data.Quality.LabelSuggestion</c>),
/// so the build and the test run suggest the same label.
/// </summary>
internal static class LabelSuggestion
{
  /// <summary>
  /// The candidate closest to <paramref name="label"/> by edit distance,
  /// ignoring case, or <c>null</c> when none is within a third of the
  /// label's length.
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
      var swap = previous;
      previous = current;
      current = swap;
    }
    return previous[b.Length];
  }
}
