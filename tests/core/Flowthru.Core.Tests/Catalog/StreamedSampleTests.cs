using System.Runtime.CompilerServices;
using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;
using Flowthru.Data.Storage;
using Flowthru.Prelude;
using Flowthru.Validation.PreFlight;
using Flowthru.Validation.Runtime;

namespace Flowthru.Core.Tests.Catalog;

/// <summary>
/// Pre-flight's sample tier reads only the sample: when the item is declared
/// <c>.Streamable()</c>, the first rows are pulled through its stream instead
/// of loading the item. The adapter's type isn't evidence: an item that
/// doesn't opt in loads, even when its adapter could stream.
/// </summary>
[TestFixture]
public class StreamedSampleTests
{
  private const int StoredRows = 10_000;

  private static (IItem<IEnumerable<int>> Item, CountingReader Reader) Declared(
    Func<
      ItemAnchor<IEnumerable<int>, SingleEnvironment>,
      ItemAnchor<IEnumerable<int>, SingleEnvironment>
    > checks,
    bool streams = true,
    bool declaresStreamable = true
  )
  {
    var reader = new CountingReader(StoredRows, streams);
    var anchor = checks(Item.Of<IEnumerable<int>>("numbers"));
    var item = declaresStreamable
      ? new NumbersCatalog().Bind(anchor.Streamable().Bind(_ => new CountingBinding(reader)))
      : new NumbersCatalog().Bind(anchor.Bind(_ => new CountingBinding(reader)));
    return (item, reader);
  }

  private static async Task<ItemReport> SampleTier(IItem item) =>
    (
      (EffResult<ItemReport>.Success)
        await ((ICheckedItem)item)
          .RunStoredChecks(
            CheckAt.PreFlightSample,
            writtenByRun: false,
            Flowthru.Core.Tests.Flow.TestRuns.With(),
            PreFlightPipeline.PreFlightSampleRows
          )
          .Run()
    ).Value;

  [Test]
  public async Task TheSampleTier_PullsOnlyTheSample_ThroughAStreamingBinding()
  {
    var (item, reader) = Declared(a =>
      a.CheckEach(condition: n => n >= 0, label: "numbers should not be negative")
    );

    var report = await SampleTier(item);

    Assert.That(report.Passed(label: "numbers should not be negative"), Is.True);
    Assert.That(reader.RowsRead, Is.LessThanOrEqualTo(PreFlightPipeline.PreFlightSampleRows));
  }

  [Test]
  public async Task TheSampleTier_StillFindsABadRowInTheSample()
  {
    var (item, _) = Declared(a =>
      a.CheckEach(condition: n => n != 42, label: "numbers should not be 42")
    );

    var report = await SampleTier(item);

    var failed = report[label: "numbers should not be 42"];
    Assert.That(failed.Failed, Is.True);
    Assert.That(failed.OffendingValues, Is.EqualTo(new object[] { 42 }));
  }

  [Test]
  public async Task TheSampleTier_LoadsTheItem_WhenItIsntDeclaredStreamable_EvenIfItsAdapterStreams()
  {
    var (item, reader) = Declared(
      a => a.CheckEach(condition: n => n >= 0, label: "numbers should not be negative"),
      declaresStreamable: false
    );

    var report = await SampleTier(item);

    Assert.That(report.Passed(label: "numbers should not be negative"), Is.True);
    Assert.That(reader.RowsRead, Is.EqualTo(StoredRows));
  }

  [Test]
  public async Task TheSampleTier_LoadsTheItem_WhenTheBindingCantStream()
  {
    var (item, reader) = Declared(
      a => a.CheckEach(condition: n => n >= 0, label: "numbers should not be negative"),
      streams: false,
      declaresStreamable: false
    );

    var report = await SampleTier(item);

    Assert.That(report.Passed(label: "numbers should not be negative"), Is.True);
    Assert.That(reader.RowsRead, Is.EqualTo(StoredRows));
  }

  private sealed class NumbersCatalog : CatalogAbstract
  {
    public IItem<IEnumerable<int>> Bind(ItemAnchor<IEnumerable<int>, SingleEnvironment> anchor) =>
      Declare(anchor, "Numbers");

    public IItem<IEnumerable<int>> Bind<TFormat, TMedium>(
      ItemAnchor<IEnumerable<int>, SingleEnvironment, TFormat, TMedium> anchor
    )
      where TFormat : class
      where TMedium : class => Declare(anchor, "Numbers");
  }

  /// <summary>A store over the counting reader; it streams when the reader does.</summary>
  private sealed record CountingBinding(CountingReader Reader)
    : StoreBinding<IEnumerable<int>, CountingBinding>,
      IStreamableBinding<int>
  {
    protected override CountingBinding Self => this;

    public override string Format => "counting";

    public override IReadOnlyDictionary<string, string> Values { get; } =
      new Dictionary<string, string>();

    public override IReadOnlyList<string> AcceptedKeys => [];

    public override CountingBinding WithValues(IReadOnlyDictionary<string, string> values) => this;

    public ISupportsStreamingView<int> CreateStreamingView(BindingContext context) =>
      (ISupportsStreamingView<int>)CreateAdapter(context);

    public override IStorageAdapter<IEnumerable<int>> CreateAdapter(BindingContext context) =>
      Reader.Streams
        ? new ComposedStorageAdapter<IEnumerable<int>, int>(
          new EmptyMedium(),
          new StreamingReader(Reader),
          writer: null,
          new EnumerableContainerAdapter<int>()
        )
        : new ComposedStorageAdapter<IEnumerable<int>, int>(
          new EmptyMedium(),
          Reader,
          writer: null,
          new EnumerableContainerAdapter<int>()
        );
  }

  /// <summary>Yields 0, 1, 2, … and counts every row it deserializes.</summary>
  private sealed class CountingReader(int rows, bool streams) : IFormatRowReader<int>
  {
    public bool Streams => streams;
    public int RowsRead { get; private set; }

    public StorageTraits Traits => new();

    public async IAsyncEnumerable<int> DeserializeRows(
      Stream stream,
      [EnumeratorCancellation] CancellationToken cancellationToken = default
    )
    {
      await Task.CompletedTask.ConfigureAwait(false);
      for (var i = 0; i < rows; i++)
      {
        cancellationToken.ThrowIfCancellationRequested();
        RowsRead++;
        yield return i;
      }
    }
  }

  private sealed class StreamingReader(CountingReader inner) : IFormatStreamReader<int>
  {
    public StorageTraits Traits => inner.Traits;

    public IAsyncEnumerable<int> DeserializeRows(
      Stream stream,
      CancellationToken cancellationToken = default
    ) => inner.DeserializeRows(stream, cancellationToken);
  }

  private sealed class EmptyMedium : IStorageMedium
  {
    public global::Flowthru.Prelude.FlowIO<global::Flowthru.Data.Storage.ValidationResult> ProbeWriteTarget() =>
      global::Flowthru.Prelude.FlowIO<global::Flowthru.Data.Storage.ValidationResult>.Pure(
        global::Flowthru.Data.Storage.ValidationResult.Success()
      );

    public StorageTraits Traits => new() { CanRead = true };

    public IReadOnlyList<ServiceDependency> ServiceDependencies => [];

    public FlowIO<Stream> ReadStream() => FlowIO.Pure<Stream>(new MemoryStream());

    public FlowIO<FlowUnit> WriteStream(Stream stream) =>
      FlowIO.Fail<FlowUnit>(new RuntimeError.External("EmptyMedium", new NotSupportedException()));

    public FlowIO<bool> Exists() => FlowIO.Pure(true);
  }
}
