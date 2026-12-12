using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;
using Flowthru.Data.Storage;
using Flowthru.Flow;
using Flowthru.Hosting;
using Flowthru.Prelude;
using Flowthru.State;
using Flowthru.Validation.PreFlight;
using Flowthru.Validation.Runtime;
using Microsoft.Extensions.DependencyInjection;

namespace Flowthru.Core.Tests.Validation;

/// <summary>
/// What a failed check does depends on when it runs.
/// <c>BeforeWrite</c> writes nothing, <c>AfterWrite</c> with staged writes
/// doesn't publish, <c>AfterWrite</c> without them fails the step and leaves
/// the data, <c>BeforeRead</c> stops the consumer, and pre-flight stops the
/// run. <c>--validation-depth</c> selects the pre-flight tiers.
/// </summary>
[TestFixture]
[Category("Validation")]
public class CheckTimingFlowTests
{
  public sealed record Company(string Id, decimal Rating);

  private static readonly Company[] Good = [new("C1", 0.5m), new("C2", 0.25m)];
  private static readonly Company[] Negative = [new("C1", 0.5m), new("C2", -1m)];

  // ── BeforeWrite: every output is checked before any is saved ────────────

  [Test]
  public async Task AFailedBeforeWriteCheck_OnOneOutput_WritesNoOutput()
  {
    var first = new TestStore<IEnumerable<Company>>();
    var second = new TestStore<IEnumerable<Company>>();
    var input = Declare(
      Item.Of<IEnumerable<Company>>("Input").Bind(_ => Preloaded<IEnumerable<Company>>(Good))
    );
    var passes = Declare(
      Item.Of<IEnumerable<Company>>("Passes")
        .CheckEach(condition: c => c.Rating >= 0m, label: "rating should not be negative")
        .Bind(_ => first.Binding())
    );
    var fails = Declare(
      Item.Of<IEnumerable<Company>>("Fails")
        .CheckEach(condition: c => c.Rating < 0.5m, label: "rating should be under a half")
        .Bind(_ => second.Binding())
    );
    var flow = FlowBuilder.CreateFlow(
      "main",
      p =>
        p.AddStep<IEnumerable<Company>, IEnumerable<Company>, IEnumerable<Company>>(
          "split",
          rows => (rows, rows),
          input,
          (passes, fails)
        )
    );

    var result = await flow.RunAsync();

    var failed = result.StepResults.OfType<StepResult.Failed>().Single();
    var cause = (RuntimeError.CheckFailed)((RuntimeError.StepFailed)failed.Error).Cause;
    Assert.That(cause.ItemLabel, Is.EqualTo("Fails"));
    Assert.That(cause.Timing, Is.EqualTo(CheckAt.BeforeWrite));
    Assert.That(first.Saves, Is.EqualTo(0));
    Assert.That(second.Saves, Is.EqualTo(0));
  }

  // ── AfterWrite ──────────────────────────────────────────────────────────

  /// <summary>
  /// A store whose round trip zeroes negative ratings, so a value that passes
  /// before write can fail after it.
  /// </summary>
  private static IEnumerable<Company> ClampNegatives(IEnumerable<Company> rows) =>
    rows.Select(c => c with { Rating = Math.Max(c.Rating, 0m) }).ToArray();

  private static (BuiltFlow Flow, TestStore<IEnumerable<Company>> Store) AfterWriteFlow(bool staged)
  {
    var store = new TestStore<IEnumerable<Company>>(ClampNegatives, staged, lossy: true);
    store.Seed(Good);
    var input = Declare(
      Item.Of<IEnumerable<Company>>("Input").Bind(_ => Preloaded<IEnumerable<Company>>(Negative))
    );
    var output = Declare(
      Item.Of<IEnumerable<Company>>("Output")
        // Auto: the lossy round trip adds AfterWrite to BeforeWrite.
        .CheckEach(condition: c => c.Rating != 0m, label: "rating should not be zero")
        .Bind(_ => store.Binding())
    );
    var flow = FlowBuilder.CreateFlow(
      "main",
      p => p.AddStep<IEnumerable<Company>, IEnumerable<Company>>("copy", r => r, input, output)
    );
    return (flow, store);
  }

