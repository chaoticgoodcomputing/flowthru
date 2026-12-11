using Flowthru.Caching;
using Flowthru.Core.Tests.Storage;
using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;
using Flowthru.Data.Storage;
using Flowthru.Flow;
using Flowthru.Prelude;
using Flowthru.Tests.Kits.Catalog;
using Flowthru.Validation.Runtime;

namespace Flowthru.Core.Tests.Caching;

/// <summary>
/// The check cache on streamed paths: a streamed read
/// refuses an item marked invalid, even through a view with its own label,
/// and a checked streaming sink records its outcomes like an eager save.
/// </summary>
[TestFixture]
[Category("Caching")]
public class StreamingInvalidMarkTests
{
  private string _dir = null!;

  [SetUp]
  public void SetUp()
  {
    _dir = Path.Combine(Path.GetTempPath(), $"flowthru-streaming-invalid-{Guid.NewGuid():N}");
    Directory.CreateDirectory(_dir);
  }

  [TearDown]
  public void TearDown()
  {
    if (Directory.Exists(_dir))
      Directory.Delete(_dir, recursive: true);
  }

  private static readonly TestRow[] Rows =
  [
    new() { Id = 1, Name = "alpha" },
    new() { Id = 2, Name = "beta" },
  ];

  private async Task<IItem<IEnumerable<TestRow>>> Orders()
  {
    var orders = TestItems.Bind(
      Item.Of<IEnumerable<TestRow>>("orders")
        .Streamable()
        .Bind(b => b.Json().AtPath(Path.Combine(_dir, "orders.json")))
    );
    await orders.Save(Rows).Run();
    return orders;
  }

  private static CheckCache MarkedInvalid(string itemLabel)
  {
    var cache = new CheckCache(CacheManifest.Empty);
    cache.MarkInvalid(
      itemLabel,
      TestMarks.Failed("ids-should-be-positive", "ids should be positive", "1 of 2 rows fail")
    );
    return cache;
  }

  private static RuntimeError.CheckFailed Cause(FlowResult result) =>
    (RuntimeError.CheckFailed)
      (
        (RuntimeError.StepFailed)result.StepResults.OfType<StepResult.Failed>().Single().Error
      ).Cause;

  [Test]
  public async Task AStreamedRead_RefusesAnInvalidItem()
  {
    var orders = await Orders();
    var sink = new CollectingSink<TestRow>();
    FlowResult result;
    using (CheckCache.Use(MarkedInvalid("orders")))
      result = await FlowBuilder
        .CreateFlow("load", p => p.AddBulkLoad(orders.AsStream(), sink))
        .RunAsync();

    Assert.That(Cause(result).ItemLabel, Is.EqualTo("orders"));
    Assert.That(Cause(result).Detail, Does.Contain("invalid"));
    Assert.That(sink.Rows, Is.Empty);
  }

  [Test]
  public async Task AStreamingViewWithItsOwnLabel_RefusesAnInvalidItem()
  {
    var orders = await Orders();
    var sink = new CollectingSink<TestRow>();
    FlowResult result;
    using (CheckCache.Use(MarkedInvalid("orders")))
      result = await FlowBuilder
        .CreateFlow(
          "load",
          p => p.AddBulkLoad(new RelabelledView<TestRow>("clean", orders.AsStream()), sink)
        )
        .RunAsync();

    Assert.That(result.IsSuccess, Is.False);
    Assert.That(Cause(result).ItemLabel, Is.EqualTo("orders"));
    Assert.That(sink.Rows, Is.Empty);
  }

  [Test]
  public async Task ACheckedStreamingSink_RecordsItsOutcomes_AndLiftsTheMark()
  {
    var orders = await Orders();
    var store = new FingerprintedSink<TestRow>();
    var target = new TargetCatalog().Bind(
      Item.Of<IEnumerable<TestRow>>("warehouse")
        .CheckEach(condition: r => r.Id > 0, label: "ids should be positive")
        .Bind(_ => new SinkBinding<TestRow>(store))
    );
    var cache = MarkedInvalid("warehouse");

    FlowResult result;
    using (CheckCache.Use(cache))
      result = await FlowBuilder
        .CreateFlow("transfer", p => p.AddBulkTransfer(orders, target))
        .RunAsync();

    Assert.That(result.IsSuccess, Is.True, result.FirstFailure?.Error.Message);
    Assert.That(cache.InvalidMark("warehouse"), Is.Null);
    var recorded = cache.ApplyTo(CacheManifest.Empty).Items["warehouse"].Checks;
    Assert.That(recorded.Keys, Is.EquivalentTo(new[] { "ids-should-be-positive" }));
    Assert.That(recorded["ids-should-be-positive"].Outcome, Is.EqualTo(CheckOutcome.Passed));
    Assert.That(recorded["ids-should-be-positive"].ItemFingerprint, Is.EqualTo("v1"));
  }

  [Test]
  public async Task AFailedStreamingSinkCheck_KeepsTheMark()
  {
    var orders = await Orders();
    var store = new FingerprintedSink<TestRow>();
    var target = new TargetCatalog().Bind(
      Item.Of<IEnumerable<TestRow>>("warehouse")
        .CheckEach(condition: r => r.Id > 1, label: "ids should be positive")
        .Bind(_ => new SinkBinding<TestRow>(store))
    );
    var cache = MarkedInvalid("warehouse");

    FlowResult result;
    using (CheckCache.Use(cache))
      result = await FlowBuilder
        .CreateFlow("transfer", p => p.AddBulkTransfer(orders, target))
        .RunAsync();

    Assert.That(result.IsSuccess, Is.False);
    Assert.That(cache.InvalidMark("warehouse"), Is.Not.Null);
  }

