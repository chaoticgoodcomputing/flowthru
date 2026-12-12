using Flowthru.Data.Catalog;
using Flowthru.Data.Storage;
using Flowthru.Prelude;
using Flowthru.Validation.Runtime;

namespace Flowthru.Tests.Kits.Catalog;

/// <summary>
/// Shared laws every streaming read must satisfy: what an
/// <see cref="IStreamableBinding{TRow}"/> builds, an
/// <see cref="ISupportsStreamingView{TRow}"/>, streams the rows the item
/// loads, reads the store each time it is pulled rather than when it is
/// described, and lets go of the store when a consumer stops early.
/// </summary>
/// <remarks>
/// <para>
/// The laws read through <c>item.AsStream()</c>, the way a Flow Developer
/// does. A subclass declares the item with <c>.Streamable()</c> and binds it
/// with <c>TestItems.Bind(…)</c>, so the binding's own
/// <see cref="IStreamableBinding{TRow}.CreateStreamingView"/> builds the view
/// (a file format gets its live medium from Core that way). An adapter's
/// view alone is tested through an item over the adapter (<c>TestItems.Over</c>).
/// </para>
/// <para>
/// <see cref="CreateItem"/> returns a fresh item over empty storage, which
/// the laws write with <see cref="IItem{T}.Save"/>.
/// </para>
/// </remarks>
/// <typeparam name="TRow">The streamed row type.</typeparam>
[LawsFor(typeof(IStreamableBinding<>))]
[LawsFor(typeof(ISupportsStreamingView<>))]
public abstract class IStreamableBindingLaws<TRow>
  where TRow : notnull
{
  /// <summary>
  /// A fresh, writable item over empty storage, declared <c>.Streamable()</c>
  /// (or built over an adapter that streams). Called once per law.
  /// </summary>
  protected abstract IItem<IEnumerable<TRow>> CreateItem();

  /// <summary>Rows the store round-trips exactly; at least two.</summary>
  protected abstract IReadOnlyList<TRow> SampleRows { get; }

  /// <summary>Other rows the store round-trips exactly, different from <see cref="SampleRows"/>.</summary>
  protected abstract IReadOnlyList<TRow> OtherRows { get; }

  /// <summary>
  /// <c>true</c> when the store keeps rows in the order they were saved (a
  /// file); <c>false</c> when it has no order of its own (a table), and the
  /// laws compare rows as sets.
  /// </summary>
  protected virtual bool PreservesOrder => true;

  private static async Task<TValue> Ok<TValue>(FlowIO<TValue> io)
  {
    var result = await io.Run();
    Assert.That(
      result,
      Is.InstanceOf<EffResult<TValue>.Success>(),
      () => $"Expected success, got {result}."
    );
    return ((EffResult<TValue>.Success)result).Value;
  }

  private void AssertRows(IEnumerable<TRow> actual, IEnumerable<TRow> expected, string message)
  {
    if (PreservesOrder)
      Assert.That(actual, Is.EqualTo(expected), message);
    else
      Assert.That(actual, Is.EquivalentTo(expected), message);
  }

  private static async Task<IReadOnlyList<TRow>> Stream(IItem<IEnumerable<TRow>> item)
  {
    var source = await Ok(item.AsStream().Load());
    return await Ok(source.Compile().ToList());
  }

  /// <summary>The streamed rows are the rows the item loads whole.</summary>
  [Test]
  public async Task StreamedRowsAreTheLoadedRowsLaw()
  {
    var item = CreateItem();
    await Ok(item.Save(SampleRows));

    var loaded = await Ok(item.Load());
    var streamed = await Stream(item);

    AssertRows(streamed, loaded, "Streaming must yield the rows Load returns.");
    AssertRows(streamed, SampleRows, "Streaming must yield the rows that were saved.");
  }

  /// <summary>
  /// A loaded stream is a description: compiling it twice reads the store
  /// twice and yields the same rows both times.
  /// </summary>
  [Test]
  public async Task AStreamCanBeRunTwiceLaw()
  {
    var item = CreateItem();
    await Ok(item.Save(SampleRows));
    var source = await Ok(item.AsStream().Load());

    var first = await Ok(source.Compile().ToList());
    var second = await Ok(source.Compile().ToList());

    AssertRows(second, first, "Running the same stream again must yield the same rows.");
  }

  /// <summary>
  /// The store is read when the stream is pulled, not when it is loaded: a
  /// write between the two is what the stream yields.
  /// </summary>
  [Test]
  public async Task TheStoreIsReadWhenPulledLaw()
  {
    var item = CreateItem();
    await Ok(item.Save(OtherRows));
    var source = await Ok(item.AsStream().Load());

    await Ok(item.Save(SampleRows));
    var streamed = await Ok(source.Compile().ToList());

    AssertRows(streamed, SampleRows, "The stream must read the store when pulled.");
  }

  /// <summary>
  /// A consumer that stops after the first row fails the stream as a value,
  /// and the store is left usable: it can be written and read again.
  /// </summary>
  [Test]
  public async Task StoppingEarlyLetsGoOfTheStoreLaw()
  {
    var item = CreateItem();
    await Ok(item.Save(SampleRows));
    var source = await Ok(item.AsStream().Load());
    await using var sink = new StopAfterFirstRow();

    var result = await source.Compile().Into(sink).Run();

    Assert.That(
      result,
      Is.InstanceOf<EffResult<FlowUnit>.Failure>(),
      "A sink that stops must fail the stream."
    );
    Assert.That(sink.Seen, Is.EqualTo(1), "The stream must stop at the sink's first refusal.");
    await Ok(item.Save(OtherRows));
    AssertRows(await Ok(item.Load()), OtherRows, "The store must be usable after an early stop.");
  }

  private sealed class StopAfterFirstRow : IFlowSink<TRow>
  {
    public int Seen { get; private set; }

    public int BatchSize => 1;

    public FlowIO<FlowUnit> Open() => FlowIO.Pure(FlowUnit.Default);

    public FlowIO<FlowUnit> WriteBatch(IReadOnlyList<TRow> batch)
    {
      Seen += batch.Count;
      return FlowIO.Fail<FlowUnit>(
        new RuntimeError.External(
          "IStreamableBindingLaws",
          new InvalidOperationException("The law's sink stops after the first row.")
        )
      );
    }

    public FlowIO<FlowUnit> Complete() => FlowIO.Pure(FlowUnit.Default);

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
  }
}
