using Flowthru.Data.Catalog;
using Flowthru.Data.Storage;
using Flowthru.Data.Storage.Parquet;
using Flowthru.Data.Storage.S3;
using Flowthru.Data.Storage.S3.Local;
using Flowthru.Extensions.DuckDB.Tests.Fixtures;
using Flowthru.Hosting;
using Flowthru.Prelude;
using Flowthru.Step.DuckDb;
using Flowthru.Tests.Kits.Catalog;
using Flowthru.Validation.Runtime;
using Microsoft.Extensions.DependencyInjection;
using SysIO = System.IO;

namespace Flowthru.Extensions.DuckDB.Tests;

/// <summary>
/// Pins the rule for engine transforms: the <c>s3:read</c>
/// concurrency cap is a <em>medium</em> property, inherited by any step
/// through ordinary item wiring — a DuckDB transform whose endpoint
/// items are S3-backed picks up the cap via
/// <see cref="ConflictKeys.Of"/> with no DuckDB-specific plumbing, the
/// same way an ordinary load step does. Runs fully offline over the
/// file-backed gateway stub; the conflict relation is wire-up data, not
/// I/O.
/// </summary>
[TestFixture]
[Category("DuckDB")]
public class DuckDbS3ConflictKeyTests
{
  private string _root = null!;
  private readonly List<ServiceProvider> _providers = [];

  [SetUp]
  public void SetUp()
  {
    _root = SysIO.Path.Combine(
      SysIO.Path.GetTempPath(),
      $"flowthru-duckdb-s3keys-{Guid.NewGuid():N}"
    );
    SysIO.Directory.CreateDirectory(_root);
  }

  [TearDown]
  public void TearDown()
  {
    foreach (var provider in _providers)
      provider.Dispose();
    _providers.Clear();
    if (SysIO.Directory.Exists(_root))
    {
      try
      {
        SysIO.Directory.Delete(_root, recursive: true);
      }
      catch
      { /* best effort */
      }
    }
  }

  [Test]
  public void S3BackedEndpoints_InheritTheS3ReadConflictKey_ThroughItemWiring()
  {
    var input = S3Item("s3_events", "in/events.parquet", readCapacity: 2);
    var output = S3Item("s3_sorted", "out/sorted.parquet", readCapacity: 2);

    var step = new DuckDbTransformStep<EventRow>(
      label: "sort_s3",
      sql: "SELECT * FROM s3_events",
      inputs: new[] { DuckDbInputRelation.From(input.InPlace()) },
      output: output.InPlace(),
      engine: new NullEngine()
    );

    var keys = ConflictKeys
      .Of(step)
      .Select(pair => ConflictKeys.KeyFor(pair.Dep, pair.Op))
      .ToList();

    Assert.Multiple(() =>
    {
      Assert.That(
        keys,
        Does.Contain("Read:s3:read"),
        "The S3-backed input must surface the medium's s3:read cap under the Read op."
      );
      Assert.That(
        keys,
        Does.Contain("Write:s3:read"),
        "The S3-backed output surfaces the same dependency under the Write op — a "
          + "distinct key, so bounding reads never serializes writes."
      );
      Assert.That(
        keys,
        Does.Contain($"Use:{typeof(IDuckDbEngine).FullName}"),
        "The engine's own service dependency must survive alongside the inherited keys."
      );
    });
  }

  [Test]
  public void UncappedS3Endpoints_CarryNoReadConflictKey()
  {
    // The cap is opt-in; an unbounded medium attaches no
    // dependency, so the scheduler's default behaviour is unchanged.
    var input = S3Item("s3_events", "in/events.parquet", readCapacity: int.MaxValue);
    var output = TestItems.Bind(
      Item.Of<IEnumerable<EventRow>>("sorted")
        .ByteAddressable()
        .Bind(b => b.Parquet().AtPath(SysIO.Path.Combine(_root, "sorted.parquet")))
    );

    var step = new DuckDbTransformStep<EventRow>(
      label: "sort_uncapped",
      sql: "SELECT * FROM s3_events",
      inputs: new[] { DuckDbInputRelation.From(input.InPlace()) },
      output: output.InPlace(),
      engine: new NullEngine()
    );

    var keys = ConflictKeys
      .Of(step)
      .Select(pair => ConflictKeys.KeyFor(pair.Dep, pair.Op))
      .ToList();

    Assert.That(keys, Does.Not.Contain("Read:s3:read"));
  }

  // ── Harness ─────────────────────────────────────────────────────────────

  /// <summary>
  /// An S3-backed Parquet item over the offline file-stub gateway, read with
  /// at most <paramref name="readCapacity"/> concurrent reads — the real
  /// <see cref="S3StorageMedium"/>, so the conflict-dependency wiring under
  /// test is production code, not a double.
  /// </summary>
  private IItem<IEnumerable<EventRow>> S3Item(string label, string key, int readCapacity)
  {
    var services = new ServiceCollection();
    if (readCapacity < int.MaxValue)
      services.Configure<S3Options>(o => o.MaxConcurrentReads = readCapacity);
    services.AddFlowthru(b => b.UseS3(new LocalFileS3Gateway(_root)));
    var provider = services.BuildServiceProvider();
    _providers.Add(provider);
    return TestItems.Bind(
      Item.Of<IEnumerable<EventRow>>(label)
        .ByteAddressable()
        .Bind(b => b.Parquet().OnS3("test-bucket").At(key)),
      new BindingContext(services: provider)
    );
  }

  private sealed class NullEngine : IDuckDbEngine
  {
    public int MaxConcurrency => 1;

    public string EngineVersion => "v0.0.0-test";

    public FlowIO<DuckDbTransformResult> ExecuteTransform(DuckDbTransformRequest request) =>
      FlowIO.Pure(new DuckDbTransformResult(0, Array.Empty<(string, string)>()));
  }
}
