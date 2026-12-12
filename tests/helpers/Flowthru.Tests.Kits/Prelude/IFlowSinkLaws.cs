using System.Runtime.CompilerServices;
using Flowthru.Prelude;
using Flowthru.Validation.Runtime;

namespace Flowthru.Tests.Kits.Prelude;

/// <summary>
/// Laws every <see cref="IFlowSink{T}"/> must satisfy: driven
/// <see cref="IFlowSink{T}.Open"/> → <see cref="IFlowSink{T}.WriteBatch"/>* →
/// <see cref="IFlowSink{T}.Complete"/> it publishes every row it was given,
/// even when the driver reuses the batch buffer; disposed before
/// <see cref="IFlowSink{T}.Complete"/> it publishes nothing; and it fails
/// with values, not exceptions.
/// </summary>
/// <remarks>
/// <para>
/// A sink that refuses every write (one standing in for a write that can't
/// be done, so the failure surfaces when the flow runs) sets
/// <see cref="Refuses"/>: the laws then require each member to fail as a
/// value, and nothing to be published.
/// </para>
/// <para>
/// Each law creates its sink with <see cref="CreateSink"/> and reads what
/// it published with <see cref="ReadPublishedAsync"/>; rows are compared by
/// <see cref="KeyOf"/>.
/// </para>
/// </remarks>
/// <typeparam name="T">The sink's row type.</typeparam>
[LawsFor(typeof(IFlowSink<>))]
public abstract class IFlowSinkLaws<T>
{
  /// <summary>
  /// A fresh sink over empty storage. Each call within a law writes to the
  /// same storage.
  /// </summary>
  protected abstract IFlowSink<T> CreateSink();

  /// <summary>
  /// Rows to write, more than the sink's <see cref="IFlowSink{T}.BatchSize"/>
  /// and, unless that is one, not a multiple of it, so a write spans a full
  /// and a partial batch.
  /// </summary>
  protected abstract IReadOnlyList<T> SampleRows { get; }

  /// <summary>What the sinks this law created have published (committed) so far.</summary>
  protected abstract Task<IReadOnlyList<T>> ReadPublishedAsync();

  /// <summary>Whether the sink refuses every write (see the remarks).</summary>
  protected virtual bool Refuses => false;

  /// <summary>
  /// What identifies a row when comparing what was written with what was
  /// published; the row itself by default.
  /// </summary>
  protected virtual object? KeyOf(T row) => row;

  /// <summary><see cref="IFlowSink{T}.BatchSize"/> is at least one.</summary>
  [Test]
  public async Task BatchSizeIsPositiveLaw()
  {
    await using var sink = CreateSink();

    Assert.That(sink.BatchSize, Is.GreaterThanOrEqualTo(1));
  }

  /// <summary>The sample spans a full and a partial batch, as the laws need.</summary>
  [Test]
  public async Task TheSampleSpansMoreThanOneBatchLaw()
  {
    await using var sink = CreateSink();

    Assert.That(SampleRows, Has.Count.GreaterThan(sink.BatchSize));
    if (sink.BatchSize > 1)
      Assert.That(SampleRows.Count % sink.BatchSize, Is.Not.Zero);
  }

  /// <summary>
  /// Driven by <see cref="FlowSourceCompiler{A}.Into"/>, the sink publishes
  /// every row of the source.
  /// </summary>
  [Test]
  public async Task WritingASourcePublishesEveryRowLaw()
  {
    var written = await FlowSource.FromEnumerable(SampleRows).Compile().Into(CreateSink()).Run();

    if (Refuses)
    {
      AssertFailedAsValue(written);
      Assert.That(await PublishedKeys(), Is.Empty);
      return;
    }
    Assert.That(written, Is.InstanceOf<EffResult<FlowUnit>.Success>(), () => $"{written}");
    Assert.That(await PublishedKeys(), Is.EquivalentTo(Keys(SampleRows)));
  }

