using Flowthru.Caching;
using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;
using Flowthru.Data.Schema;
using Flowthru.Data.Storage;
using Flowthru.Flow;
using Flowthru.Hosting;
using Flowthru.Prelude;
using Flowthru.State;
using Flowthru.Validation.Runtime;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Flowthru.Core.Tests.Caching;

/// <summary>
/// The check cache through the host: check outcomes cached per item fingerprint
/// spare re-checking unchanged data, a check added to a cached item runs
/// alone, and an item whose stored data failed an unstaged <c>AfterWrite</c>
/// check is refused by readers until it's rewritten and passes.
/// </summary>
[TestFixture]
[Category("Caching")]
[NonParallelizable]
public class CheckCacheFlowTests
{
  public sealed record Company(string Id, decimal Rating) : IStructuredSerializable;

  private static readonly Company[] Good = [new("C1", 0.5m), new("C2", 0.25m)];

  private string _dir = null!;
  private string _cachePath = null!;
  private string _metadataPath = null!;

  // Conditions count their evaluations, so a test can tell a reused pass
  // from a re-run.
  private static int _ratingChecks;
  private static int _idChecks;

  private static bool CountRating(Company c)
  {
    Interlocked.Increment(ref _ratingChecks);
    return c.Rating >= 0m;
  }

  private static bool CountId(Company c)
  {
    Interlocked.Increment(ref _idChecks);
    return c.Id.Length > 0;
  }

  [SetUp]
  public void SetUp()
  {
    _dir = Path.Combine(Path.GetTempPath(), $"flowthru-check-cache-{Guid.NewGuid():N}");
    Directory.CreateDirectory(_dir);
    _cachePath = Path.Combine(_dir, "cache.json");
    _metadataPath = Path.Combine(_dir, "metadata.json");
    _ratingChecks = 0;
    _idChecks = 0;
    _copies = 0;
  }

  [TearDown]
  public void TearDown()
  {
    try
    {
      Directory.Delete(_dir, recursive: true);
    }
    catch (IOException) { }
  }

  private string PathOf(string name) => Path.Combine(_dir, name);

  private static void WriteJson(string path, IEnumerable<Company> rows) =>
    File.WriteAllText(
      path,
      "[" + string.Join(",", rows.Select(r => $"{{\"Id\":\"{r.Id}\",\"Rating\":{r.Rating}}}")) + "]"
    );

  private async Task<FlowResult> RunAsync<TCatalog>(
    Func<TCatalog> catalog,
    Func<TCatalog, BuiltFlow> flow,
    FlowSliceStrategy? slice = null,
    ExecutionOptions? options = null,
    ILoggerProvider? logs = null
  )
    where TCatalog : CatalogAbstract
  {
    var services = new ServiceCollection();
    if (logs is not null)
      services.AddLogging(b => b.AddProvider(logs));
    services.AddFlowthru(b =>
    {
      b.RegisterCatalog(_ => catalog());
      b.RegisterFlow<TCatalog>("main", flow);
      b.UseCacheStorage(_ =>
        ItemFactory.Singleton.Json<CacheManifest>("flowthru.cache", _cachePath)
      );
      b.UseRecordedMetadataStorage(_ =>
        ItemFactory.Singleton.Json<RecordedMetadata>("flowthru.metadata", _metadataPath)
      );
    });
    using var sp = services.BuildServiceProvider();
    var service = sp.GetRequiredService<IFlowthruService>();
    return slice is null
      ? await service.RunAsync(options: options)
      : await service.RunAsync(slice, options);
  }

  // ── An unchanged input isn't re-checked ─────────────────────────────────

  public sealed class InputCatalog(string input, string output) : CatalogAbstract
  {
    public IItem<IEnumerable<Company>> Companies =>
      Declare(
        Item.Of<IEnumerable<Company>>("Companies")
          // Auto on an input: PreFlightSample + BeforeRead.
          .CheckEach(condition: c => CountRating(c), label: "rating should not be negative")
          .Bind(b => b.Json().AtPath(input))
      );

    public IItem<IEnumerable<Company>> Copy =>
      Declare(Item.Of<IEnumerable<Company>>("Copy").Bind(b => b.Json().AtPath(output)));
  }

  private Task<FlowResult> RunInputFlow() =>
    RunAsync(
      () => new InputCatalog(PathOf("companies.json"), PathOf("copy.json")),
      c =>
        FlowBuilder.CreateFlow(
          "main",
          // Uncacheable, so the step reads its input on every run.
          p =>
            p.AddStep("copy", (IEnumerable<Company> r) => r, c.Companies, c.Copy, codeVersion: null)
        )
    );

