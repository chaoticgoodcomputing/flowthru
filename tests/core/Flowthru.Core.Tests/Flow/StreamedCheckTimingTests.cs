using Flowthru.Caching;
using Flowthru.Core.Tests.Storage;
using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;
using Flowthru.Data.Storage;
using Flowthru.Flow;
using Flowthru.Prelude;
using Flowthru.State;
using Flowthru.Tests.Kits.Catalog;
using Flowthru.Validation.Runtime;

namespace Flowthru.Core.Tests.Flow;

/// <summary>
/// Streamed paths run the timings the eager path runs: a streamed
/// transfer judges what its target stores after the stream (<c>AfterWrite</c>),
/// and a read through <c>.AsStream()</c> judges each row as it's pulled
/// (<c>BeforeRead</c>), using the check cache like an eager read.
/// </summary>
[TestFixture]
[Category("Flow")]
public class StreamedCheckTimingTests
{
  private string _dir = null!;

  [SetUp]
  public void SetUp()
  {
    _dir = Path.Combine(Path.GetTempPath(), $"flowthru-streamed-timings-{Guid.NewGuid():N}");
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
    new() { Id = 3, Name = "" },
    new() { Id = 4, Name = "delta" },
  ];

  private static RuntimeError.CheckFailed CheckFailure(FlowResult result) =>
    (RuntimeError.CheckFailed)
      (
        (RuntimeError.StepFailed)result.StepResults.OfType<StepResult.Failed>().Single().Error
      ).Cause;

  private static MarkLedger MarkedInvalid(string itemLabel)
  {
    var cache = new MarkLedger();
    cache.MarkInvalid(
      itemLabel,
      Flowthru.Core.Tests.Caching.TestMarks.Failed(
        "earlier-check",
        "earlier check",
        "it failed before"
      )
    );
    return cache;
  }

  // ── AfterWrite on a streamed transfer ──────────────────────────────────

  private async Task<IItem<IEnumerable<TestRow>>> Source()
  {
    var source = TestItems.Bind(
      Item.Of<IEnumerable<TestRow>>("orders")
        .Streamable()
        .Bind(b => b.Json().AtPath(Path.Combine(_dir, "orders.json")))
    );
    await source.Save(Rows).Run();
    return source;
  }

  private static IItem<IEnumerable<TestRow>> Target(
    AppendingStore<TestRow> store,
    BindingTraits traits,
    Func<
      ItemAnchor<IEnumerable<TestRow>, SingleEnvironment>,
      ItemAnchor<IEnumerable<TestRow>, SingleEnvironment>
    > checks
  ) =>
    new TargetCatalog().Bind(
      checks(Item.Of<IEnumerable<TestRow>>("warehouse"))
        .StreamingSink()
        .Bind(_ => new AppendingBinding<TestRow>(store, traits))
    );

  private static readonly BindingTraits Appending = new() { WriteMode = WriteMode.Append };

  [Test]
  public async Task AnAppendingTarget_JudgesWhatItStores_AfterTheStream()
  {
    // The stream alone holds four rows (passes BeforeWrite); with the row
    // already stored, the target holds five.
    var store = new AppendingStore<TestRow>([new() { Id = 0, Name = "kept" }]);
    var target = Target(
      store,
      Appending,
      a => a.Check(condition: r => r.RowCount().MustBeLessOrEqualTo(4), label: "at most four rows")
    );
    var cache = new CheckCache(CacheManifest.Empty);
    var marks = new MarkLedger();
    var source = await Source();

    var result = await FlowBuilder
      .CreateFlow("transfer", p => p.AddBulkTransfer(source, target))
      .RunWith(cache, marks);

    var failure = CheckFailure(result);
    Assert.That(failure.CheckLabel, Is.EqualTo("at most four rows"));
    Assert.That(failure.Timing, Is.EqualTo(CheckAt.AfterWrite));
    // An unstaged write stays in the store, marked invalid.
    Assert.That(store.Stored, Has.Count.EqualTo(5));
    Assert.That(
      marks.InvalidMark("warehouse")?.Earliest().Value.CheckLabel,
      Is.EqualTo("at most four rows")
    );
  }

