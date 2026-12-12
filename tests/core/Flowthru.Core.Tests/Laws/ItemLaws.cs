using Flowthru.Core.Tests.Flow;
using Flowthru.Core.Tests.Storage;
using Flowthru.Data.Catalog;
using Flowthru.Data.Catalog.Configuration;
using Flowthru.Data.Quality;
using Flowthru.Prelude;
using Flowthru.Tests.Kits;
using Flowthru.Tests.Kits.Catalog;
using Microsoft.Extensions.Configuration;

namespace Flowthru.Core.Tests.Laws;

/// <summary>Runs <see cref="IItemLaws{T}"/> against a declared JSON file <see cref="Item{T}"/>.</summary>
[LawsSubject(typeof(Item<>))]
[TestFixture]
public class JsonItemLaws : IItemLaws<IEnumerable<TestRow>>
{
  private string _dir = null!;

  [SetUp]
  public void SetUp() => _dir = LawFixtures.FreshDirectory();

  [TearDown]
  public void TearDown() => LawFixtures.Delete(_dir);

  protected override IItem<IEnumerable<TestRow>> CreateItem() => LawFixtures.DeclaredJson(_dir);

  protected override async Task StoreSample(IItem<IEnumerable<TestRow>> item) =>
    await Ok(item.Save(LawFixtures.Rows));

  protected override object? SampleObserved => LawFixtures.Rows;

  protected override Task<object?> Observe(IEnumerable<TestRow> loaded) =>
    Task.FromResult<object?>(loaded.ToList());
}

/// <summary>Runs <see cref="IItemLaws{T}"/> against a memory <see cref="Item{T}"/>.</summary>
[LawsSubject(typeof(Item<>))]
[TestFixture]
public class MemoryItemLaws : IItemLaws<int>
{
  protected override IItem<int> CreateItem() => TestItems.Memory<int>("Count");

  protected override async Task StoreSample(IItem<int> item) => await Ok(item.Save(42));

  protected override object? SampleObserved => 42;
}

/// <summary>Runs <see cref="IItemLaws{T}"/> against the streaming view, <c>item.AsStream()</c>.</summary>
[LawsSubject(typeof(StreamingItem<>))]
[TestFixture]
public class StreamingItemLaws : IItemLaws<FlowSource<TestRow>>
{
  private string _dir = null!;
  private IItem<IEnumerable<TestRow>> _origin = null!;

  [SetUp]
  public void SetUp() => _dir = LawFixtures.FreshDirectory();

  [TearDown]
  public void TearDown() => LawFixtures.Delete(_dir);

  protected override IItem<FlowSource<TestRow>> CreateItem()
  {
    _origin = LawFixtures.DeclaredJson(_dir);
    return _origin.AsStream();
  }

  protected override IItem? OriginOf(IItem item) => _origin;

  protected override AccessPath ExpectedPath => new AccessPath.Streamed();

  protected override async Task StoreSample(IItem<FlowSource<TestRow>> item) =>
    await Ok(_origin.Save(LawFixtures.Rows));

  protected override object? SampleObserved => LawFixtures.Rows;

  protected override Task<object?> Observe(FlowSource<TestRow> loaded) =>
    LawFixtures.Collect(loaded);
}

/// <summary>Runs <see cref="IItemLaws"/> against the in-place view, <c>item.InPlace()</c>.</summary>
[LawsSubject(typeof(InPlaceView<>))]
[TestFixture]
public class InPlaceViewLaws : IItemLaws
{
  private string _dir = null!;
  private IItem<IEnumerable<TestRow>> _origin = null!;

  [SetUp]
  public void SetUp() => _dir = LawFixtures.FreshDirectory();

  [TearDown]
  public void TearDown() => LawFixtures.Delete(_dir);

  protected override IItem CreateItem()
  {
    _origin = LawFixtures.DeclaredJson(_dir);
    return _origin.InPlace();
  }

  protected override Type ExpectedDataType => typeof(InPlaceView<IEnumerable<TestRow>>);

  protected override IItem? OriginOf(IItem item) => _origin;

  protected override AccessPath ExpectedPath => new AccessPath.InPlace();

  protected override async Task StoreSample(IItem item) => await Ok(_origin.Save(LawFixtures.Rows));
}