  [Test]
  public async Task AnUnchangedInput_IsNotReChecked_UntilItsFingerprintChanges()
  {
    WriteJson(PathOf("companies.json"), Good);

    var first = await RunInputFlow();
    Assert.That(first.IsSuccess, Is.True, first.FirstFailure?.Error.Message);
    Assert.That(_ratingChecks, Is.GreaterThan(0));

    _ratingChecks = 0;
    var second = await RunInputFlow();
    Assert.That(second.IsSuccess, Is.True, second.FirstFailure?.Error.Message);
    Assert.That(
      _ratingChecks,
      Is.EqualTo(0),
      "the pass recorded against the fingerprint is reused"
    );

    Thread.Sleep(50);
    WriteJson(PathOf("companies.json"), [.. Good, new Company("C3", 0.125m)]);
    var third = await RunInputFlow();
    Assert.That(third.IsSuccess, Is.True, third.FirstFailure?.Error.Message);
    Assert.That(_ratingChecks, Is.GreaterThan(0), "a new fingerprint re-runs the check");
  }

  // ── A run that fails pre-flight keeps the passes pre-flight judged ──────

  public sealed class PreFlightFailureCatalog(string input, string missing, string output)
    : CatalogAbstract
  {
    public IItem<IEnumerable<Company>> Companies =>
      Declare(
        Item.Of<IEnumerable<Company>>("Companies")
          .CheckEach(
            condition: c => CountRating(c),
            label: "rating should not be negative",
            at: CheckAt.PreFlightFull
          )
          .Bind(b => b.Json().AtPath(input))
      );

    public IItem<IEnumerable<Company>> Missing =>
      Declare(
        Item.Of<IEnumerable<Company>>("Missing").CheckExists().Bind(b => b.Json().AtPath(missing))
      );

    public IItem<IEnumerable<Company>> Copy =>
      Declare(Item.Of<IEnumerable<Company>>("Copy").Bind(b => b.Json().AtPath(output)));
  }

  [Test]
  public async Task ARunThatFailsPreFlight_StillRecordsThePassesPreFlightJudged()
  {
    WriteJson(PathOf("companies.json"), Good);
    Task<FlowResult> Run() =>
      RunAsync(
        () =>
          new PreFlightFailureCatalog(
            PathOf("companies.json"),
            PathOf("missing.json"),
            PathOf("copy.json")
          ),
        c =>
          FlowBuilder.CreateFlow(
            "main",
            p =>
              p.AddStep(
                "join",
                ((IEnumerable<Company> a, IEnumerable<Company> b) x) => x.a.Concat(x.b),
                (c.Companies, c.Missing),
                c.Copy
              )
          ),
        options: new ExecutionOptions { ValidationDepth = ValidationDepth.Deep }
      );

    var first = await Run();
    Assert.That(first.PreFlightFailed, Is.True, "the missing input fails pre-flight");
    Assert.That(_ratingChecks, Is.GreaterThan(0));

    _ratingChecks = 0;
    var second = await Run();
    Assert.That(second.PreFlightFailed, Is.True);
    Assert.That(
      _ratingChecks,
      Is.EqualTo(0),
      "the first run saved its full-tier pass, so the second reuses it"
    );
  }

  // ── A check added to a cached item runs alone ───────────────────────────

  public sealed class OutputCatalog(string input, string output, bool withIdCheck) : CatalogAbstract
  {
    public IItem<IEnumerable<Company>> Companies =>
      Declare(Item.Of<IEnumerable<Company>>("Companies").Bind(b => b.Json().AtPath(input)));

    public IItem<IEnumerable<Company>> Copy =>
      Declare(
        withIdCheck
          ? Item.Of<IEnumerable<Company>>("Copy")
            .CheckEach(condition: c => CountRating(c), label: "rating should not be negative")
            .CheckEach(condition: c => CountId(c), label: "ids should not be blank")
            .Bind(b => b.Json().AtPath(output))
          : Item.Of<IEnumerable<Company>>("Copy")
            .CheckEach(condition: c => CountRating(c), label: "rating should not be negative")
            .Bind(b => b.Json().AtPath(output))
      );
  }

  private int _copies;

  private Task<FlowResult> RunOutputFlow(bool withIdCheck, ILoggerProvider? logs = null) =>
    RunAsync(
      () => new OutputCatalog(PathOf("companies.json"), PathOf("copy.json"), withIdCheck),
      c =>
        FlowBuilder.CreateFlow(
          "main",
          p =>
            p.AddStep(
              "copy",
              (IEnumerable<Company> r) =>
              {
                _copies++;
                return r;
              },
              c.Companies,
              c.Copy,
              codeVersion: "copy-v1"
            )
        ),
      logs: logs
    );

