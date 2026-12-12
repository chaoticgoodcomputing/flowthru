using Flowthru.Caching;
using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;
using Flowthru.Data.Schema;
using Flowthru.Flow;
using Flowthru.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace Flowthru.Core.Tests.Caching;

/// <summary>
/// Observations through the host: observations run at their timings, are
/// reported on the run's <see cref="FlowResult"/>, are cached by item
/// fingerprint next to check results, and never fail a run.
/// </summary>
[TestFixture]
[Category("Caching")]
[NonParallelizable]
public class ObservationFlowTests
{
  public sealed record Company(string Id, decimal Rating) : IStructuredSerializable;

  private static readonly Company[] Good = [new("C1", 0.5m), new("C2", 0.25m)];

  private static int _inputMetrics;
  private static int _outputMetrics;

  private static decimal CountInput(IEnumerable<Company> rows)
  {
    Interlocked.Increment(ref _inputMetrics);
    return rows.Average(c => c.Rating);
  }

  private static int CountOutput(IEnumerable<Company> rows)
  {
    Interlocked.Increment(ref _outputMetrics);
    return rows.Count();
  }

  private string _dir = null!;
  private string _cachePath = null!;

  [SetUp]
  public void SetUp()
  {
    _dir = Path.Combine(Path.GetTempPath(), $"flowthru-observations-{Guid.NewGuid():N}");
    Directory.CreateDirectory(_dir);
    _cachePath = Path.Combine(_dir, "cache.json");
    _inputMetrics = 0;
    _outputMetrics = 0;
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

  public sealed class ObservedCatalog(string input, string output, bool throwing) : CatalogAbstract
  {
    public IItem<IEnumerable<Company>> Companies =>
      Declare(
        Item.Of<IEnumerable<Company>>("Companies")
          // Auto on an input: BeforeRead; plus OnDemand.
          .Observe(
            metric: rows => CountInput(rows),
            label: "mean rating",
            at: CheckAt.Auto | CheckAt.OnDemand
          )
          .Bind(b => b.Json().AtPath(input))
      );

    public IItem<IEnumerable<Company>> Copy =>
      Declare(
        throwing
          ? Item.Of<IEnumerable<Company>>("Copy")
            .Observe(metric: rows => rows.First(c => c.Rating > 5m).Id, label: "first high rating")
            .Bind(b => b.Json().AtPath(output))
          : Item.Of<IEnumerable<Company>>("Copy")
            // Auto on a written item: AfterWrite; plus OnDemand.
            .Observe(
              metric: rows => CountOutput(rows),
              label: "row count",
              at: CheckAt.Auto | CheckAt.OnDemand
            )
            .Bind(b => b.Json().AtPath(output))
      );

    public IItem<IEnumerable<Company>> Scratch =>
      Declare(
        Item.Of<IEnumerable<Company>>("Scratch")
          // Auto on a memory binding: BeforeWrite.
          .Observe(metric: rows => rows.Max(c => c.Rating), label: "max rating")
      );
  }

  private async Task<(
    FlowResult Result,
    IFlowthruService Service,
    ServiceProvider Provider
  )> RunAsync(bool throwing = false, string? copyVersion = null)
  {
    var services = new ServiceCollection();
    services.AddFlowthru(b =>
    {
      b.RegisterCatalog(_ => new ObservedCatalog(
        PathOf("companies.json"),
        PathOf("copy.json"),
        throwing
      ));
      b.RegisterFlow<ObservedCatalog>(
        "main",
        c =>
          FlowBuilder.CreateFlow(
            "main",
            p =>
              p.AddStep(
                  "copy",
                  (IEnumerable<Company> r) => r,
                  c.Companies,
                  c.Copy,
                  codeVersion: copyVersion
                )
                .AddStep(
                  "scratch",
                  (IEnumerable<Company> r) => r.Select(x => x with { Rating = x.Rating * 2 }),
                  c.Copy,
                  c.Scratch,
                  codeVersion: null
                )
          )
      );
      b.UseCacheStorage(c => c.Json().AtPath(_cachePath));
    });
    var sp = services.BuildServiceProvider();
    var service = sp.GetRequiredService<IFlowthruService>();
    return (await service.RunAsync(), service, sp);
  }

  private static ObservationResult Observation(FlowResult result, string item, string label) =>
    result.Observations.Single(o => o.ItemLabel == item && o.Label == label);

  [Test]
  public async Task ARun_ReportsEachObservationAtItsTiming()
  {
    WriteJson(PathOf("companies.json"), Good);

    var (result, _, sp) = await RunAsync();
    await sp.DisposeAsync();

    Assert.That(result.IsSuccess, Is.True, result.FirstFailure?.Error.Message);
    Assert.That(Observation(result, "Companies", "mean rating").Value, Is.EqualTo(0.375m));
    Assert.That(Observation(result, "Copy", "row count").Value, Is.EqualTo(2));
    Assert.That(Observation(result, "Scratch", "max rating").Value, Is.EqualTo(1.0m));
  }

  [Test]
  public async Task AnUnchangedItem_ReportsItsCachedValue_WithoutRecomputing()
  {
    WriteJson(PathOf("companies.json"), Good);
    var (first, _, sp1) = await RunAsync();
    await sp1.DisposeAsync();
    Assert.That(first.IsSuccess, Is.True, first.FirstFailure?.Error.Message);
    Assert.That(_inputMetrics, Is.EqualTo(1));

    var manifest = File.ReadAllText(_cachePath);
    Assert.That(manifest, Does.Contain("mean-rating"), "stored next to check results");

    _inputMetrics = 0;
    var (second, _, sp2) = await RunAsync();
    await sp2.DisposeAsync();

    Assert.That(second.IsSuccess, Is.True, second.FirstFailure?.Error.Message);
    Assert.That(
      _inputMetrics,
      Is.EqualTo(0),
      "the value recorded against the fingerprint is reused"
    );
    var reused = Observation(second, "Companies", "mean rating");
    Assert.That(reused.Reused, Is.True);
    Assert.That(reused.Observed<decimal>(), Is.EqualTo(0.375m));
    Assert.That(
      reused.RecordedAt,
      Is.EqualTo(Observation(first, "Companies", "mean rating").RecordedAt)
    );
  }

  [Test]
  public async Task ACachedStep_ReportsItsOutputsCachedObservations_ThoughTheyDeclareNoChecks()
  {
    WriteJson(PathOf("companies.json"), Good);
    var (first, _, sp1) = await RunAsync(copyVersion: "copy-v1");
    await sp1.DisposeAsync();
    Assert.That(first.IsSuccess, Is.True, first.FirstFailure?.Error.Message);

    _outputMetrics = 0;
    var (second, _, sp2) = await RunAsync(copyVersion: "copy-v1");
    await sp2.DisposeAsync();

    Assert.That(second.IsSuccess, Is.True, second.FirstFailure?.Error.Message);
    Assume.That(
      second.StepResults.Any(s =>
        s is StepResult.Succeeded { StepLabel: "copy", Reason: "cached" }
      ),
      "Precondition: the copy step is reused from the cache."
    );
    var cached = Observation(second, "Copy", "row count");
    Assert.That(cached.Reused, Is.True);
    Assert.That(cached.Observed<int>(), Is.EqualTo(2));
    Assert.That(_outputMetrics, Is.EqualTo(0));
  }

  [Test]
  public async Task AThrowingMetric_NeverFailsTheRun()
  {
    WriteJson(PathOf("companies.json"), Good);

    var (result, _, sp) = await RunAsync(throwing: true);
    await sp.DisposeAsync();

    Assert.That(result.IsSuccess, Is.True, result.FirstFailure?.Error.Message);
    var failed = Observation(result, "Copy", "first high rating");
    Assert.That(failed.Error, Is.Not.Null);
    Assert.That(failed.Value, Is.Null);
  }

  [Test]
  public async Task FlowthruCheck_ReportsEveryOnDemandObservation()
  {
    WriteJson(PathOf("companies.json"), Good);
    var (_, service, sp) = await RunAsync();

    var report = await service.CheckAsync();
    await sp.DisposeAsync();

    var companies = report.Items.Single(i => i.ItemLabel == "Companies");
    Assert.That(companies.Observed<decimal>(label: "mean rating"), Is.EqualTo(0.375m));
    var copy = report.Items.Single(i => i.ItemLabel == "Copy");
    Assert.That(copy.Observed<int>(label: "row count"), Is.EqualTo(2));
    Assert.That(report.HasErrors, Is.False);
  }
}