  [Test]
  public async Task AFailedAfterWriteCheck_WithStagedWrites_DoesNotPublishTheWrite()
  {
    var (flow, store) = AfterWriteFlow(staged: true);

    var result = await flow.RunAsync();

    var failed = result.StepResults.OfType<StepResult.Failed>().Single();
    var cause = (RuntimeError.CheckFailed)((RuntimeError.StepFailed)failed.Error).Cause;
    Assert.That(cause.Timing, Is.EqualTo(CheckAt.AfterWrite));
    Assert.That(store.Stored, Is.EqualTo(Good));
    Assert.That(store.Discarded, Is.EqualTo(1));
  }

  [Test]
  public async Task ADiscardThatFails_IsLogged()
  {
    var logs = new global::Flowthru.Core.Tests.Diagnostics.CapturingLoggerProvider();
    using var services = new ServiceCollection()
      .AddSingleton(logs.CreateLogger("Flowthru"))
      .BuildServiceProvider();
    var catalog = new StandaloneCatalog().WithBindingContext(
      new BindingContext(services: services)
    );
    var store = new TestStore<IEnumerable<Company>>(ClampNegatives, staged: true, lossy: true)
    {
      FailDiscard = true,
    };
    var input = catalog.Bind(
      Item.Of<IEnumerable<Company>>("Input").Bind(_ => Preloaded<IEnumerable<Company>>(Negative)),
      "In"
    );
    var output = catalog.Bind(
      Item.Of<IEnumerable<Company>>("Output")
        .CheckEach(condition: c => c.Rating != 0m, label: "rating should not be zero")
        .Bind(_ => store.Binding()),
      "Out"
    );
    var flow = FlowBuilder.CreateFlow(
      "main",
      p => p.AddStep<IEnumerable<Company>, IEnumerable<Company>>("copy", r => r, input, output)
    );

    await flow.RunAsync();

    Assert.That(
      logs.Entries.Where(e => e.Level == Microsoft.Extensions.Logging.LogLevel.Warning)
        .Select(e => e.Message),
      Has.Some.Contains("Discarding the staged write of 'Output' failed")
    );
  }

  [Test]
  public async Task AFailedAfterWriteCheck_WithoutStagedWrites_FailsTheStep_AndLeavesTheData()
  {
    var (flow, store) = AfterWriteFlow(staged: false);
    var marks = new MarkLedger();
    var run = new RunState(
      flow.Steps.SelectMany(s => s.Outputs.Select(o => o.Label)),
      checks: null,
      marks,
      StateWriteLock.Unlocked,
      TimeProvider.System,
      Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance
    );

    var result = await new ParallelFlowScheduler().ExecuteAsync(
      flow,
      run,
      ExecutionOptions.Default
    );

    var failed = result.StepResults.OfType<StepResult.Failed>().Single();
    var cause = (RuntimeError.CheckFailed)((RuntimeError.StepFailed)failed.Error).Cause;
    Assert.That(cause.Timing, Is.EqualTo(CheckAt.AfterWrite));
    Assert.That(store.Stored, Is.EqualTo(ClampNegatives(Negative)));
    // What the host saves to the recorded metadata once the run ends.
    Assert.That(marks.InvalidityChanges().Keys, Is.EqualTo(new[] { "Output" }));
    Assert.That(marks.InvalidityChanges()["Output"].Mark, Is.Not.Null);
  }

  [Test]
  public async Task APassingAfterWriteCheck_PublishesTheStagedWrite()
  {
    var store = new TestStore<IEnumerable<Company>>(ClampNegatives, staged: true, lossy: true);
    var input = Declare(
      Item.Of<IEnumerable<Company>>("Input").Bind(_ => Preloaded<IEnumerable<Company>>(Good))
    );
    var output = Declare(
      Item.Of<IEnumerable<Company>>("Output")
        .CheckEach(condition: c => c.Rating != 0m, label: "rating should not be zero")
        .Bind(_ => store.Binding())
    );
    var flow = FlowBuilder.CreateFlow(
      "main",
      p => p.AddStep<IEnumerable<Company>, IEnumerable<Company>>("copy", r => r, input, output)
    );

    var result = await flow.RunAsync();

    Assert.That(result.IsSuccess, Is.True);
    Assert.That(store.Stored, Is.EqualTo(Good));
    Assert.That(store.Published, Is.EqualTo(1));
  }