  [Test]
  public async Task AnAppendingTargetThatPasses_RecordsItsOutcome_AndLiftsTheMark()
  {
    var store = new AppendingStore<TestRow>([]);
    var target = Target(
      store,
      Appending,
      a => a.Check(condition: r => r.RowCount().MustBeLessOrEqualTo(4), label: "at most four rows")
    );
    var cache = new CheckCache(CacheManifest.Empty);
    var marks = MarkedInvalid("warehouse");
    var source = await Source();

    var result = await FlowBuilder
      .CreateFlow("transfer", p => p.AddBulkTransfer(source, target))
      .RunWith(cache, marks);

    Assert.That(result.IsSuccess, Is.True, result.FirstFailure?.Error.Message);
    Assert.That(marks.InvalidMark("warehouse"), Is.Null);
    var recorded = cache.ApplyTo(CacheManifest.Empty).Items["warehouse"].Checks;
    Assert.That(recorded["at-most-four-rows"].Outcome, Is.EqualTo(CheckOutcome.Passed));
    Assert.That(recorded["at-most-four-rows"].ItemFingerprint, Is.EqualTo("v1"));
  }

  [Test]
  public async Task AnExplicitAfterWriteCheck_RunsOnALosslessTarget()
  {
    var store = new AppendingStore<TestRow>([new() { Id = 0, Name = "kept" }]);
    var target = Target(
      store,
      BindingTraits.Default,
      a =>
        a.Check(
          condition: r => r.RowCount().MustBeLessOrEqualTo(4),
          label: "at most four rows",
          at: CheckAt.AfterWrite
        )
    );
    var source = await Source();

    var result = await FlowBuilder
      .CreateFlow("transfer", p => p.AddBulkTransfer(source, target))
      .RunAsync();

    Assert.That(CheckFailure(result).Timing, Is.EqualTo(CheckAt.AfterWrite));
  }

  // ── BeforeRead on .AsStream() ──────────────────────────────────────────

  private async Task<IItem<IEnumerable<TestRow>>> Declared(
    Func<
      ItemAnchor<IEnumerable<TestRow>, SingleEnvironment>,
      ItemAnchor<IEnumerable<TestRow>, SingleEnvironment>
    > checks
  )
  {
    var path = Path.Combine(_dir, "orders.json");
    await TestItems
      .Bind(Item.Of<IEnumerable<TestRow>>("seed").Bind(b => b.Json().AtPath(path)))
      .Save(Rows)
      .Run();
    return new SourceCatalog().Bind(
      checks(Item.Of<IEnumerable<TestRow>>("orders")).Streamable().Bind(b => b.Json().AtPath(path))
    );
  }

  [Test]
  public async Task AStreamedRead_JudgesEachRow_AndStopsAtTheFirstBadOne()
  {
    var orders = await Declared(a =>
      a.CheckEach(
        condition: r => r.Name.Length > 0,
        label: "names should not be blank",
        at: CheckAt.BeforeRead
      )
    );
    var sink = new CollectingSink<TestRow>(batchSize: 1);

    var result = await FlowBuilder
      .CreateFlow("load", p => p.AddBulkLoad(orders.AsStream(), sink))
      .RunAsync();

    var failure = CheckFailure(result);
    Assert.That(failure.ItemLabel, Is.EqualTo("orders"));
    Assert.That(failure.CheckLabel, Is.EqualTo("names should not be blank"));
    Assert.That(failure.Timing, Is.EqualTo(CheckAt.BeforeRead));
    // The bad row never reaches the consumer, and the consumer never completes.
    Assert.That(sink.Rows.Select(r => r.Id), Is.EqualTo(new[] { 1, 2 }));
    Assert.That(sink.Completed, Is.False);
  }