/// <summary>Runs <see cref="IItemLaws{T}"/> against a bulk transfer's source endpoint.</summary>
[LawsSubject(typeof(BulkTransferSourceItem<>))]
[TestFixture]
public class BulkTransferSourceItemLaws : IItemLaws<FlowSource<TestRow>>
{
  private string _dir = null!;
  private IItem<IEnumerable<TestRow>> _origin = null!;

  [SetUp]
  public void SetUp() => _dir = LawFixtures.FreshDirectory();

  [TearDown]
  public void TearDown() => LawFixtures.Delete(_dir);

  protected override IItem<FlowSource<TestRow>> CreateItem()
  {
    _origin = LawFixtures.DeclaredJson(_dir);
    return new BulkTransferSourceItem<TestRow>(_origin, LawFixtures.Streaming());
  }

  protected override IItem? OriginOf(IItem item) => _origin;

  protected override AccessPath ExpectedPath => new AccessPath.Streamed();

  protected override async Task StoreSample(IItem<FlowSource<TestRow>> item) =>
    await Ok(_origin.Save(LawFixtures.Rows));

  protected override object? SampleObserved => LawFixtures.Rows;

  protected override Task<object?> Observe(FlowSource<TestRow> loaded) =>
    LawFixtures.Collect(loaded);
}

/// <summary>
/// Runs <see cref="IItemLaws{T}"/> against a bulk transfer's target
/// endpoint, which is written through and read through its origin.
/// </summary>
[LawsSubject(typeof(BulkTransferTargetItem<>))]
[TestFixture]
public class BulkTransferTargetItemLaws : IItemLaws<FlowSource<TestRow>>
{
  private string _dir = null!;
  private IItem<IEnumerable<TestRow>> _origin = null!;

  [SetUp]
  public void SetUp() => _dir = LawFixtures.FreshDirectory();

  [TearDown]
  public void TearDown() => LawFixtures.Delete(_dir);

  protected override IItem<FlowSource<TestRow>> CreateItem()
  {
    _origin = LawFixtures.DeclaredJson(_dir);
    var source = TestItems.Bind(
      Item.Of<IEnumerable<TestRow>>("Source")
        .Bind(b => b.Json().AtPath(Path.Combine(_dir, "source.json")))
    );
    return new BulkTransferTargetItem<TestRow>(_origin, source, LawFixtures.Streaming());
  }

  protected override IItem? OriginOf(IItem item) => _origin;

  protected override AccessPath ExpectedPath => new AccessPath.Streamed();

  protected override bool Readable => false;

  protected override async Task StoreSample(IItem<FlowSource<TestRow>> item) =>
    await Ok(_origin.Save(LawFixtures.Rows));

  protected override object? SampleObserved => LawFixtures.Rows;
}

/// <summary>Runs <see cref="IItemLaws{T}"/> against the write-through item of a streaming load.</summary>
[LawsSubject(typeof(FlowSinkItem<>))]
[TestFixture]
public class FlowSinkItemLaws : IItemLaws<FlowSource<int>>
{
  protected override IItem<FlowSource<int>> CreateItem() =>
    new FlowSinkItem<int>("Sink", new AddBulkTransferTests.RecordingSink<int>(batchSize: 2));

  protected override bool HasStoredState => false;

  protected override bool Readable => false;

  protected override bool ValidatesStoredData => false;

  protected override async Task StoreSample(IItem<FlowSource<int>> item) =>
    await Ok(item.Save(FlowSource.FromEnumerable(new[] { 1, 2, 3 })));

  protected override object? SampleObserved => null;
}

/// <summary>Runs <see cref="IItemLaws{T}"/> against a configuration item.</summary>
[LawsSubject(typeof(ConfigurationItem<>))]
[TestFixture]
public class ConfigurationItemLaws : IItemLaws<LawSettings>
{
  private IConfigurationRoot _root = null!;

  protected override IItem<LawSettings> CreateItem()
  {
    _root = LawFixtures.Configuration();
    return LawFixtures.ConfigurationItem(_root);
  }

  protected override Task StoreSample(IItem<LawSettings> item)
  {
    LawFixtures.StoreSettings(_root);
    return Task.CompletedTask;
  }

  protected override object? SampleObserved => (true, 3);

  protected override Task<object?> Observe(LawSettings loaded) =>
    Task.FromResult<object?>((loaded.Enabled, loaded.Retries));
}
