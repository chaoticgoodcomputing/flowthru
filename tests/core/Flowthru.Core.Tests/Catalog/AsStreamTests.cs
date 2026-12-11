using System.Runtime.CompilerServices;
using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;
using Flowthru.Data.Storage;
using Flowthru.Prelude;
using Flowthru.Tests.Kits.Catalog;
using Flowthru.Validation.Runtime;

namespace Flowthru.Core.Tests.Catalog;

/// <summary>
/// Tests for the <c>.AsStream()</c> catalog view (#116): the deferred
/// streaming <c>Load()</c>, the capability gate, schema-mismatch translation,
/// fan-out re-acquisition, and read-only semantics.
/// </summary>
[TestFixture]
public class AsStreamTests
{
  [Test]
  public async Task AsStream_LoadThenCompile_YieldsRows()
  {
    var item = StreamingSource(new StubMedium(), new[] { 1, 2, 3 });

    var source = await LoadSource(item.AsStream());
    var rows = await source.Compile().ToList().Run();

    Assert.That(((EffResult<IReadOnlyList<int>>.Success)rows).Value, Is.EqualTo(new[] { 1, 2, 3 }));
  }

  [Test]
  public async Task AsStream_Load_DoesNotOpenMedium_UntilCompiledAndRun()
  {
    var medium = new StubMedium();
    var item = StreamingSource(medium, new[] { 1, 2 }).AsStream();

    var source = await LoadSource(item);
    Assert.That(
      medium.ReadStreamCalls,
      Is.EqualTo(0),
      "Load returns a description; nothing opens yet."
    );

    await source.Compile().Drain().Run();
    Assert.That(medium.ReadStreamCalls, Is.EqualTo(1));
  }

  [Test]
  public async Task AsStream_FanOut_ReAcquiresPerCompile()
  {
    var medium = new StubMedium();
    var source = await LoadSource(StreamingSource(medium, new[] { 1, 2 }).AsStream());

    await source.Compile().Drain().Run();
    await source.Compile().Drain().Run();

    Assert.That(medium.ReadStreamCalls, Is.EqualTo(2), "Each consumer re-acquires the source.");
  }

  [Test]
  public async Task AsStream_MediumStream_IsDisposedAfterRun()
  {
    var medium = new StubMedium();
    var source = await LoadSource(StreamingSource(medium, new[] { 1, 2 }).AsStream());

    await source.Compile().Drain().Run();

    Assert.That(medium.Opened.Single().Disposed, Is.True);
  }

  [Test]
  public async Task AsStream_SchemaMismatch_SurfacesAsTypedRuntimeError()
  {
    var source = await LoadSource(
      StreamingSource(new StubMedium(), Array.Empty<int>(), throwSchemaMismatch: true).AsStream()
    );

    var result = await source.Compile().ToList().Run();

    Assert.That(result, Is.InstanceOf<EffResult<IReadOnlyList<int>>.Failure>());
    Assert.That(
      ((EffResult<IReadOnlyList<int>>.Failure)result).Error,
      Is.InstanceOf<RuntimeError.SchemaMismatch>(),
      "The storage layer must translate SchemaMismatchException to the typed variant, not External."
    );
  }

  [Test]
  public void AsStream_OnAnItemNotDeclaredStreamable_ThrowsAtWireUp()
  {
    var adapter = new ComposedStorageAdapter<IEnumerable<int>, int>(
      new StubMedium(),
      new StubNonStreamingReader<int>(),
      writer: null,
      new EnumerableContainerAdapter<int>()
    );
    var item = TestItems.Over<IEnumerable<int>>("non-streaming", adapter);

    Assert.Throws<InvalidOperationException>(() => item.AsStream());
  }

  [Test]
  public async Task AsStream_Item_IsReadOnly_SaveFails()
  {
    var streaming = StreamingSource(new StubMedium(), new[] { 1 }).AsStream();

    var result = await streaming.Save(FlowSource.Empty<int>()).Run();

    Assert.That(result, Is.InstanceOf<EffResult<FlowUnit>.Failure>());
  }

  [Test]
  public void AsStream_OnAReadOnlyItem_StreamsTheComposedFormat()
  {
    var item = ReadOnly(StreamingSource(new StubMedium(), new[] { 1 }));

    // Does not throw — a read-only constraint never affects reads.
    Assert.DoesNotThrow(() => item.AsStream());
  }

  [Test]
  public async Task AStreamOfAnUnreadableItem_RefusesToLoad_AndCarriesTheConstraint()
  {
    var item = WriteOnly(StreamingSource(new StubMedium(), new[] { 1 }));

    var stream = item.AsStream();
    var result = await stream.Load().Run();

    Assert.Multiple(() =>
    {
      Assert.That(
        result,
        Is.InstanceOf<EffResult<FlowSource<int>>.Failure>()
          .With.Property("Error")
          .InstanceOf<RuntimeError.ConstraintViolated>()
      );
      Assert.That(
        ((IConstrainedItem)stream).Constraints.IsEmpty,
        Is.False,
        "Pre-flight's use check sees the origin's constraints through the stream."
      );
      Assert.That(
        global::Flowthru.Flow.BulkTransferNegotiation.ResolveStreamingView(item),
        Is.Null,
        "A bulk transfer doesn't stream an item its constraints forbid reading."
      );
    });
  }