  [Test]
  public async Task AFailedPublish_DiscardsTheStagedWritesNotYetPublished()
  {
    var first = new TestStore<IEnumerable<Company>>(ClampNegatives, staged: true, lossy: true)
    {
      FailPublish = true,
    };
    var second = new TestStore<IEnumerable<Company>>(ClampNegatives, staged: true, lossy: true);
    first.Seed(Negative);
    second.Seed(Negative);
    var input = Declare(
      Item.Of<IEnumerable<Company>>("Input").Bind(_ => Preloaded<IEnumerable<Company>>(Good))
    );
    var check = (Func<Company, bool>)(c => c.Rating != 0m);
    var a = Declare(
      Item.Of<IEnumerable<Company>>("A")
        .CheckEach(condition: check, label: "rating should not be zero")
        .Bind(_ => first.Binding())
    );
    var b = Declare(
      Item.Of<IEnumerable<Company>>("B")
        .CheckEach(condition: check, label: "rating should not be zero")
        .Bind(_ => second.Binding())
    );
    var flow = FlowBuilder.CreateFlow(
      "main",
      p =>
        p.AddStep<IEnumerable<Company>, IEnumerable<Company>, IEnumerable<Company>>(
          "split",
          rows => (rows, rows),
          input,
          (a, b)
        )
    );

    var result = await flow.RunAsync();

    Assert.That(result.IsSuccess, Is.False);
    Assert.That(second.Published, Is.EqualTo(0));
    Assert.That(second.Discarded, Is.EqualTo(1));
    Assert.That(second.Stored, Is.EqualTo(Negative));
    Assert.That(first.Discarded, Is.EqualTo(1));
  }

  /// <summary>
  /// The outputs one save stages share a <see cref="StagedWriteSession"/>,
  /// so stagers over one store can share what they hold open (a single-writer
  /// database's transaction); the session closes, disposing it, when the save ends.
  /// </summary>
  [Test]
  public async Task StagedOutputsOfOneSave_ShareASession_ClosedWhenTheSaveEnds()
  {
    var first = new TestStore<IEnumerable<Company>>(ClampNegatives, staged: true, lossy: true);
    var second = new TestStore<IEnumerable<Company>>(ClampNegatives, staged: true, lossy: true);
    var input = Declare(
      Item.Of<IEnumerable<Company>>("Input").Bind(_ => Preloaded<IEnumerable<Company>>(Good))
    );
    var check = (Func<Company, bool>)(c => c.Rating != 0m);
    var a = Declare(
      Item.Of<IEnumerable<Company>>("A")
        .CheckEach(condition: check, label: "rating should not be zero")
        .Bind(_ => first.Binding())
    );
    var b = Declare(
      Item.Of<IEnumerable<Company>>("B")
        .CheckEach(condition: check, label: "rating should not be zero")
        .Bind(_ => second.Binding())
    );
    var flow = FlowBuilder.CreateFlow(
      "main",
      p =>
        p.AddStep<IEnumerable<Company>, IEnumerable<Company>, IEnumerable<Company>>(
          "split",
          rows => (rows, rows),
          input,
          (a, b)
        )
    );

    var result = await flow.RunAsync();

    Assert.That(result.IsSuccess, Is.True);
    Assert.That(first.Shared, Is.Not.Null);
    Assert.That(second.Shared, Is.SameAs(first.Shared));
    Assert.That(first.Shared!.Disposed, Is.True);
    Assert.That(StagedWriteSession.Current, Is.Null);
  }

  // ── BeforeRead ──────────────────────────────────────────────────────────

  [Test]
  public async Task AFailedBeforeReadCheck_StopsTheConsumingStep()
  {
    var ran = false;
    var input = Declare(
      Item.Of<IEnumerable<Company>>("Input")
        .CheckEach(
          condition: c => c.Rating >= 0m,
          label: "rating should not be negative",
          at: CheckAt.BeforeRead
        )
        .Bind(_ => Preloaded<IEnumerable<Company>>(Negative))
    );
    var output = Declare(Item.Of<IEnumerable<Company>>("Output"));
    var flow = FlowBuilder.CreateFlow(
      "main",
      p =>
        p.AddStep<IEnumerable<Company>, IEnumerable<Company>>(
          "copy",
          r =>
          {
            ran = true;
            return r;
          },
          input,
          output
        )
    );

    var result = await flow.RunAsync();

    var failed = result.StepResults.OfType<StepResult.Failed>().Single();
    var cause = (RuntimeError.CheckFailed)((RuntimeError.StepFailed)failed.Error).Cause;
    Assert.That(cause.Timing, Is.EqualTo(CheckAt.BeforeRead));
    Assert.That(ran, Is.False);
  }