  /// <summary>
  /// The driver may reuse its batch buffer after each
  /// <see cref="IFlowSink{T}.WriteBatch"/>: a sink that retains rows copies
  /// them, so what it publishes is what it was given.
  /// </summary>
  [Test]
  public async Task AReusedBatchBufferPublishesEveryRowLaw()
  {
    var sink = CreateSink();
    var buffer = new List<T>();
    try
    {
      var opened = await sink.Open().Run();
      if (Refuses)
      {
        AssertFailedAsValue(opened);
        return;
      }
      Assert.That(opened, Is.InstanceOf<EffResult<FlowUnit>.Success>(), () => $"{opened}");
      foreach (var chunk in SampleRows.Chunk(sink.BatchSize))
      {
        buffer.Clear();
        buffer.AddRange(chunk);
        var wrote = await sink.WriteBatch(buffer).Run();
        Assert.That(wrote, Is.InstanceOf<EffResult<FlowUnit>.Success>(), () => $"{wrote}");
      }
      // Scribble over the buffer as a reusing driver would.
      for (var i = 0; i < buffer.Count; i++)
        buffer[i] = SampleRows[0];
      var completed = await sink.Complete().Run();
      Assert.That(completed, Is.InstanceOf<EffResult<FlowUnit>.Success>(), () => $"{completed}");
    }
    finally
    {
      await sink.DisposeAsync();
    }

    Assert.That(await PublishedKeys(), Is.EquivalentTo(Keys(SampleRows)));
  }

  /// <summary>
  /// Disposed without <see cref="IFlowSink{T}.Complete"/>, the sink aborts:
  /// none of the rows it was given is published.
  /// </summary>
  [Test]
  public async Task DisposingBeforeCompletePublishesNothingLaw()
  {
    var sink = CreateSink();
    try
    {
      if (await sink.Open().Run() is EffResult<FlowUnit>.Success)
        foreach (var chunk in SampleRows.Chunk(sink.BatchSize))
          await sink.WriteBatch(chunk).Run();
    }
    finally
    {
      await sink.DisposeAsync();
    }

    Assert.That(await PublishedKeys(), Is.Empty);
  }

  /// <summary>
  /// A source that fails partway aborts the write: the failure comes back as
  /// a value and nothing is published.
  /// </summary>
  [Test]
  public async Task ASourceFailingPartwayPublishesNothingLaw()
  {
    var source = FlowSource.Lift(ct => FailingAfter(SampleRows, ct));

    var written = await source.Compile().Into(CreateSink()).Run();

    AssertFailedAsValue(written);
    Assert.That(await PublishedKeys(), Is.Empty);
  }

  /// <summary>An empty source completes, publishing nothing.</summary>
  [Test]
  public async Task WritingAnEmptySourcePublishesNothingLaw()
  {
    var written = await FlowSource.Empty<T>().Compile().Into(CreateSink()).Run();

    if (Refuses)
      AssertFailedAsValue(written);
    else
      Assert.That(written, Is.InstanceOf<EffResult<FlowUnit>.Success>(), () => $"{written}");
    Assert.That(await PublishedKeys(), Is.Empty);
  }

  /// <summary>
  /// A refusing sink fails every member as a value (building the effect
  /// doesn't throw), and disposing it is safe.
  /// </summary>
  [Test]
  public async Task ARefusingSinkFailsEveryMemberAsAValueLaw()
  {
    if (!Refuses)
      Assert.Pass("This sink accepts writes.");
    var sink = CreateSink();

    AssertFailedAsValue(await sink.Open().Run());
    AssertFailedAsValue(await sink.WriteBatch(SampleRows).Run());
    AssertFailedAsValue(await sink.Complete().Run());
    Assert.DoesNotThrowAsync(async () => await sink.DisposeAsync());
  }

  private async Task<object?[]> PublishedKeys() => Keys(await ReadPublishedAsync());

  private object?[] Keys(IEnumerable<T> rows) => [.. rows.Select(KeyOf)];

  private static void AssertFailedAsValue(EffResult<FlowUnit> result) =>
    Assert.That(result, Is.InstanceOf<EffResult<FlowUnit>.Failure>(), () => $"{result}");

  private static async IAsyncEnumerable<T> FailingAfter(
    IReadOnlyList<T> rows,
    [EnumeratorCancellation] CancellationToken ct
  )
  {
    foreach (var row in rows)
    {
      ct.ThrowIfCancellationRequested();
      await Task.Yield();
      yield return row;
    }
    throw new InvalidOperationException("the kit's source fails partway");
  }
}
