using Flowthru.Caching;
using Flowthru.Data.Quality;

namespace Flowthru.State;

/// <summary>
/// The invalid-item marks one operation works with: loaded from the recorded
/// metadata of the catalogs it uses, changed as steps write and checks fail,
/// and saved back to the recorded metadata. Readers refuse a marked item.
/// </summary>
/// <remarks>
/// <para>
/// <strong>Durable, not cache.</strong> A mark condemns data still in the
/// store, and no run can rebuild one, so the ledger is built from recorded
/// metadata alone and never from the cache manifest. A cache manifest that is
/// missing, older, newer or unreadable changes nothing here: the marks are
/// still honored and this operation's marks are still recorded.
/// </para>
/// <para>
/// <strong>Only a rewrite clears a mark.</strong> A step's write replaces its
/// item's mark with that write's results (<see cref="MarkInvalid(string, IReadOnlyDictionary{string, MarkedFailure})"/>,
/// or <see cref="ClearInvalid"/> when they pass); <c>flowthru check</c> adds
/// the failures it finds (<see cref="AddToMark(string, IReadOnlyDictionary{string, MarkedFailure})"/>)
/// and never removes one.
/// </para>
/// <para>
/// <strong>Thread safety.</strong> Steps run in parallel, so every member
/// locks.
/// </para>
/// </remarks>
internal sealed class MarkLedger
{
  private readonly object _gate = new();
  private readonly TimeProvider _clock;
  private readonly Dictionary<string, InvalidItemMark> _marks;
  private readonly Dictionary<string, InvalidityChange> _changes = new(StringComparer.Ordinal);

  /// <summary>A ledger starting from <paramref name="marks"/>, by item label.</summary>
  /// <param name="marks">The marks the recorded metadata holds; <c>null</c> for none.</param>
  /// <param name="clock">What marks are stamped with; the system clock by default.</param>
  public MarkLedger(
    IReadOnlyDictionary<string, InvalidItemMark>? marks = null,
    TimeProvider? clock = null
  )
  {
    _marks = marks is null
      ? new Dictionary<string, InvalidItemMark>(StringComparer.Ordinal)
      : new Dictionary<string, InvalidItemMark>(marks, StringComparer.Ordinal);
    _clock = clock ?? TimeProvider.System;
  }

  /// <summary>The current time on this ledger's clock, for entries built outside it.</summary>
  public DateTimeOffset Now => _clock.GetUtcNow();

  /// <summary>Why <paramref name="itemLabel"/> is invalid; <c>null</c> when it's valid.</summary>
  public InvalidItemMark? InvalidMark(string itemLabel)
  {
    lock (_gate)
    {
      return _marks.TryGetValue(itemLabel, out var mark) ? mark : null;
    }
  }

  /// <summary>
  /// Replace the mark of <paramref name="itemLabel"/> with
  /// <paramref name="failures"/>: a step rewrote it, and these are the checks
  /// the stored data failed.
  /// </summary>
  /// <exception cref="ArgumentException"><paramref name="failures"/> is empty.</exception>
  public void MarkInvalid(string itemLabel, IReadOnlyDictionary<string, MarkedFailure> failures)
  {
    ArgumentNullException.ThrowIfNull(failures);
    if (failures.Count == 0)
      throw new ArgumentException(
        "A mark records at least one failed check; a rewrite that passes clears it instead.",
        nameof(failures)
      );
    var now = Now;
    var mark = new InvalidItemMark(
      new Dictionary<string, MarkedFailure>(failures, StringComparer.Ordinal),
      now
    );
    lock (_gate)
    {
      _marks[itemLabel] = mark;
      _changes[itemLabel] = new InvalidityChange(mark, now);
    }
  }

  /// <summary>
  /// Add <paramref name="failures"/> to the mark of <paramref name="itemLabel"/>,
  /// marking it invalid if it isn't: checks failed on its stored data outside
  /// a write. Each replaces the entry its check had; no entry is removed.
  /// </summary>
  /// <param name="itemLabel">The item's label.</param>
  /// <param name="failures">Each failed check, by check id; nothing changes when empty.</param>
  public void AddToMark(string itemLabel, IReadOnlyDictionary<string, MarkedFailure> failures)
  {
    ArgumentNullException.ThrowIfNull(failures);
    if (failures.Count == 0)
      return;
    var now = Now;
    lock (_gate)
    {
      var merged = _marks.TryGetValue(itemLabel, out var prior)
        ? new Dictionary<string, MarkedFailure>(prior.Failures, StringComparer.Ordinal)
        : new Dictionary<string, MarkedFailure>(StringComparer.Ordinal);
      foreach (var (checkId, failure) in failures)
        merged[checkId] = failure;
      var mark = new InvalidItemMark(merged, now);
      _marks[itemLabel] = mark;
      _changes[itemLabel] = new InvalidityChange(mark, now);
    }
  }

  /// <summary>
  /// <see cref="MarkInvalid(string, IReadOnlyDictionary{string, MarkedFailure})"/>
  /// with the failed Error checks of <paramref name="report"/>, judged at
  /// <paramref name="timing"/> on data with <paramref name="itemFingerprint"/>.
  /// </summary>
  public void MarkInvalid(
    string itemLabel,
    ItemReport report,
    CheckAt timing,
    string? itemFingerprint
  ) => MarkInvalid(itemLabel, InvalidItemMark.FailuresOf(report, timing, itemFingerprint, Now));

  /// <summary>
  /// <see cref="AddToMark(string, IReadOnlyDictionary{string, MarkedFailure})"/>
  /// with the failed Error checks of <paramref name="report"/>, judged at
  /// <paramref name="timing"/> on data with <paramref name="itemFingerprint"/>.
  /// </summary>
  public void AddToMark(
    string itemLabel,
    ItemReport report,
    CheckAt timing,
    string? itemFingerprint
  ) => AddToMark(itemLabel, InvalidItemMark.FailuresOf(report, timing, itemFingerprint, Now));

  /// <summary>
  /// Clear the mark of <paramref name="itemLabel"/>: a step rewrote it and its
  /// checks passed. Nothing else clears a mark. A no-op on an unmarked item.
  /// </summary>
  public void ClearInvalid(string itemLabel)
  {
    lock (_gate)
    {
      if (!_marks.Remove(itemLabel))
        return;
      _changes[itemLabel] = new InvalidityChange(null, Now);
    }
  }

  /// <summary>
  /// Each mark this ledger set or cleared, by item label, for the recorded
  /// metadata (<see cref="RecordedMetadataStore.SaveAsync"/>).
  /// </summary>
  public IReadOnlyDictionary<string, InvalidityChange> InvalidityChanges()
  {
    lock (_gate)
    {
      return new Dictionary<string, InvalidityChange>(_changes, StringComparer.Ordinal);
    }
  }
}
