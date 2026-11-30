using System.Collections;

namespace Flowthru.Data.Quality;

/// <summary>
/// The checks declared on one item, in declaration order. Immutable: adding a
/// check returns a new set. Carried by the item anchor through every chain
/// method (including <c>.Bind</c>) and onto the declared item.
/// </summary>
/// <typeparam name="T">The item's container type.</typeparam>
public sealed class ItemChecks<T> : IReadOnlyList<ItemCheck<T>>
{
  private readonly ItemCheck<T>[] _checks;

  private ItemChecks(ItemCheck<T>[] checks)
  {
    _checks = checks;
  }

  /// <summary>No checks.</summary>
  public static ItemChecks<T> Empty { get; } = new([]);

  /// <inheritdoc/>
  public int Count => _checks.Length;

  /// <inheritdoc/>
  public ItemCheck<T> this[int index] => _checks[index];

  /// <summary>
  /// This set with <paramref name="check"/> appended. Ids and labels are
  /// unique per item, since reports and tests address checks by both.
  /// </summary>
  /// <exception cref="ArgumentException">
  /// Another check already has the id or the label, or the check reuses a
  /// <see cref="BuiltinChecks"/> label or id, which every item already reports.
  /// </exception>
  internal ItemChecks<T> Add(ItemCheck<T> check)
  {
    ArgumentNullException.ThrowIfNull(check);
    if (
      BuiltinChecks.All.FirstOrDefault(b =>
        b == check.Label || CheckIds.FromLabel(b) == check.Id
      ) is
      { } builtin
    )
    {
      throw new ArgumentException(
        $"Check \"{check.Label}\" (id '{check.Id}') reuses the built-in check \"{builtin}\", "
          + "which every item already reports. Reword the label, or pin a different id with id:.",
        nameof(check)
      );
    }
    if (_checks.FirstOrDefault(c => c.Id == check.Id) is { } clash)
    {
      throw new ArgumentException(
        $"Check \"{check.Label}\" has id '{check.Id}', which check \"{clash.Label}\" "
          + "already uses on this item. Reword one label, or pin a different id with id:.",
        nameof(check)
      );
    }
    if (_checks.FirstOrDefault(c => c.Label == check.Label) is { } sameLabel)
    {
      throw new ArgumentException(
        $"Check \"{check.Label}\" (id '{check.Id}') has the same label as the check with id "
          + $"'{sameLabel.Id}' on this item; reports and item tests address checks by label "
          + "too, so the second could never be reached. Reword one label.",
        nameof(check)
      );
    }
    return new ItemChecks<T>([.. _checks, check]);
  }

  /// <summary>
  /// Evaluate every check against <paramref name="value"/>. Row items are
  /// materialized once into a read-only snapshot that every check reads, so
  /// a condition can't change what a later check sees.
  /// </summary>
  /// <param name="itemLabel">The item's catalog label, for the report.</param>
  /// <param name="value">The item's value.</param>
  public ItemReport Evaluate(string itemLabel, T value) => Evaluate(itemLabel, value, out _);

  /// <summary>
  /// <see cref="Evaluate(string, T)"/>, also returning the snapshot the
  /// checks read (or <paramref name="value"/> when no check needed one), so a
  /// caller about to write the value can write exactly what was checked.
  /// </summary>
  internal ItemReport Evaluate(string itemLabel, T value, out T evaluated) =>
    Evaluate(itemLabel, value, _ => true, out evaluated);

  /// <summary>
  /// Evaluate the checks <paramref name="include"/> selects (in declaration
  /// order) against <paramref name="value"/>. Row and dataset checks are fed
  /// from one pass over a read-only snapshot of the rows; the snapshot is
  /// returned as <paramref name="evaluated"/> so a caller writes exactly what
  /// was checked. With nothing selected, nothing is enumerated. With
  /// <paramref name="sampleRows"/>, only the first rows are judged (pre-flight's
  /// sample tier). A <c>null</c> value is one a single-value check's condition
  /// judges; to row and dataset checks it has no rows.
  /// </summary>
  internal ItemReport Evaluate(
    string itemLabel,
    T value,
    Func<ItemCheck<T>, bool> include,
    out T evaluated,
    int? sampleRows = null
  )
  {
    ArgumentNullException.ThrowIfNull(include);
    evaluated = value;
    var selected = _checks.Where(include).ToArray();
    var runs = selected.Select(c => c.BeginRows()).ToArray();
    if (value is not null && runs.Any(r => r is not null))
    {
      // A sample is judged straight off the value (a lazy load reads only
      // the sampled rows); nothing is written from it, so no snapshot.
      if (sampleRows is null)
      {
        foreach (var check in selected)
        {
          if (check.TrySnapshot(value, out var snapshot))
          {
            evaluated = snapshot;
            break;
          }
        }
      }
      var active = runs.OfType<RowRun>().ToArray();
      var remaining = sampleRows ?? int.MaxValue;
      foreach (var row in (IEnumerable)evaluated!)
      {
        if (remaining-- <= 0)
          break;
        foreach (var run in active)
          run.Add(row);
      }
    }
    var subject = evaluated;
    return new ItemReport(
      itemLabel,
      selected.Select((c, i) => runs[i]?.Settle() ?? c.Evaluate(subject)).ToArray()
    );
  }

