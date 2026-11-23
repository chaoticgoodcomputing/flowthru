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
  /// This set with <paramref name="check"/> appended. Ids are unique per
  /// item, since reports and tests address checks by them.
  /// </summary>
  /// <exception cref="ArgumentException">
  /// Another check already has the id, or the check reuses a
  /// <see cref="BuiltinChecks"/> label or id, which every item already reports.
  /// </exception>
  internal ItemChecks<T> Add(ItemCheck<T> check)
  {
    ArgumentNullException.ThrowIfNull(check);
    if (
      BuiltinChecks.All.FirstOrDefault(b =>
        b == check.Label || CheckIds.FromLabel(b) == check.Id
      ) is { } builtin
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
  internal ItemReport Evaluate(string itemLabel, T value, out T evaluated)
  {
    ArgumentNullException.ThrowIfNull(value);
    evaluated = value;
    foreach (var check in _checks)
    {
      if (check.TrySnapshot(value, out var snapshot))
      {
        evaluated = snapshot;
        break;
      }
    }
    var subject = evaluated;
    return new ItemReport(itemLabel, _checks.Select(c => c.Evaluate(subject)).ToArray());
  }

  /// <inheritdoc/>
  public IEnumerator<ItemCheck<T>> GetEnumerator() =>
    ((IEnumerable<ItemCheck<T>>)_checks).GetEnumerator();

  IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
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
