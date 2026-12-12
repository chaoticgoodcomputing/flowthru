using Flowthru.Core.Tests.Storage;
using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;
using Flowthru.Data.Storage;
using Flowthru.Flow;
using Flowthru.Prelude;
using Flowthru.Tests.Kits.Catalog;
using Flowthru.Validation.Runtime;

namespace Flowthru.Core.Tests.Flow;

/// <summary>
/// The streaming mode of <c>BeforeWrite</c>: when a transfer streams
/// into a target, its row checks judge each row as it arrives, its dataset
/// metrics settle at the end of the stream, and a failure rolls the sink back.
/// </summary>
[TestFixture]
[Category("Flow")]
public class StreamingCheckTests
{
  private string _tempDir = null!;

  [SetUp]
  public void SetUp()
  {
    _tempDir = Path.Combine(Path.GetTempPath(), $"flowthru-streaming-checks-{Guid.NewGuid():N}");
    Directory.CreateDirectory(_tempDir);
  }

  [TearDown]
  public void TearDown()
  {
    if (Directory.Exists(_tempDir))
      Directory.Delete(_tempDir, recursive: true);
  }

  private static readonly TestRow[] Rows =
  [
    new() { Id = 1, Name = "alpha" },
    new() { Id = 2, Name = "" },
    new() { Id = 3, Name = "gamma" },
    new() { Id = 3, Name = "delta" },
  ];

  private async Task<(FlowResult Result, TransactionalSink<TestRow> Sink)> Transfer(
    Func<
      ItemAnchor<IEnumerable<TestRow>, SingleEnvironment>,
      ItemAnchor<IEnumerable<TestRow>, SingleEnvironment>
    > checks,
    ObservationLog? observations = null
  )
  {
    var source = TestItems.Bind(
      Item.Of<IEnumerable<TestRow>>("orders")
        .Streamable()
        .Bind(b => b.Json().AtPath(Path.Combine(_tempDir, "orders.json")))
    );
    await source.Save(Rows).Run();
    var sink = new TransactionalSink<TestRow>(batchSize: 1);
    var target = new TargetCatalog().Bind(
      checks(Item.Of<IEnumerable<TestRow>>("warehouse"))
        .StreamingSink()
        .Bind(_ => new SinkBinding<TestRow>(sink))
    );
    var flow = FlowBuilder.CreateFlow("transfer", p => p.AddBulkTransfer(source, target));
    var run = TestRuns.For(flow);
    var result = await new ParallelFlowScheduler().ExecuteAsync(
      flow,
      run,
      ExecutionOptions.Default
    );
    if (observations is not null)
      observations.Add(run.Observations.All);
    return (result, sink);
  }

  private static RuntimeError.CheckFailed CheckFailure(FlowResult result) =>
    (RuntimeError.CheckFailed)
      (
        (RuntimeError.StepFailed)result.StepResults.OfType<StepResult.Failed>().Single().Error
      ).Cause;

  [Test]
  public async Task ARowCheck_StopsTheStreamAtTheFirstBadRow_AndTheSinkRollsBack()
  {
    var (result, sink) = await Transfer(a =>
      a.CheckEach(condition: r => r.Name.Length > 0, label: "names should not be blank")
    );

    var failure = CheckFailure(result);
    Assert.That(failure.CheckLabel, Is.EqualTo("names should not be blank"));
    Assert.That(failure.Timing, Is.EqualTo(CheckAt.BeforeWrite));
    Assert.That(sink.Written.Select(r => r.Id), Is.EqualTo(new[] { 1 }));
    Assert.That(sink.Committed, Is.False);
    Assert.That(sink.RolledBack, Is.True);
  }

  [Test]
  public async Task ADatasetCheck_SettlesAtTheEndOfTheStream_AndTheSinkRollsBack()
  {
    var (result, sink) = await Transfer(a =>
      a.Check(condition: r => r.DuplicateValues(o => o.Id).MustBe(0), label: "ids should be unique")
    );

    Assert.That(CheckFailure(result).CheckLabel, Is.EqualTo("ids should be unique"));
    Assert.That(sink.Written, Has.Count.EqualTo(Rows.Length));
    Assert.That(sink.Committed, Is.False);
    Assert.That(sink.RolledBack, Is.True);
  }

