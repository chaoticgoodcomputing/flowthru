using Flowthru.Data.Catalog;
using Flowthru.Data.Storage;
using Flowthru.Prelude;
using Flowthru.Validation.Runtime;

namespace Flowthru.Tests.Kits.Catalog;

/// <summary>
/// Shared laws every streaming write must satisfy: the
/// <see cref="ISupportsStreamingSink{TRow}"/> an
/// <see cref="IStreamingSinkBinding{TRow}"/> builds stores the rows a stream
/// pushes into it, acquires nothing until it is opened, and leaves the store
/// as it was when the stream fails or the sink is disposed without
/// completing.
/// </summary>
/// <remarks>
/// <para>
/// The kit calls <see cref="IStreamingSinkBinding{TRow}.CreateStreamingSink"/>
/// with the context the subclass resolves, and reads the store back through
/// the same binding's <see cref="IBinding{T}.CreateAdapter"/>. That fits a
/// store binding, which fills both halves itself.
/// </para>
/// <para>
/// No law reads the store while a sink holds it open: a store may lock what
/// an uncommitted write touches.
/// </para>
/// </remarks>
/// <typeparam name="TRow">The streamed row type.</typeparam>
[LawsFor(typeof(IStreamingSinkBinding<>))]
[LawsFor(typeof(ISupportsStreamingSink<>))]
public abstract class IStreamingSinkBindingLaws<TRow>
  where TRow : notnull
{
  /// <summary>
  /// The binding under test: an <see cref="IBinding{T}"/> that is also an
  /// <see cref="IStreamingSinkBinding{TRow}"/>, writing whole replaces.
  /// </summary>
  protected abstract IBinding<IEnumerable<TRow>> CreateBinding();

  /// <summary>
  /// A context resolved for one item over a fresh, empty store (services,
  /// data root). Called once per law.
  /// </summary>
  protected abstract Task<BindingContext> CreateStoreAsync();

  /// <summary>Rows the store round-trips exactly; more than one batch's worth is not required.</summary>
  protected abstract IReadOnlyList<TRow> SampleRows { get; }

  /// <summary>Other rows the store round-trips exactly, saved before a law's stream.</summary>
  protected abstract IReadOnlyList<TRow> StoredRows { get; }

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

  private async Task<(
    IStorageAdapter<IEnumerable<TRow>> Store,
    ISupportsStreamingSink<TRow> Sinks
  )> Create()
  {
    var binding = CreateBinding();
    Assert.That(binding, Is.InstanceOf<IStreamingSinkBinding<TRow>>());
    var context = await CreateStoreAsync();
    return (
      binding.CreateAdapter(context),
      ((IStreamingSinkBinding<TRow>)binding).CreateStreamingSink(context)
    );
  }

  /// <summary>A stream pushed through the sink is what the store then loads.</summary>
  [Test]
  public async Task StreamedRowsAreStoredLaw()
  {
    var (store, sinks) = await Create();
    await using var sink = sinks.OpenStreamingSink();

    await Ok(FlowSource.FromEnumerable(SampleRows).Compile().Into(sink));

    Assert.That(await Ok(store.Load()), Is.EquivalentTo(SampleRows));
  }

  /// <summary>The sink asks for batches of at least one row.</summary>
  [Test]
  public async Task BatchSizeIsPositiveLaw()
  {
    var (_, sinks) = await Create();
    await using var sink = sinks.OpenStreamingSink();

    Assert.That(sink.BatchSize, Is.GreaterThan(0));
  }

  /// <summary>
  /// Building a sink is effect-free: a sink built and disposed without being
  /// opened leaves the store as it was.
  /// </summary>
  [Test]
  public async Task ASinkNeverOpenedTouchesNothingLaw()
  {
    var (store, sinks) = await Create();
    await Ok(store.Save(StoredRows));

    await sinks.OpenStreamingSink().DisposeAsync();

    Assert.That(await Ok(store.Load()), Is.EquivalentTo(StoredRows));
  }

  /// <summary>
  /// A stream that fails after some rows were written fails as a value, and
  /// the sink, disposed without completing, leaves the store as it was.
  /// </summary>
  [Test]
  public async Task AFailedStreamLeavesTheStoreLaw()
  {
    var (store, sinks) = await Create();
    await Ok(store.Save(StoredRows));
    var failing = FlowSource.Lift<TRow>(ct => FailAfter(SampleRows, ct));

    FlowIO<FlowUnit> run;
    await using (var sink = sinks.OpenStreamingSink())
      run = failing.Compile().Into(sink);
    var result = await run.Run();

    Assert.That(result, Is.InstanceOf<EffResult<FlowUnit>.Failure>());
    Assert.That(await Ok(store.Load()), Is.EquivalentTo(StoredRows));
  }

  /// <summary>
  /// A sink opened and written to but disposed without
  /// <see cref="IFlowSink{T}.Complete"/> aborts: the store is as it was.
  /// </summary>
  [Test]
  public async Task DisposingWithoutCompletingAbortsLaw()
  {
    var (store, sinks) = await Create();
    await Ok(store.Save(StoredRows));

    await using (var sink = sinks.OpenStreamingSink())
    {
      await Ok(sink.Open());
      await Ok(sink.WriteBatch(SampleRows));
    }

    Assert.That(await Ok(store.Load()), Is.EquivalentTo(StoredRows));
  }

  private static async IAsyncEnumerable<TRow> FailAfter(
    IReadOnlyList<TRow> rows,
    [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct
  )
  {
    foreach (var row in rows)
    {
      ct.ThrowIfCancellationRequested();
      yield return row;
    }
    await Task.Yield();
    throw new InvalidOperationException("The law's stream fails after its rows.");
  }
}
