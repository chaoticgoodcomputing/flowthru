using Flowthru.Data.Storage;

namespace Flowthru.Tests.Kits.Storage;

/// <summary>
/// Laws every <see cref="IContainerAdapter{TContainer, TRow}"/> must satisfy.
/// A composed adapter reads rows from a format into the item's container and
/// writes the container's rows back out, so the two directions must agree:
/// rows survive the trip in order, and a container built from a row stream
/// no longer depends on that stream.
/// </summary>
/// <remarks>
/// A subclass supplies the adapter and a few distinct rows that compare by
/// value.
/// </remarks>
[LawsFor(typeof(IContainerAdapter<,>))]
public abstract class IContainerAdapterLaws<TContainer, TRow>
{
  /// <summary>Build the adapter under test.</summary>
  protected abstract IContainerAdapter<TContainer, TRow> CreateAdapter();

  /// <summary>At least two distinct rows that compare by value.</summary>
  protected abstract IReadOnlyList<TRow> Rows { get; }

  private static async IAsyncEnumerable<TRow> Stream(IEnumerable<TRow> rows)
  {
    foreach (var row in rows)
    {
      await Task.Yield();
      yield return row;
    }
  }

  private static async Task<List<TRow>> Collect(IAsyncEnumerable<TRow> rows)
  {
    var list = new List<TRow>();
    await foreach (var row in rows)
      list.Add(row);
    return list;
  }

  /// <summary>Rows become a container and come back out the same, in the same order.</summary>
  [Test]
  public async Task RowsRoundTripInOrderLaw()
  {
    Assert.That(Rows, Has.Count.GreaterThanOrEqualTo(2), "Supply at least two rows.");
    var adapter = CreateAdapter();

    var container = await adapter.FromRows(Stream(Rows));

    Assert.That(await Collect(adapter.ToRows(container)), Is.EqualTo(Rows));
  }

  /// <summary>No rows make an empty container, which yields no rows.</summary>
  [Test]
  public async Task NoRowsRoundTripLaw()
  {
    var adapter = CreateAdapter();

    var container = await adapter.FromRows(Stream([]));

    Assert.That(await Collect(adapter.ToRows(container)), Is.Empty);
  }

  /// <summary>
  /// A container built from a row stream holds its rows: the stream (a
  /// reader over a file that has since closed) is drained once, and the
  /// container yields its rows as often as it is read.
  /// </summary>
  [Test]
  public async Task FromRowsDrainsTheStreamOnceLaw()
  {
    var adapter = CreateAdapter();
    var source = new SingleUse(Stream(Rows));

    var container = await adapter.FromRows(source);

    Assert.That(await Collect(adapter.ToRows(container)), Is.EqualTo(Rows));
    Assert.That(await Collect(adapter.ToRows(container)), Is.EqualTo(Rows));
    Assert.That(source.Enumerations, Is.EqualTo(1));
  }

  private sealed class SingleUse(IAsyncEnumerable<TRow> inner) : IAsyncEnumerable<TRow>
  {
    public int Enumerations { get; private set; }

    public IAsyncEnumerator<TRow> GetAsyncEnumerator(CancellationToken cancellationToken = default)
    {
      Enumerations++;
      if (Enumerations > 1)
        throw new InvalidOperationException("The row stream was enumerated twice.");
      return inner.GetAsyncEnumerator(cancellationToken);
    }
  }
}