  private sealed class TargetCatalog : CatalogAbstract
  {
    public IItem<IEnumerable<TestRow>> Bind(
      ItemAnchor<IEnumerable<TestRow>, SingleEnvironment> anchor
    ) => Declare(anchor, "Warehouse");
  }

  /// <summary>A streaming view under its own label, like a transformed stream in a catalog.</summary>
  private sealed class RelabelledView<T>(string label, IReadOnlyItem<FlowSource<T>> inner)
    : IReadOnlyItem<FlowSource<T>>
  {
    public Type DataType => typeof(FlowSource<T>);
    public global::Flowthru.Data.Storage.StorageFacets StorageFacets =>
      global::Flowthru.Data.Storage.StorageFacets.None;
    public IReadOnlyList<global::Flowthru.Validation.Runtime.ServiceDependency> ServiceDependencies =>
      [];

    Flowthru.Data.Quality.ItemChecking Flowthru.Data.Catalog.IItem.Checking =>
      Flowthru.Data.Quality.ItemChecking.None;

    public string Label => label;
    public NodeTraits Traits => inner.Traits;

    public FlowIO<FlowSource<T>> Load() => inner.Load();

    public FlowIO<FlowUnit> Save(FlowSource<T> data) =>
      FlowIO.Fail<FlowUnit>(
        new RuntimeError.External("RelabelledView.Save", new InvalidOperationException("read-only"))
      );

    public FlowIO<bool> Exists() => inner.Exists();

    public FlowIO<ValidationResult> Validate() => inner.Validate();
  }

  private sealed class CollectingSink<T> : IFlowSink<T>
  {
    public List<T> Rows { get; } = [];
    public int BatchSize => 10;

    public FlowIO<FlowUnit> Open() => FlowIO.Pure(FlowUnit.Default);

    public FlowIO<FlowUnit> WriteBatch(IReadOnlyList<T> batch) =>
      FlowIO.Lift(() =>
      {
        Rows.AddRange(batch);
        return FlowUnit.Default;
      });

    public FlowIO<FlowUnit> Complete() => FlowIO.Pure(FlowUnit.Default);

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
  }

  /// <summary>A sink whose store has a fingerprint that changes on every committed stream.</summary>
  private sealed class FingerprintedSink<T> : IFlowSink<T>
  {
    private readonly List<T> _pending = [];

    public List<T> Stored { get; private set; } = [];
    public int Version { get; private set; }
    public int BatchSize => 10;

    public FlowIO<FlowUnit> Open() =>
      FlowIO.Lift(() =>
      {
        _pending.Clear();
        return FlowUnit.Default;
      });

    public FlowIO<FlowUnit> WriteBatch(IReadOnlyList<T> batch) =>
      FlowIO.Lift(() =>
      {
        _pending.AddRange(batch);
        return FlowUnit.Default;
      });

    public FlowIO<FlowUnit> Complete() =>
      FlowIO.Lift(() =>
      {
        Stored = [.. _pending];
        Version++;
        return FlowUnit.Default;
      });

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
  }

  private sealed record SinkBinding<T>(FingerprintedSink<T> Sink) : IBinding<IEnumerable<T>>
    where T : notnull
  {
    public IReadOnlyList<global::Flowthru.Data.Quality.ResourceCheck> ResourceChecks => [];
    public IReadOnlyList<global::Flowthru.Validation.Runtime.ServiceDependency> ServiceDependencies =>
      [];
    public global::Flowthru.Data.Quality.StructuralChecks<IEnumerable<T>> StructuralChecks =>
      global::Flowthru.Data.Quality.StructuralChecks<IEnumerable<T>>.Standard;
    public global::Flowthru.Data.Catalog.BindingTraits Traits =>
      global::Flowthru.Data.Catalog.BindingTraits.Default;

    public string Format => "sink";

    public IReadOnlyDictionary<string, string> Values { get; } = new Dictionary<string, string>();

    public IBinding<IEnumerable<T>> WithValues(IReadOnlyDictionary<string, string> values) => this;

    public IStorageAdapter<IEnumerable<T>> CreateAdapter(BindingContext context) =>
      new SinkAdapter<T>(Sink);
  }

  private sealed class SinkAdapter<T>(FingerprintedSink<T> sink)
    : IStorageAdapter<IEnumerable<T>>,
      ISupportsStreamingSink<T>,
      ISupportsFingerprint
    where T : notnull
  {
    public StorageTraits Traits { get; } = new() { IsTransactional = true };

    public IFlowSink<T> OpenStreamingSink() => sink;

    public FlowIO<string> Fingerprint() => FlowIO.Pure($"v{sink.Version}");

    public FlowIO<IEnumerable<T>> Load() => FlowIO.Pure<IEnumerable<T>>(sink.Stored);

    public FlowIO<FlowUnit> Save(IEnumerable<T> data) =>
      FlowIO.Fail<FlowUnit>(
        new RuntimeError.External("SinkAdapter.Save", new InvalidOperationException("sink only"))
      );

    public FlowIO<bool> Exists() => FlowIO.Pure(true);

    public FlowIO<ValidationResult> ProbeSample(int sampleSize) =>
      FlowIO.Pure(ValidationResult.Success());

    public FlowIO<ValidationResult> ProbeAllRows() => FlowIO.Pure(ValidationResult.Success());

    public FlowIO<ValidationResult> ProbeWriteTarget() => FlowIO.Pure(ValidationResult.Success());
  }
}