  [Test]
  public async Task PassingChecks_LetTheStreamCommit()
  {
    var (result, sink) = await Transfer(a =>
      a.CheckEach(condition: r => r.Id > 0, label: "ids should be positive")
        .Check(condition: r => r.RowCount().MustBe(4), label: "every row should arrive")
    );

    Assert.That(result.IsSuccess, Is.True);
    Assert.That(sink.Committed, Is.True);
    Assert.That(sink.RolledBack, Is.False);
  }

  [Test]
  public async Task Observations_RunOnASeparateReadAfterTheStream()
  {
    // A metric can't read a stream, so it reads what was stored.
    var log = new ObservationLog();
    var (result, sink) = await Transfer(
      a => a.Observe(metric: rows => rows.Count(), label: "row count"),
      log
    );
    Assert.That(result.IsSuccess, Is.True, result.FirstFailure?.Error.Message);
    Assert.That(sink.Committed, Is.True);

    var observed = log.All.Single();
    Assert.That(observed.ItemLabel, Is.EqualTo("warehouse"));
    Assert.That(observed.Value, Is.EqualTo(Rows.Length));
  }

  private sealed class TargetCatalog : CatalogAbstract
  {
    public IItem<IEnumerable<TestRow>> Bind<TFormat, TMedium>(
      ItemAnchor<IEnumerable<TestRow>, SingleEnvironment, TFormat, TMedium> anchor
    )
      where TFormat : class
      where TMedium : class => Declare(anchor, "Warehouse");
  }

  private sealed record SinkBinding<T>(TransactionalSink<T> Sink)
    : StoreBinding<IEnumerable<T>, SinkBinding<T>>,
      IStreamingSinkBinding<T>,
      IWritableMedium
    where T : notnull
  {
    protected override SinkBinding<T> Self => this;

    public override string Format => "sink";

    public override IReadOnlyDictionary<string, string> Values { get; } =
      new Dictionary<string, string>();

    public override IReadOnlyList<string> AcceptedKeys => [];

    public override SinkBinding<T> WithValues(IReadOnlyDictionary<string, string> values) => this;

    public override IStorageAdapter<IEnumerable<T>> CreateAdapter(BindingContext context) =>
      new SinkAdapter<T>(Sink);

    public ISupportsStreamingSink<T> CreateStreamingSink(BindingContext context) =>
      new SinkAdapter<T>(Sink);
  }

  private sealed class SinkAdapter<T>(TransactionalSink<T> sink)
    : IStorageAdapter<IEnumerable<T>>,
      ISupportsStreamingSink<T>
    where T : notnull
  {
    public StorageTraits Traits { get; } = new();

    public IFlowSink<T> OpenStreamingSink() => sink;

    public FlowIO<IEnumerable<T>> Load() => FlowIO.Pure<IEnumerable<T>>(sink.Written);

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

  /// <summary>A sink that commits on completion and rolls back if disposed first.</summary>
  private sealed class TransactionalSink<T>(int batchSize) : IFlowSink<T>
  {
    public List<T> Written { get; } = [];
    public bool Committed { get; private set; }
    public bool RolledBack { get; private set; }
    public int BatchSize => batchSize;

    public FlowIO<FlowUnit> Open() => FlowIO.Pure(FlowUnit.Default);

    public FlowIO<FlowUnit> WriteBatch(IReadOnlyList<T> batch) =>
      FlowIO.Lift(() =>
      {
        Written.AddRange(batch);
        return FlowUnit.Default;
      });

    public FlowIO<FlowUnit> Complete() =>
      FlowIO.Lift(() =>
      {
        Committed = true;
        return FlowUnit.Default;
      });

    public ValueTask DisposeAsync()
    {
      RolledBack = !Committed;
      return ValueTask.CompletedTask;
    }
  }
}
