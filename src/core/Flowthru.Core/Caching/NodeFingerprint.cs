using Flowthru.Data.Quality;
using Flowthru.Data.Schema;

namespace Flowthru.Caching;

/// <summary>
/// A single entry in a <see cref="CacheManifest"/>: the fingerprint
/// recorded for a step or item label the last time it was successfully
/// produced (steps) or read at fingerprint time (items).
/// </summary>
/// <param name="Value">
/// Opaque hash string. The framework treats this as a black-box
/// identifier — composite hashes for steps, leaf fingerprints for items,
/// both pass through the same field.
/// </param>
/// <param name="RecordedAt">
/// Wall-clock time the entry was recorded. Used to resolve concurrent
/// writes via last-write-wins merge: when two processes touch the same
/// label, the entry with the greater <see cref="RecordedAt"/> survives.
/// </param>
public sealed record NodeFingerprint(string Value, DateTimeOffset RecordedAt)
  : IStructuredSerializable
{
  // The JSON binding builds this record without running its initializers
  // (SchemaActivator), so a key missing from a stored manifest leaves the
  // field null; the getters read that as empty.
  private readonly IReadOnlyDictionary<string, CheckCacheEntry>? _checks;
  private readonly IReadOnlyDictionary<string, ObservationCacheEntry>? _observations;

  /// <summary>
  /// An item's recorded check outcomes, by check id (ADR 0014). Empty for
  /// steps. Merged per check id, last write wins, independently of
  /// <see cref="Value"/>.
  /// </summary>
  public IReadOnlyDictionary<string, CheckCacheEntry> Checks
  {
    get => _checks ?? CacheCollections.NoChecks;
    init => _checks = value;
  }

  /// <summary>
  /// An item's recorded observation values, by observation id (ADR 0017),
  /// stored next to <see cref="Checks"/> and merged the same way.
  /// </summary>
  public IReadOnlyDictionary<string, ObservationCacheEntry> Observations
  {
    get => _observations ?? CacheCollections.NoObservations;
    init => _observations = value;
  }

  /// <summary>
  /// Set when the item's stored data failed an <c>AfterWrite</c> check that
  /// couldn't be withheld (ADR 0013): readers refuse the item until a step
  /// rewrites it and its checks pass. <c>null</c> when the item is valid.
  /// </summary>
  public InvalidItemMark? Invalid { get; init; }

  /// <summary>Equal when every field is, comparing <see cref="Checks"/> by content.</summary>
  public bool Equals(NodeFingerprint? other) =>
    other is not null
    && Value == other.Value
    && RecordedAt == other.RecordedAt
    && Invalid == other.Invalid
    && Checks.Count == other.Checks.Count
    && Checks.All(c => other.Checks.TryGetValue(c.Key, out var o) && c.Value == o)
    && Observations.Count == other.Observations.Count
    && Observations.All(c => other.Observations.TryGetValue(c.Key, out var o) && c.Value == o);

  /// <inheritdoc/>
  public override int GetHashCode() => HashCode.Combine(Value, RecordedAt, Checks.Count, Invalid);
}

/// <summary>
/// One check's cached outcome (ADR 0014). Valid only for the exact
/// (<paramref name="DefinitionHash"/>, <paramref name="ItemFingerprint"/>)
/// pair it was recorded against, and only within the check's <c>ttl:</c>.
/// </summary>
/// <param name="DefinitionHash">
/// The check's <see cref="ItemCheck{T}.DefinitionHash"/> when it ran: its
/// label plus its condition's source text.
/// </param>
/// <param name="ItemFingerprint">
/// The item's storage fingerprint the outcome was judged against;
/// <c>null</c> for a resource check, which has none.
/// </param>
/// <param name="Outcome">Passed or Failed. Only passes are ever reused.</param>
/// <param name="RecordedAt">When the check ran; its <c>ttl:</c> counts from here.</param>
public sealed record CheckCacheEntry(
  string DefinitionHash,
  string? ItemFingerprint,
  CheckOutcome Outcome,
  DateTimeOffset RecordedAt
) : IStructuredSerializable;

/// <summary>
/// One observation's cached value (ADR 0017). Reused only for the exact
/// (<paramref name="DefinitionHash"/>, <paramref name="ItemFingerprint"/>)
/// pair it was recorded against.
/// </summary>
/// <param name="DefinitionHash">The observation's label plus its metric's source text, hashed.</param>
/// <param name="ItemFingerprint">The item's storage fingerprint the value was computed from.</param>
/// <param name="Value">The value as JSON.</param>
/// <param name="RecordedAt">When the value was computed.</param>
public sealed record ObservationCacheEntry(
  string DefinitionHash,
  string ItemFingerprint,
  string Value,
  DateTimeOffset RecordedAt
) : IStructuredSerializable;

/// <summary>
/// Why an item is invalid: the <c>AfterWrite</c> check its stored data failed.
/// </summary>
/// <param name="CheckId">The failed check's id.</param>
/// <param name="CheckLabel">The failed check's label.</param>
/// <param name="Detail">What the check found.</param>
/// <param name="RecordedAt">When the item was marked invalid.</param>
public sealed record InvalidItemMark(
  string CheckId,
  string CheckLabel,
  string Detail,
  DateTimeOffset RecordedAt
) : IStructuredSerializable;
