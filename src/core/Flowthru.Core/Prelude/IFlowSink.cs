namespace Flowthru.Prelude;

/// <summary>
/// Consumes a compiled <see cref="FlowSource{A}"/> batch-at-a-time — the sink
/// counterpart to the source. Driven by <see cref="FlowSourceCompiler{A}.Into"/>
/// inside the effect envelope: <see cref="Open"/> once, then
/// <see cref="WriteBatch"/> per batch as elements arrive, then
/// <see cref="Complete"/>. <see cref="System.IAsyncDisposable.DisposeAsync"/>
/// runs on every exit path and must <em>abort</em> (e.g. roll back an open
/// transaction) when <see cref="Complete"/> was not reached.
/// </summary>
/// <remarks>
/// <para>
/// Each member returns a <see cref="FlowIO{A}"/>: a sink fails with a typed
/// <see cref="Validation.Runtime.RuntimeError"/> value, not an exception. The
/// driver stops pulling the source at the first failed effect, disposes the
/// sink, and returns that error unchanged. An exception a member throws is
/// captured as <see cref="Validation.Runtime.RuntimeError.External"/>, as
/// everywhere in <see cref="FlowIO{A}"/>.
/// </para>
/// <para>
/// The writer owns its batch size (<see cref="BatchSize"/>), so the driver
/// re-chunks the row-at-a-time stream into the writer's preferred batches —
/// decoupling the read batch (e.g. a Parquet row group) from the write batch
/// (e.g. a Postgres <c>COPY</c>).
/// </para>
/// </remarks>
/// <typeparam name="T">The element type consumed by the sink.</typeparam>
public interface IFlowSink<in T> : IAsyncDisposable
{
  /// <summary>The number of elements per <see cref="WriteBatch"/> call.</summary>
  int BatchSize { get; }

  /// <summary>Begin consumption (e.g. open a transaction / <c>COPY</c> writer).</summary>
  FlowIO<FlowUnit> Open();

  /// <summary>
  /// Write one batch of elements. The batch is valid only while the returned
  /// effect runs — the driver may reuse the backing buffer afterwards, so a
  /// sink that retains rows must copy them.
  /// </summary>
  FlowIO<FlowUnit> WriteBatch(IReadOnlyList<T> batch);

  /// <summary>Finish consumption successfully (e.g. commit the transaction).</summary>
  FlowIO<FlowUnit> Complete();
}