  [Test]
  public async Task AnItemTheRunWrites_IsNotCheckedBeforeReadByAuto()
  {
    // The middle item is checked before it is written; Auto adds no BeforeRead
    // for an item the run writes, so its consumer reads it unchecked.
    var reads = 0;
    var input = Declare(
      Item.Of<IEnumerable<Company>>("Input").Bind(_ => Preloaded<IEnumerable<Company>>(Good))
    );
    var middle = Declare(
      Item.Of<IEnumerable<Company>>("Middle")
        .CheckEach(
          condition: c =>
          {
            reads++;
            return true;
          },
          label: "rows should be counted"
        )
        .Bind(_ => new TestStore<IEnumerable<Company>>().Binding())
    );
    var output = Declare(Item.Of<IEnumerable<Company>>("Output"));
    var flow = FlowBuilder.CreateFlow(
      "main",
      p =>
        p.AddStep<IEnumerable<Company>, IEnumerable<Company>>("first", r => r, input, middle)
          .AddStep<IEnumerable<Company>, IEnumerable<Company>>("second", r => r, middle, output)
    );

    var result = await flow.RunAsync();

    Assert.That(result.IsSuccess, Is.True);
    Assert.That(reads, Is.EqualTo(Good.Length));
  }

  // ── Pre-flight tiers ────────────────────────────────────────────────────

  public sealed class TieredCatalog : CatalogAbstract
  {
    public IItem<IEnumerable<Company>> Raw =>
      Declare(
        Item.Of<IEnumerable<Company>>("Raw")
          .CheckEach(
            condition: c => c.Rating >= 0m,
            label: "sampled rating should not be negative",
            at: CheckAt.PreFlightSample
          )
          .Check(
            condition: r => r.DuplicateValues(c => c.Rating).MustBe(0),
            label: "ratings should be distinct",
            at: CheckAt.PreFlightFull
          )
          .Bind(_ => Preloaded<IEnumerable<Company>>([.. Negative, new("C3", 0.5m)]))
      );

    public IItem<IEnumerable<Company>> Copied => Declare(Item.Of<IEnumerable<Company>>("Copied"));
  }

  private static async Task<IReadOnlyList<string>> PreFlightFailures(ValidationDepth depth)
  {
    var services = new ServiceCollection();
    services.AddLogging();
    services.AddFlowthru(b =>
    {
      b.RegisterCatalog(_ => new TieredCatalog());
      b.RegisterFlow<TieredCatalog>(
        "main",
        c =>
          FlowBuilder.CreateFlow(
            "main",
            p =>
              p.AddStep<IEnumerable<Company>, IEnumerable<Company>>("copy", r => r, c.Raw, c.Copied)
          )
      );
    });
    await using var sp = services.BuildServiceProvider();
    var result = await sp.GetRequiredService<IFlowthruService>()
      .RunAsync("main", new ExecutionOptions { ValidationDepth = depth, DryRun = DryRunOption.On });
    return result
      .StepResults.OfType<StepResult.Failed>()
      .Select(f => f.Error)
      .OfType<RuntimeError.PreFlightFailed>()
      .Select(e => e.Cause)
      .OfType<PreFlightError.CheckFailed>()
      .Select(c => c.CheckLabel)
      .ToList();
  }

  [Test]
  public async Task ShallowPreFlight_RunsOnlyTheSampleTier()
  {
    Assert.That(
      await PreFlightFailures(ValidationDepth.Shallow),
      Is.EqualTo(new[] { "sampled rating should not be negative" })
    );
  }

  [Test]
  public async Task DeepPreFlight_RunsBothTiers()
  {
    Assert.That(
      await PreFlightFailures(ValidationDepth.Deep),
      Is.EquivalentTo(
        new[] { "sampled rating should not be negative", "ratings should be distinct" }
      )
    );
  }

  [TestCase(ValidationDepth.None)]
  [TestCase(ValidationDepth.Hermetic)]
  public async Task NoneAndHermetic_RunNoStoredChecks(ValidationDepth depth)
  {
    Assert.That(await PreFlightFailures(depth), Is.Empty);
  }

  // ── Configuration items ─────────────────────────────────────────────────

  public sealed record Settings(int Retries);

  public sealed class ConfiguredCatalog : CatalogAbstract
  {
    public IItem<Settings> Settings =>
      Declare(
        Item.Of<Settings>("Settings")
          .Check(condition: s => s.Retries > 0, label: "retries should be positive")
          .Bind(_ => new ConfigurationLikeBinding<Settings>(new Settings(0)))
      );