  // The streaming item over the same adapter, its anchor declared .ReadOnly().
  private static IItem<IEnumerable<int>> ReadOnly(IItem<IEnumerable<int>> item) =>
    TestItems.Bind(
      Item.Of<IEnumerable<int>>(item.Label)
        .ReadOnly()
        .Streamable()
        .Bind(_ => TestBindings.Streaming(((Item<IEnumerable<int>>)item).Storage))
    );

  // The streaming item over the same adapter, its anchor declared .WriteOnly().
  private static IItem<IEnumerable<int>> WriteOnly(IItem<IEnumerable<int>> item) =>
    TestItems.Bind(
      Item.Of<IEnumerable<int>>(item.Label)
        .WriteOnly()
        .Streamable()
        .Bind(_ => TestBindings.Streaming(((Item<IEnumerable<int>>)item).Storage))
    );

  // ── StreamingItem node-delegation ──────────────────────────────────────

  [Test]
  public async Task StreamingItem_Exists_DelegatesToOrigin()
  {
    var item = StreamingSource(new StubMedium(), new[] { 1 }).AsStream();
    var result = await item.Exists().Run();
    Assert.That(((EffResult<bool>.Success)result).Value, Is.True);
  }

  [Test]
  public void StreamingItem_DataType_IsFlowSource()
  {
    var item = StreamingSource(new StubMedium(), new[] { 1 }).AsStream();
    Assert.That(((IItem)item).DataType, Is.EqualTo(typeof(FlowSource<int>)));
  }

  // ── helpers ────────────────────────────────────────────────────────────

  private static IItem<IEnumerable<int>> StreamingSource(
    StubMedium medium,
    IReadOnlyList<int> rows,
    bool throwSchemaMismatch = false
  )
  {
    var adapter = new ComposedStorageAdapter<IEnumerable<int>, int>(
      medium,
      new StubStreamingReader<int>(rows, throwSchemaMismatch),
      writer: null,
      new EnumerableContainerAdapter<int>()
    );
    return TestItems.Bind(
      Item.Of<IEnumerable<int>>("stream-test")
        .Streamable()
        .Bind(_ => TestBindings.Streaming(adapter))
    );
  }

  private static async Task<FlowSource<int>> LoadSource(IReadOnlyItem<FlowSource<int>> item)
  {
    var result = await item.Load().Run();
    return ((EffResult<FlowSource<int>>.Success)result).Value;
  }

  private sealed class TrackingStream : MemoryStream
  {
    public bool Disposed { get; private set; }

    protected override void Dispose(bool disposing)
    {
      if (disposing)
        Disposed = true;
      base.Dispose(disposing);
    }
  }

  private sealed class StubMedium : IStorageMedium
  {
    public global::Flowthru.Prelude.FlowIO<global::Flowthru.Data.Storage.ValidationResult> ProbeWriteTarget() =>
      global::Flowthru.Prelude.FlowIO<global::Flowthru.Data.Storage.ValidationResult>.Pure(
        global::Flowthru.Data.Storage.ValidationResult.Success()
      );

    public IReadOnlyList<global::Flowthru.Validation.Runtime.ServiceDependency> ServiceDependencies =>
      [];

    public int ReadStreamCalls { get; private set; }
    public List<TrackingStream> Opened { get; } = new();

    public StorageTraits Traits => new() { CanStream = true };

    public FlowIO<Stream> ReadStream() =>
      FlowIO.Lift<Stream>(() =>
      {
        ReadStreamCalls++;
        var stream = new TrackingStream();
        Opened.Add(stream);
        return stream;
      });

    public FlowIO<FlowUnit> WriteStream(Stream stream) =>
      FlowIO.Fail<FlowUnit>(new RuntimeError.External("StubMedium", new NotSupportedException()));

    public FlowIO<bool> Exists() => FlowIO.Pure(true);
  }

  private sealed class StubStreamingReader<TRow> : IFormatRowReader<TRow>, IFormatStreamReader<TRow>
    where TRow : notnull
  {
    private readonly IReadOnlyList<TRow> _rows;
    private readonly bool _throwSchemaMismatch;

    public StubStreamingReader(IReadOnlyList<TRow> rows, bool throwSchemaMismatch)
    {
      _rows = rows;
      _throwSchemaMismatch = throwSchemaMismatch;
    }

    public StorageTraits Traits => new() { CanStream = true };

    public async IAsyncEnumerable<TRow> DeserializeRows(
      Stream stream,
      [EnumeratorCancellation] CancellationToken cancellationToken = default
    )
    {
      await Task.CompletedTask.ConfigureAwait(false);
      if (_throwSchemaMismatch)
      {
        throw new SchemaMismatchException(
          "missing column 'x'",
          new InvalidOperationException("provider detail")
        );
      }

      foreach (var row in _rows)
      {
        cancellationToken.ThrowIfCancellationRequested();
        yield return row;
      }
    }
  }

  private sealed class StubNonStreamingReader<TRow> : IFormatRowReader<TRow>
    where TRow : notnull
  {
    public StorageTraits Traits => new() { CanStream = false };

    public async IAsyncEnumerable<TRow> DeserializeRows(
      Stream stream,
      [EnumeratorCancellation] CancellationToken cancellationToken = default
    )
    {
      await Task.CompletedTask.ConfigureAwait(false);
      yield break;
    }
  }
}