  [Test]
  public async Task ACheckAddedToACachedOutput_RunsAlone_AgainstTheCachedData()
  {
    WriteJson(PathOf("companies.json"), Good);
    var first = await RunOutputFlow(withIdCheck: false);
    Assert.That(first.IsSuccess, Is.True, first.FirstFailure?.Error.Message);
    Assert.That(_copies, Is.EqualTo(1));

    _ratingChecks = 0;
    var second = await RunOutputFlow(withIdCheck: true);
    Assert.That(second.IsSuccess, Is.True, second.FirstFailure?.Error.Message);
    Assert.That(_copies, Is.EqualTo(1), "the step stays cached");
    Assert.That(
      second.StepResults.OfType<StepResult.Succeeded>().Single().Reason,
      Is.EqualTo("cached")
    );
    Assert.That(_idChecks, Is.EqualTo(Good.Length), "the new check judged the cached rows");
    Assert.That(_ratingChecks, Is.EqualTo(0), "the check that already passed is reused");

    _idChecks = 0;
    var third = await RunOutputFlow(withIdCheck: true);
    Assert.That(third.IsSuccess, Is.True, third.FirstFailure?.Error.Message);
    Assert.That(_idChecks, Is.EqualTo(0));
    Assert.That(_ratingChecks, Is.EqualTo(0));
  }

  [Test]
  public async Task ACheckAddedToACachedOutput_ThatFails_ReRunsTheProducingStep()
  {
    WriteJson(PathOf("companies.json"), [new Company("", 0.5m)]);
    var first = await RunOutputFlow(withIdCheck: false);
    Assert.That(first.IsSuccess, Is.True, first.FirstFailure?.Error.Message);

    var logs = new global::Flowthru.Core.Tests.Diagnostics.CapturingLoggerProvider();
    var second = await RunOutputFlow(withIdCheck: true, logs);

    Assert.That(
      _copies,
      Is.EqualTo(2),
      "the cached output fails the new check, so the step re-runs"
    );
    Assert.That(
      logs.Entries.Select(e => e.Message),
      Has.Some.Contains("copy re-runs: output 'Copy' fails check 'ids should not be blank'"),
      "the log says why a cached step re-runs"
    );
    var failed = second.StepResults.OfType<StepResult.Failed>().Single();
    var cause = (RuntimeError.CheckFailed)((RuntimeError.StepFailed)failed.Error).Cause;
    Assert.That(cause.CheckId, Is.EqualTo("ids-should-not-be-blank"));
  }

  // ── An invalid item is refused until it's rewritten and passes ──────────

  public sealed class InvalidCatalog(
    string input,
    FingerprintedStore<IEnumerable<Company>> mid,
    string output
  ) : CatalogAbstract
  {
    public IItem<IEnumerable<Company>> Companies =>
      Declare(Item.Of<IEnumerable<Company>>("Companies").Bind(b => b.Json().AtPath(input)));

    public IItem<IEnumerable<Company>> Mid =>
      Declare(
        Item.Of<IEnumerable<Company>>("Mid")
          .CheckEach(
            condition: c => c.Rating >= 0m,
            label: "rating should not be negative",
            at: CheckAt.AfterWrite
          )
          .Bind(_ => mid.Binding())
      );

    public IItem<IEnumerable<Company>> Out =>
      Declare(Item.Of<IEnumerable<Company>>("Out").Bind(b => b.Json().AtPath(output)));
  }