  [Test]
  public async Task AStreamedRead_InAStepThatStagesItsOutputs_SettlesDatasetChecks_AtTheEndOfTheStream()
  {
    var orders = await Declared(a =>
      a.Check(
        condition: r => r.RowCount().MustBeGreaterThan(10),
        label: "should hold many rows",
        at: CheckAt.BeforeRead
      )
    );

    // A step whose outputs all stage.
    var step = new StepRun(TestRuns.With(), outputsStaged: true, redirectsToStaging: false);
    var loaded = await ((IRunItem<FlowSource<TestRow>>)orders.AsStream()).Load(step).Run();
    var source = ((EffResult<FlowSource<TestRow>>.Success)loaded).Value;
    var counted = await source.Compile().Fold(0, (n, _) => n + 1).Run();

    Assert.That(counted, Is.InstanceOf<EffResult<int>.Failure>());
    Assert.That(
      ((EffResult<int>.Failure)counted).Error,
      Is.InstanceOf<RuntimeError.CheckFailed>()
        .With.Property(nameof(RuntimeError.CheckFailed.CheckLabel))
        .EqualTo("should hold many rows")
    );
  }

  [Test]
  public async Task AStreamedRead_InAStepThatDoesntStage_LeavesDatasetChecksOut_AndKeepsRowChecks()
  {
    var orders = await Declared(a =>
      a.Check(condition: r => r.RowCount().MustBeGreaterThan(10), label: "should hold many rows")
        .CheckEach(condition: r => r.Id < 3, label: "ids should be small")
    );
    var sink = new CollectingSink<TestRow>(batchSize: 10);

    var result = await FlowBuilder
      .CreateFlow("load", p => p.AddBulkLoad(orders.AsStream(), sink))
      .RunAsync();

    Assert.That(CheckFailure(result).CheckLabel, Is.EqualTo("ids should be small"));
  }

  [Test]
  public async Task AnExplicitBeforeReadDatasetCheck_OnAStreamedReadThatCantStage_FailsPreFlight()
  {
    var orders = await Declared(a =>
      a.Check(
        condition: r => r.RowCount().MustBeGreaterThan(10),
        label: "should hold many rows",
        at: CheckAt.BeforeRead
      )
    );
    var flow = FlowBuilder.CreateFlow(
      "load",
      p => p.AddBulkLoad(orders.AsStream(), new CollectingSink<TestRow>(batchSize: 10))
    );

    var errors = Flowthru
      .Validation.PreFlight.CheckHonoringPreFlight.Check(flow)
      .OfType<Validated<Flowthru.Validation.PreFlight.PreFlightError, FlowUnit>.Invalid>()
      .SelectMany(i => i.Errors)
      .ToList();

    Assert.That(errors, Has.Count.EqualTo(1));
    var error = (Flowthru.Validation.PreFlight.PreFlightError.CheckUnhonorable)errors[0];
    Assert.That(error.CheckLabel, Is.EqualTo("should hold many rows"));
    Assert.That(error.Timing, Is.EqualTo(CheckAt.BeforeRead));
    Assert.That(error.Message, Does.Contain(".AsStream()").And.Contain("stages its writes"));
  }

  [Test]
  public async Task TheMatrix_NarrowsAnAutoDatasetCheck_OnAStreamedRead_AndMarksAnExplicitOne()
  {
    var orders = await Declared(a =>
      a.Check(condition: r => r.RowCount().MustBeGreaterThan(10), label: "auto rows")
        .Check(
          condition: r => r.RowCount().MustBeGreaterThan(10),
          label: "explicit rows",
          at: CheckAt.BeforeRead
        )
    );
    var flow = FlowBuilder.CreateFlow(
      "load",
      p => p.AddBulkLoad(orders.AsStream(), new CollectingSink<TestRow>(batchSize: 10))
    );

    var rows = CheckMatrix.Of(flow);
    var auto = rows.Single(r => r.CheckLabel == "auto rows");
    var explicitRow = rows.Single(r => r.CheckLabel == "explicit rows");

    Assert.That(auto.Path, Is.InstanceOf<AccessPath.Streamed>());
    Assert.That(auto.Resolved.At & CheckAt.BeforeRead, Is.EqualTo(CheckTimings.None));
    Assert.That(auto.Resolved.Unhonored, Is.EqualTo(CheckTimings.None));
    Assert.That(explicitRow.Resolved.Unhonored, Is.EqualTo(CheckAt.BeforeRead));
    Assert.That(
      CheckMatrix.Render(rows),
      Does.Contain("orders (not written by the flows; read streamed)")
        .And.Contain("explicit rows: BeforeRead not run")
    );
  }