    public IItem<Settings> Copied => Declare(Item.Of<Settings>("CopiedSettings"));
  }

  [Test]
  public async Task AConfigurationItemsChecks_RunAtHermeticDepth()
  {
    var services = new ServiceCollection();
    services.AddLogging();
    services.AddFlowthru(b =>
    {
      b.RegisterCatalog(_ => new ConfiguredCatalog());
      b.RegisterFlow<ConfiguredCatalog>(
        "main",
        c =>
          FlowBuilder.CreateFlow(
            "main",
            p => p.AddStep<Settings, Settings>("copy", s => s, c.Settings, c.Copied)
          )
      );
    });
    await using var sp = services.BuildServiceProvider();

    var result = await sp.GetRequiredService<IFlowthruService>()
      .RunAsync(
        "main",
        new ExecutionOptions
        {
          ValidationDepth = ValidationDepth.Hermetic,
          DryRun = DryRunOption.On,
        }
      );

    var cause = result
      .StepResults.OfType<StepResult.Failed>()
      .Select(f => ((RuntimeError.PreFlightFailed)f.Error).Cause)
      .OfType<PreFlightError.CheckFailed>()
      .Single();
    Assert.That(cause.CheckLabel, Is.EqualTo("retries should be positive"));
  }

  /// <summary>A binding whose adapter reports the configuration storage kind.</summary>
  private sealed record ConfigurationLikeBinding<T>(T Value) : IBinding<T>
    where T : notnull
  {
    public IReadOnlyList<global::Flowthru.Data.Quality.ResourceCheck> ResourceChecks => [];
    public IReadOnlyList<global::Flowthru.Validation.Runtime.ServiceDependency> ServiceDependencies =>
      [];
    public global::Flowthru.Data.Quality.StructuralChecks<T> StructuralChecks =>
      global::Flowthru.Data.Quality.StructuralChecks<T>.Standard;
    public global::Flowthru.Data.Catalog.BindingTraits Traits =>
      global::Flowthru.Data.Catalog.BindingTraits.Default;

    public string Format => "configuration";

    public IReadOnlyDictionary<string, string> Values { get; } = new Dictionary<string, string>();

    public IReadOnlyList<string> AcceptedKeys => [];

    public IBinding<T> WithValues(IReadOnlyDictionary<string, string> values) => this;

    public IStorageAdapter<T> CreateAdapter(BindingContext context) => new Adapter(Value);

    private sealed class Adapter(T value) : IStorageAdapter<T>, IHasStorageKind
    {
      public string StorageKind => CheckTimings.ConfigurationStorageKind;

      public StorageTraits Traits { get; } = new() { CanWrite = false };

      public FlowIO<T> Load() => FlowIO.Pure(value);

      public FlowIO<FlowUnit> Save(T data) => throw new InvalidOperationException("read-only");

      public FlowIO<bool> Exists() => FlowIO.Pure(true);

      public FlowIO<ValidationResult> ProbeSample(int sampleSize) =>
        FlowIO.Pure(ValidationResult.Success());

      public FlowIO<ValidationResult> ProbeAllRows() => FlowIO.Pure(ValidationResult.Success());

      public FlowIO<ValidationResult> ProbeWriteTarget() => FlowIO.Pure(ValidationResult.Success());
    }
  }

  // ── Helpers ─────────────────────────────────────────────────────────────

  private sealed class StandaloneCatalog : CatalogAbstract
  {
    public IItem<T> Bind<T, TEnv>(ItemAnchor<T, TEnv> anchor, string name)
      where T : notnull => Declare(anchor, name);
  }

  private static int _declared;

  private static IItem<T> Declare<T>(ItemAnchor<T, SingleEnvironment> anchor)
    where T : notnull =>
    new StandaloneCatalog().Bind(anchor, $"Item{Interlocked.Increment(ref _declared)}");

  private static PreloadedBinding<T> Preloaded<T>(T value)
    where T : notnull => new(value);