  [Test]
  public async Task AnItemThatFailedAnUnstagedAfterWriteCheck_IsRefusedByReaders_UntilRewrittenAndPassing()
  {
    var mid = new FingerprintedStore<IEnumerable<Company>>();
    var consumed = 0;
    Task<FlowResult> Run(FlowSliceStrategy? slice = null) =>
      RunAsync(
        () => new InvalidCatalog(PathOf("companies.json"), mid, PathOf("out.json")),
        c =>
          FlowBuilder.CreateFlow(
            "main",
            p =>
              p.AddStep(
                  "produce",
                  (IEnumerable<Company> r) => r,
                  c.Companies,
                  c.Mid,
                  codeVersion: null
                )
                .AddStep(
                  "consume",
                  (IEnumerable<Company> r) =>
                  {
                    consumed++;
                    return r;
                  },
                  c.Mid,
                  c.Out,
                  codeVersion: null
                )
          ),
        slice
      );
    var onlyConsume = new FlowSliceStrategy.Only(new HashSet<string> { "consume" });

    WriteJson(PathOf("companies.json"), [new Company("C1", -1m)]);
    var bad = await Run();
    var badCause = (RuntimeError.CheckFailed)
      ((RuntimeError.StepFailed)bad.StepResults.OfType<StepResult.Failed>().Single().Error).Cause;
    Assert.That(badCause.Timing, Is.EqualTo(CheckAt.AfterWrite));
    Assert.That(mid.Has, Is.True, "the data stays in the store for inspection");
    Assert.That(
      File.ReadAllText(_metadataPath),
      Does.Contain("rating should not be negative"),
      "the mark is durable state, kept in the recorded metadata"
    );
    Assert.That(
      File.Exists(_cachePath) ? File.ReadAllText(_cachePath) : "",
      Does.Not.Contain("\"Invalid\""),
      "not in the cache"
    );

    var refused = await Run(onlyConsume);
    var refusal = refused.StepResults.OfType<StepResult.Failed>().Single();
    Assert.That(refusal.StepLabel, Is.EqualTo("consume"));
    var refusalCause = (RuntimeError.CheckFailed)((RuntimeError.StepFailed)refusal.Error).Cause;
    Assert.That(refusalCause.ItemLabel, Is.EqualTo("Mid"));
    Assert.That(refusalCause.Detail, Does.Contain("invalid"));
    Assert.That(consumed, Is.EqualTo(0));

    WriteJson(PathOf("companies.json"), Good);
    var fixedRun = await Run();
    Assert.That(fixedRun.IsSuccess, Is.True, fixedRun.FirstFailure?.Error.Message);

    var accepted = await Run(onlyConsume);
    Assert.That(accepted.IsSuccess, Is.True, accepted.FirstFailure?.Error.Message);
    Assert.That(consumed, Is.EqualTo(2));
  }

  // ── A passing flowthru check lifts the invalid mark ─────────────────────

  private async Task<OnDemandReport> CheckAsync<TCatalog>(
    Func<TCatalog> catalog,
    Func<TCatalog, BuiltFlow> flow
  )
    where TCatalog : CatalogAbstract
  {
    var services = new ServiceCollection();
    services.AddFlowthru(b =>
    {
      b.RegisterCatalog(_ => catalog());
      b.RegisterFlow<TCatalog>("main", flow);
      b.UseCacheStorage(_ =>
        ItemFactory.Singleton.Json<CacheManifest>("flowthru.cache", _cachePath)
      );
      b.UseRecordedMetadataStorage(_ =>
        ItemFactory.Singleton.Json<RecordedMetadata>("flowthru.metadata", _metadataPath)
      );
    });
    using var sp = services.BuildServiceProvider();
    return await sp.GetRequiredService<IFlowthruService>().CheckAsync();
  }

  [Test]
  public async Task AFlowthruCheck_ThatFindsTheFailedCheckPassing_LiftsTheInvalidMark()
  {
    var mid = new FingerprintedStore<IEnumerable<Company>>();
    var consumed = 0;
    InvalidCatalog Catalog() => new(PathOf("companies.json"), mid, PathOf("out.json"));
    BuiltFlow Flow(InvalidCatalog c) =>
      FlowBuilder.CreateFlow(
        "main",
        p =>
          p.AddStep("produce", (IEnumerable<Company> r) => r, c.Companies, c.Mid, codeVersion: null)
            .AddStep(
              "consume",
              (IEnumerable<Company> r) =>
              {
                consumed++;
                return r;
              },
              c.Mid,
              c.Out,
              codeVersion: null
            )
      );
    var onlyConsume = new FlowSliceStrategy.Only(new HashSet<string> { "consume" });

    WriteJson(PathOf("companies.json"), [new Company("C1", -1m)]);
    var bad = await RunAsync(Catalog, Flow);
    Assert.That(bad.IsSuccess, Is.False);

    // Still bad: the check runs, fails again, and the mark stands.
    var stillBad = await CheckAsync(Catalog, Flow);
    Assert.That(stillBad.HasErrors, Is.True);
    Assert.That(
      stillBad.Items.Single(i => i.ItemLabel == "Mid").Failed("rating should not be negative"),
      Is.True
    );
    Assert.That(stillBad.LiftedInvalidMarks, Is.Empty);
    var refused = await RunAsync(Catalog, Flow, onlyConsume);
    Assert.That(refused.IsSuccess, Is.False, "the mark still stands");

    // Fixed out of band: no step rewrites it, but flowthru check finds it passing.
    mid.Put([.. Good]);
    var check = await CheckAsync(Catalog, Flow);
    Assert.That(check.HasErrors, Is.False);
    var midReport = check.Items.Single(i => i.ItemLabel == "Mid");
    Assert.That(midReport.Passed("rating should not be negative"), Is.True);
    Assert.That(midReport["rating should not be negative"].Reused, Is.False);
    Assert.That(check.LiftedInvalidMarks, Is.EqualTo(new[] { "Mid" }));

    var accepted = await RunAsync(Catalog, Flow, onlyConsume);
    Assert.That(accepted.IsSuccess, Is.True, accepted.FirstFailure?.Error.Message);
    Assert.That(consumed, Is.EqualTo(1));
  }

