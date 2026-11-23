using System.Collections;

namespace Flowthru.Step.Testing;

/// <summary>
/// Sample rows to build on, from <see cref="SampleBuilder.FromFixture{TRow}"/>.
/// Immutable: <see cref="Append"/> and <c>Change</c> return new rows, and
/// changes are made with <c>with</c>, since schemas are immutable records.
/// </summary>
/// <example>
/// <code>
/// var rows = Samples.FromFixture&lt;CompanySchema&gt;(new JsonFixtureAttribute("Fixtures/companies_typical.json"))
///   .Append(new CompanySchema { Id = "C9", … })
///   .Change(c =&gt; c.Id == "3888", c =&gt; c with { CompanyRating = "120%" });
/// </code>
/// </example>
/// <typeparam name="T">The row type.</typeparam>
public sealed class SampleRows<T> : IReadOnlyList<T>
{
  private readonly T[] _rows;

  /// <summary>Wrap <paramref name="rows"/>.</summary>
  public SampleRows(IEnumerable<T> rows)
  {
    ArgumentNullException.ThrowIfNull(rows);
    _rows = rows.ToArray();
  }

  /// <inheritdoc/>
  public int Count => _rows.Length;

  /// <inheritdoc/>
  public T this[int index] => _rows[index];

  /// <summary>These rows with <paramref name="rows"/> added at the end.</summary>
  public SampleRows<T> Append(params T[] rows)
  {
    ArgumentNullException.ThrowIfNull(rows);
    return new SampleRows<T>([.. _rows, .. rows]);
  }

  /// <summary>
  /// These rows with every row matching <paramref name="where"/> replaced by
  /// <paramref name="change"/> of it.
  /// </summary>
  /// <exception cref="InvalidOperationException">No row matches, which is a mistake in the test.</exception>
  public SampleRows<T> Change(Func<T, bool> where, Func<T, T> change)
  {
    ArgumentNullException.ThrowIfNull(where);
    ArgumentNullException.ThrowIfNull(change);
    if (!_rows.Any(where))
      throw new InvalidOperationException("Change matched no sample row.");
    return new SampleRows<T>(_rows.Select(r => where(r) ? change(r) : r));
  }

  /// <summary>These rows with the row at <paramref name="index"/> replaced by <paramref name="change"/> of it.</summary>
  /// <exception cref="ArgumentOutOfRangeException">There is no row at <paramref name="index"/>.</exception>
  public SampleRows<T> Change(int index, Func<T, T> change)
  {
    ArgumentNullException.ThrowIfNull(change);
    ArgumentOutOfRangeException.ThrowIfNegative(index);
    ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, _rows.Length);
    return new SampleRows<T>(_rows.Select((r, i) => i == index ? change(r) : r));
  }

  /// <inheritdoc/>
  public IEnumerator<T> GetEnumerator() => ((IEnumerable<T>)_rows).GetEnumerator();

  IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