  [Test]
  public async Task ADryRun_ListsHowTheStepsViewsHonorChecks()
  {
    var orders = await Declared(a =>
      a.Check(condition: r => r.RowCount().MustBeGreaterThan(10), label: "should hold many rows")
    );
    var flow = FlowBuilder.CreateFlow(
      "load",
      p => p.AddBulkLoad(orders.AsStream(), new CollectingSink<TestRow>(batchSize: 10))
    );

    var result = await flow.RunAsync(new ExecutionOptions { DryRun = DryRunOption.On });

    var skipped = (StepResult.Skipped)result.StepResults.Single();
    Assert.That(
      skipped.Reason,
      Does.Contain("orders (streamed): 'should hold many rows' at BeforeRead: not run")
    );
  }

  [Test]
  public async Task AStreamedReadThatPasses_RecordsItsOutcomes_AndAReadAgainReusesThem()
  {
    var orders = await Declared(a =>
      a.CheckEach(condition: r => r.Id > 0, label: "ids should be positive", at: CheckAt.BeforeRead)
    );
    var cache = new CheckCache(CacheManifest.Empty);
    var marks = new MarkLedger();
    var sink = new CollectingSink<TestRow>(batchSize: 10);

    var result = await FlowBuilder
      .CreateFlow("load", p => p.AddBulkLoad(orders.AsStream(), sink))
      .RunWith(cache, marks);

    Assert.That(result.IsSuccess, Is.True, result.FirstFailure?.Error.Message);
    Assert.That(sink.Rows, Has.Count.EqualTo(Rows.Length));
    var recorded = cache.ApplyTo(CacheManifest.Empty).Items["orders"].Checks;
    Assert.That(recorded["ids-should-be-positive"].Outcome, Is.EqualTo(CheckOutcome.Passed));
    Assert.That(recorded["ids-should-be-positive"].ItemFingerprint, Is.Not.Null);
  }

  [Test]
  public async Task AStreamedRead_ReusesACachedPass_InsteadOfJudgingAgain()
  {
    // The rows fail the check, but a pass is recorded against what's stored:
    // the read trusts the cache, as an eager read does.
    var orders = await Declared(a =>
      a.CheckEach(
        condition: r => r.Name.Length > 0,
        label: "names should not be blank",
        at: CheckAt.BeforeRead
      )
    );
    var declared = (Item<IEnumerable<TestRow>>)orders;
    var cache = new CheckCache(CacheManifest.Empty);
    var marks = new MarkLedger();
    cache.Record(
      "orders",
      declared.Checks[0].Id,
      declared.Checks[0].DefinitionHash,
      await declared.FingerprintAsync(CancellationToken.None),
      CheckOutcome.Passed
    );
    var sink = new CollectingSink<TestRow>(batchSize: 10);

    var result = await FlowBuilder
      .CreateFlow("load", p => p.AddBulkLoad(orders.AsStream(), sink))
      .RunWith(cache, marks);

    Assert.That(result.IsSuccess, Is.True, result.FirstFailure?.Error.Message);
    Assert.That(sink.Rows, Has.Count.EqualTo(Rows.Length));
  }

  // ── Fixtures ───────────────────────────────────────────────────────────