  [Test]
  public async Task ACheckReusedFromTheCache_IsReportedAsReused()
  {
    WriteJson(PathOf("companies.json"), Good);
    InputCatalog Catalog() => new(PathOf("companies.json"), PathOf("copy.json"));
    BuiltFlow Flow(InputCatalog c) =>
      FlowBuilder.CreateFlow(
        "main",
        p =>
          p.AddStep("copy", (IEnumerable<Company> r) => r, c.Companies, c.Copy, codeVersion: null)
      );
    var first = await RunAsync(Catalog, Flow);
    Assert.That(first.IsSuccess, Is.True, first.FirstFailure?.Error.Message);

    // The input's check ran before read and its pass was cached against the
    // file's fingerprint: judging the unchanged file again reuses it, and says so.
    var item = Catalog().Companies;
    var load = await CacheManifestStore.LoadAsync(
      ItemFactory.Singleton.Json<CacheManifest>("flowthru.cache", _cachePath)
    );
    var cache = new CheckCache(((CacheManifestLoad.Current)load).Manifest);
    using (CheckCache.Use(cache))
    {
      var report = await ((ICheckedItem)item)
        .RunStoredChecks(CheckAt.BeforeRead, writtenByRun: false)
        .Run();
      var result = ((EffResult<ItemReport>.Success)report).Value["rating should not be negative"];
      Assert.That(result.Passed, Is.True);
      Assert.That(result.Reused, Is.True);
    }
  }

  /// <summary>
  /// An in-process store that doesn't stage writes and reports a fingerprint
  /// that changes on every save.
  /// </summary>
  public sealed class FingerprintedStore<T> : IStorageAdapter<T>, ISupportsFingerprint
    where T : notnull
  {
    private T? _stored;
    private int _version;

    public bool Has { get; private set; }

    public IBinding<T> Binding() => new Described(this);

    public StorageTraits Traits { get; } = new();

    public FlowIO<T> Load() =>
      FlowIO.Lift(() => Has ? _stored! : throw new InvalidOperationException("empty"));

    public FlowIO<FlowUnit> Save(T data) =>
      FlowIO.Lift(() =>
      {
        _stored = data is IEnumerable<Company> rows ? (T)(object)rows.ToArray() : data;
        Has = true;
        _version++;
        return FlowUnit.Default;
      });

    public FlowIO<string> Fingerprint() => FlowIO.Pure($"v{_version}");

    /// <summary>Replace what's stored out of band, as a fix outside any step would.</summary>
    public void Put(T data)
    {
      _stored = data;
      Has = true;
      _version++;
    }

    public FlowIO<bool> Exists() => FlowIO.Pure(Has);

    public FlowIO<ValidationResult> ProbeSample(int sampleSize) =>
      FlowIO.Pure(ValidationResult.Success());

    public FlowIO<ValidationResult> ProbeAllRows() => FlowIO.Pure(ValidationResult.Success());

    public FlowIO<ValidationResult> ProbeWriteTarget() => FlowIO.Pure(ValidationResult.Success());

    private sealed record Described(FingerprintedStore<T> Store) : IBinding<T>
    {
      public IReadOnlyList<global::Flowthru.Data.Quality.ResourceCheck> ResourceChecks => [];
      public IReadOnlyList<global::Flowthru.Validation.Runtime.ServiceDependency> ServiceDependencies =>
        [];
      public global::Flowthru.Data.Quality.StructuralChecks<T> StructuralChecks =>
        global::Flowthru.Data.Quality.StructuralChecks<T>.Standard;
      public global::Flowthru.Data.Catalog.BindingTraits Traits =>
        global::Flowthru.Data.Catalog.BindingTraits.Default;

      public string Format => "test";

      public IReadOnlyDictionary<string, string> Values { get; } = new Dictionary<string, string>();

      public IBinding<T> WithValues(IReadOnlyDictionary<string, string> values) => this;

      public IStorageAdapter<T> CreateAdapter(BindingContext context) => Store;
    }
  }
}