  /// <summary>A store binding that already holds a value, like a raw file.</summary>
  private sealed record PreloadedBinding<T>(T Value) : IBinding<T>
    where T : notnull
  {
    public IReadOnlyList<global::Flowthru.Data.Quality.ResourceCheck> ResourceChecks => [];
    public IReadOnlyList<global::Flowthru.Validation.Runtime.ServiceDependency> ServiceDependencies =>
      [];
    public global::Flowthru.Data.Quality.StructuralChecks<T> StructuralChecks =>
      global::Flowthru.Data.Quality.StructuralChecks<T>.Standard;
    public global::Flowthru.Data.Catalog.BindingTraits Traits =>
      global::Flowthru.Data.Catalog.BindingTraits.Default;

    public string Format => "preloaded";

    public IReadOnlyDictionary<string, string> Values { get; } = new Dictionary<string, string>();

    public IReadOnlyList<string> AcceptedKeys => [];

    public IBinding<T> WithValues(IReadOnlyDictionary<string, string> values) => this;

    public IStorageAdapter<T> CreateAdapter(BindingContext context)
    {
      var store = new TestStore<T>();
      store.Seed(Value);
      return store;
    }
  }

  /// <summary>
  /// An in-process store that can stage writes and apply a lossy round trip,
  /// counting saves, publishes and discards.
  /// </summary>
  private sealed class SharedProbe : IAsyncDisposable
  {
    public bool Disposed { get; private set; }

    public ValueTask DisposeAsync()
    {
      Disposed = true;
      return ValueTask.CompletedTask;
    }
  }

  private sealed class TestStore<T>(
    Func<T, T>? roundTrip = null,
    bool staged = false,
    bool lossy = false
  ) : IStorageAdapter<T>, ISupportsStagedWrite<T>
    where T : notnull
  {
    private readonly Func<T, T> _roundTrip = roundTrip ?? (v => v);
    private bool _has;

    public T? Stored { get; private set; }
    public int Saves { get; private set; }
    public int Published { get; private set; }
    public int Discarded { get; private set; }
    public bool FailPublish { get; init; }
    public bool FailDiscard { get; init; }

    public void Seed(T value)
    {
      Stored = value;
      _has = true;
    }

    public IBinding<T> Binding() => new Described(this, staged, lossy);

    public StorageTraits Traits { get; } = new();

    public FlowIO<T> Load() =>
      FlowIO.Lift(() => _has ? Stored! : throw new InvalidOperationException("empty"));

    public FlowIO<FlowUnit> Save(T data) =>
      FlowIO.Lift(() =>
      {
        Saves++;
        Seed(_roundTrip(data));
        return FlowUnit.Default;
      });

    public bool CanStage => staged;

    public SharedProbe? Shared { get; private set; }

    public FlowIO<IStagedWrite<T>> Stage(T data) =>
      FlowIO.Lift<IStagedWrite<T>>(() =>
      {
        Saves++;
        Shared = StagedWriteSession.Current?.GetOrAdd("test-store", () => new SharedProbe());
        return new Pending(this, _roundTrip(data));
      });

    public FlowIO<bool> Exists() => FlowIO.Pure(_has);

    public FlowIO<ValidationResult> ProbeSample(int sampleSize) =>
      FlowIO.Pure(ValidationResult.Success());

    public FlowIO<ValidationResult> ProbeAllRows() => FlowIO.Pure(ValidationResult.Success());

    public FlowIO<ValidationResult> ProbeWriteTarget() => FlowIO.Pure(ValidationResult.Success());

    private sealed class Pending(TestStore<T> store, T value) : IStagedWrite<T>
    {
      public FlowIO<T> Load() => FlowIO.Pure(value);

      public FlowIO<FlowUnit> Publish() =>
        FlowIO.Lift(() =>
        {
          if (store.FailPublish)
            throw new IOException("publish failed");
          store.Published++;
          store.Seed(value);
          return FlowUnit.Default;
        });

      public FlowIO<FlowUnit> Discard() =>
        FlowIO.Lift(() =>
        {
          if (store.FailDiscard)
            throw new IOException("discard failed");
          store.Discarded++;
          return FlowUnit.Default;
        });
    }

    // Stages through its halves; the store's CanStage says whether it will.
    private sealed record Described(TestStore<T> Store, bool Staged, bool Lossy)
      : StoreBinding<T, Described>,
        IStagedWriteBinding<T>,
        IStagingMedium
    {
      protected override Described Self => this;

      public override string Format => "test";

      public override IReadOnlyDictionary<string, string> Values { get; } =
        new Dictionary<string, string>();

      public override BindingTraits Traits => new() { LossyRoundTrip = Lossy };

      public override IReadOnlyList<string> AcceptedKeys => [];

      public override Described WithValues(IReadOnlyDictionary<string, string> values) => this;

      public override IStorageAdapter<T> CreateAdapter(BindingContext context) => Store;

      public ISupportsStagedWrite<T> CreateStagedWrite(BindingContext context) => Store;
    }
  }
}