  private sealed class TargetCatalog : CatalogAbstract
  {
    public IItem<IEnumerable<TestRow>> Bind<TFormat, TMedium>(
      ItemAnchor<IEnumerable<TestRow>, SingleEnvironment, TFormat, TMedium> anchor
    )
      where TFormat : class
      where TMedium : class => Declare(anchor, "Warehouse");
  }

  private sealed class SourceCatalog : CatalogAbstract
  {
    public IItem<IEnumerable<TestRow>> Bind<TFormat, TMedium>(
      ItemAnchor<IEnumerable<TestRow>, SingleEnvironment, TFormat, TMedium> anchor
    )
      where TFormat : class
      where TMedium : class => Declare(anchor, "Orders");
  }

  private sealed class CollectingSink<T>(int batchSize) : IFlowSink<T>
  {
    public List<T> Rows { get; } = [];
    public bool Completed { get; private set; }
    public int BatchSize => batchSize;

    public FlowIO<FlowUnit> Open() => FlowIO.Pure(FlowUnit.Default);

    public FlowIO<FlowUnit> WriteBatch(IReadOnlyList<T> batch) =>
      FlowIO.Lift(() =>
      {
        Rows.AddRange(batch);
        return FlowUnit.Default;
      });

    public FlowIO<FlowUnit> Complete() =>
      FlowIO.Lift(() =>
      {
        Completed = true;
        return FlowUnit.Default;
      });

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
  }

  /// <summary>
  /// A store a streaming sink appends to on commit, with a fingerprint that
  /// changes on every committed stream.
  /// </summary>
  private sealed class AppendingStore<T>(List<T> stored) : IFlowSink<T>
  {
    private readonly List<T> _pending = [];

    public List<T> Stored { get; } = stored;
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
        Stored.AddRange(_pending);
        Version++;
        return FlowUnit.Default;
      });

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
  }

  private sealed record AppendingBinding<T>(AppendingStore<T> Store, BindingTraits StoreTraits)
    : StoreBinding<IEnumerable<T>, AppendingBinding<T>>,
      IStreamingSinkBinding<T>,
      IWritableMedium
    where T : notnull
  {
    protected override AppendingBinding<T> Self => this;

    public override string Format => "sink";

    public override BindingTraits Traits => StoreTraits;

    public override IReadOnlyDictionary<string, string> Values { get; } =
      new Dictionary<string, string>();

    public override IReadOnlyList<string> AcceptedKeys => [];

    public override AppendingBinding<T> WithValues(IReadOnlyDictionary<string, string> values) =>
      this;

    public override IStorageAdapter<IEnumerable<T>> CreateAdapter(BindingContext context) =>
      new StoreAdapter<T>(Store);

    public ISupportsStreamingSink<T> CreateStreamingSink(BindingContext context) =>
      new StoreAdapter<T>(Store);
  }

  private sealed class StoreAdapter<T>(AppendingStore<T> store)
    : IStorageAdapter<IEnumerable<T>>,
      ISupportsStreamingSink<T>,
      ISupportsFingerprint
    where T : notnull
  {
    public StorageTraits Traits { get; } = new();

    public IFlowSink<T> OpenStreamingSink() => store;

    public FlowIO<string> Fingerprint() => FlowIO.Pure($"v{store.Version}");

    public FlowIO<IEnumerable<T>> Load() => FlowIO.Pure<IEnumerable<T>>(store.Stored.ToArray());

    public FlowIO<FlowUnit> Save(IEnumerable<T> data) =>
      FlowIO.Fail<FlowUnit>(
        new RuntimeError.External("StoreAdapter.Save", new InvalidOperationException("sink only"))
      );

    public FlowIO<bool> Exists() => FlowIO.Pure(true);

    public FlowIO<ValidationResult> ProbeSample(int sampleSize) =>
      FlowIO.Pure(ValidationResult.Success());

    public FlowIO<ValidationResult> ProbeAllRows() => FlowIO.Pure(ValidationResult.Success());

    public FlowIO<ValidationResult> ProbeWriteTarget() => FlowIO.Pure(ValidationResult.Success());
  }
}
