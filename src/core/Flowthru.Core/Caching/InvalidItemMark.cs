using Flowthru.Data.Quality;
using Flowthru.Data.Schema;

namespace Flowthru.Caching;

/// <summary>
/// Why an item is invalid: every <see cref="CheckSeverity.Error"/> check its
/// stored data failed, by check id, like a test suite's failures. Readers
/// refuse a marked item, and only a step rewriting it clears the mark.
/// </summary>
/// <remarks>
/// <para>
/// <strong>How it changes.</strong> A step's write replaces the mark with
/// that write's results: its failed <c>AfterWrite</c> checks, or no mark at
/// all when they pass. <c>flowthru check</c> adds the failures it finds on an
/// item a step writes, each replacing the entry its check had; it never
/// removes an entry, since data that failed a check is no better than
/// missing data, and missing data only comes back with a rewrite.
/// </para>
/// <para>
/// <strong>Re-validation.</strong> Each entry keeps the check's
/// <see cref="MarkedFailure.DefinitionHash"/> and the
/// <see cref="MarkedFailure.ItemFingerprint"/> of the data it judged: enough
/// for a later, explicit re-validation to re-judge an entry whose check has
/// since changed against the same stored data, and to drop it if the changed
/// check passes. Flowthru doesn't do that yet.
/// </para>
/// </remarks>
/// <param name="Failures">Each failed check, by check id. Never empty.</param>
/// <param name="RecordedAt">When the mark last changed.</param>
public sealed record InvalidItemMark(
  IReadOnlyDictionary<string, MarkedFailure> Failures,
  DateTimeOffset RecordedAt
) : IStructuredSerializable
{
  /// <summary>
  /// The entry readers name when they refuse the item: the earliest
  /// recorded, then the first by check id.
  /// </summary>
  public KeyValuePair<string, MarkedFailure> Earliest() =>
    Failures.OrderBy(f => f.Value.RecordedAt).ThenBy(f => f.Key, StringComparer.Ordinal).First();

  /// <summary>
  /// Each failed check's label and what it found, in check-id order:
  /// <c>'ids should be unique' (2 duplicates); …</c>.
  /// </summary>
  public string Describe() =>
    string.Join(
      "; ",
      Failures
        .OrderBy(f => f.Key, StringComparer.Ordinal)
        .Select(f => $"'{f.Value.CheckLabel}' ({f.Value.Detail})")
    );

  /// <summary>
  /// The failed <see cref="CheckSeverity.Error"/> checks of
  /// <paramref name="report"/> as mark entries, by check id.
  /// </summary>
  /// <param name="report">The checks' results.</param>
  /// <param name="timing">When the checks ran.</param>
  /// <param name="itemFingerprint">The fingerprint of the data they judged; <c>null</c> when the item has none.</param>
  /// <param name="at">When they ran.</param>
  internal static IReadOnlyDictionary<string, MarkedFailure> FailuresOf(
    ItemReport report,
    CheckAt timing,
    string? itemFingerprint,
    DateTimeOffset at
  )
  {
    var failures = new Dictionary<string, MarkedFailure>(StringComparer.Ordinal);
    foreach (var error in report.Errors)
    {
      failures[error.Id] = new MarkedFailure(
        error.Label,
        CheckIds.DefinitionHash(error.Label, error.ConditionSource),
        itemFingerprint,
        timing,
        error.Detail ?? "",
        at
      );
    }
    return failures;
  }
}

/// <summary>
/// One failed check in an <see cref="InvalidItemMark"/>, keyed there by the
/// check's id.
/// </summary>
/// <param name="CheckLabel">The check's label.</param>
/// <param name="DefinitionHash">
/// The check's definition when it failed: its label plus its condition's
/// source text, hashed. Empty when the entry didn't come from a check
/// definition: a discarded staging item, or a mark recorded before
/// definitions were kept.
/// </param>
/// <param name="ItemFingerprint">
/// The fingerprint of the stored data the check judged; <c>null</c> when the
/// item has none.
/// </param>
/// <param name="Timing">When the check ran: <c>AfterWrite</c> or <c>OnDemand</c>.</param>
/// <param name="Detail">What the check found.</param>
/// <param name="RecordedAt">When the check failed.</param>
public sealed record MarkedFailure(
  string CheckLabel,
  string DefinitionHash,
  string? ItemFingerprint,
  CheckAt Timing,
  string Detail,
  DateTimeOffset RecordedAt
) : IStructuredSerializable;