  /// <summary>
  /// Start judging a stream of rows against the checks <paramref name="include"/>
  /// selects: row checks judge each row as it arrives, dataset metrics settle
  /// when <see cref="CheckStream.Settle"/> is called at the end of the stream.
  /// A selected check that needs the whole value is reported Skipped.
  /// </summary>
  internal CheckStream BeginStream(string itemLabel, Func<ItemCheck<T>, bool> include)
  {
    ArgumentNullException.ThrowIfNull(include);
    var selected = _checks.Where(include).ToArray();
    return new CheckStream(
      itemLabel,
      selected
        .Select(c => new CheckResult(
          c.Id,
          c.Label,
          c.Severity,
          CheckOutcome.Skipped,
          "it needs the whole value, so it can't run on a stream",
          c.ConditionSource,
          []
        ))
        .ToArray(),
      selected.Select(c => c.BeginRows()).ToArray()
    );
  }

  /// <inheritdoc/>
  public IEnumerator<ItemCheck<T>> GetEnumerator() =>
    ((IEnumerable<ItemCheck<T>>)_checks).GetEnumerator();

  IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

/// <summary>
/// An item's checks judging a stream of rows (ADR 0013's streaming mode):
/// rows are added as they arrive, and the report settles at end of stream.
/// </summary>
internal sealed class CheckStream
{
  private readonly string _itemLabel;
  private readonly CheckResult[] _skipped;
  private readonly RowRun?[] _runs;
  private readonly RowRun[] _active;

  /// <param name="itemLabel">The item's label, for the report.</param>
  /// <param name="whenSkipped">
  /// Each selected check's result if it can't run on a stream; used only for
  /// checks with no <see cref="RowRun"/>.
  /// </param>
  /// <param name="runs">Each selected check's run, or <c>null</c>.</param>
  internal CheckStream(string itemLabel, CheckResult[] whenSkipped, RowRun?[] runs)
  {
    _itemLabel = itemLabel;
    _skipped = whenSkipped;
    _runs = runs;
    _active = runs.OfType<RowRun>().ToArray();
  }

  /// <summary><c>true</c> when some check is selected.</summary>
  public bool HasChecks => _runs.Length > 0;

  /// <summary><c>true</c> when every selected check can judge a stream (none needs the whole value).</summary>
  public bool StreamsEvery => _active.Length == _runs.Length;

  /// <summary>Feed one row to every row-reading check.</summary>
  public void Add(object? row)
  {
    foreach (var run in _active)
      run.Add(row);
  }

  /// <summary>
  /// The first <see cref="CheckSeverity.Error"/> row check a row has already
  /// failed, so the stream can stop before writing more.
  /// </summary>
  public CheckResult? FailingError
  {
    get
    {
      for (var i = 0; i < _runs.Length; i++)
      {
        if (_runs[i] is { Failing: true } run && _skipped[i].Severity == CheckSeverity.Error)
          return run.Settle();
      }
      return null;
    }
  }

  /// <summary>The label of the item the stream is being checked for.</summary>
  public string ItemLabel => _itemLabel;

  /// <summary>Every selected check's result over the rows added so far.</summary>
  public ItemReport Settle() =>
    new(_itemLabel, _runs.Select((run, i) => run?.Settle() ?? _skipped[i]).ToArray());
}

/// <summary>Typed evaluation of an item's checks.</summary>
public static class ItemChecksExtensions
{
  /// <summary>
  /// Evaluate a row item's checks against <paramref name="rows"/>, with
  /// offenders typed as rows.
  /// </summary>
  public static ItemReport<TRow> EvaluateRows<TRow>(
    this ItemChecks<IEnumerable<TRow>> checks,
    string itemLabel,
    IEnumerable<TRow> rows
  )
  {
    ArgumentNullException.ThrowIfNull(checks);
    return new ItemReport<TRow>(checks.Evaluate(itemLabel, rows));
  }

  /// <summary>
  /// Evaluate a single-value item's checks against <paramref name="value"/>,
  /// with the offender typed as the value.
  /// </summary>
  public static ItemReport<T> EvaluateValue<T>(this ItemChecks<T> checks, string itemLabel, T value)
  {
    ArgumentNullException.ThrowIfNull(checks);
    return new ItemReport<T>(checks.Evaluate(itemLabel, value));
  }
}
