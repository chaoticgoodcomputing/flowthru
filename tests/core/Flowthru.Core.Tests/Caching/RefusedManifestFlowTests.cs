using Flowthru.Caching;
using Flowthru.Data.Catalog;
using Flowthru.Data.Schema;
using Flowthru.Diagnostics;
using Flowthru.Flow;
using Flowthru.Hosting;
using Flowthru.Validation.PreFlight;
using Flowthru.Validation.Runtime;
using Microsoft.Extensions.DependencyInjection;

namespace Flowthru.Core.Tests.Caching;

/// <summary>
/// A cache manifest written by a newer Flowthru, or one that can't be read,
/// fails a run before any step and is never written over, whatever the
/// run's validation depth: it may hold invalid-item marks, which no run can
/// regenerate.
/// </summary>
[TestFixture]
[Category("Caching")]
[NonParallelizable]
public class RefusedManifestFlowTests
{
  public sealed record Company(string Id) : IStructuredSerializable;

  public sealed class CopyCatalog(string input, string output) : CatalogAbstract
  {
    public IItem<IEnumerable<Company>> Companies =>
      Declare(
        Item.Of<IEnumerable<Company>>("Companies")
          .CheckEach(condition: c => c.Id.Length > 0, label: "id should not be empty")
          .Bind(b => b.Json().AtPath(input))
      );

    public IItem<IEnumerable<Company>> Copy =>
      Declare(Item.Of<IEnumerable<Company>>("Copy").Bind(b => b.Json().AtPath(output)));
  }

  // A manifest from a later Flowthru, holding an invalid mark.
  private const string NewerManifest = """
    {
      "SchemaVersion": 99,
      "Steps": {},
      "Items": {
        "Copy": {
          "Value": "b5fb",
          "RecordedAt": "2026-12-11T09:00:00+00:00",
          "Invalid": {
            "CheckId": "id",
            "CheckLabel": "id should not be empty",
            "Detail": "1 row failed",
            "RecordedAt": "2026-12-11T09:00:00+00:00"
          }
        }
      }
    }
    """;

  private const string TruncatedManifest = """{ "SchemaVersion": 3, "Items": { "Copy": { "Val""";

  private string _dir = null!;
  private string _cachePath = null!;

  [SetUp]
  public void SetUp()
  {
    _dir = Path.Combine(Path.GetTempPath(), $"flowthru-refused-manifest-{Guid.NewGuid():N}");
    Directory.CreateDirectory(_dir);
    _cachePath = Path.Combine(_dir, "cache.json");
    File.WriteAllText(Path.Combine(_dir, "companies.json"), """[{"Id":"C1"},{"Id":"C2"}]""");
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

  private ServiceProvider Host() =>
    new ServiceCollection()
      .AddFlowthru(b =>
      {
        b.RegisterCatalog(_ => new CopyCatalog(
          Path.Combine(_dir, "companies.json"),
          Path.Combine(_dir, "copy.json")
        ));
        b.RegisterFlow<CopyCatalog>(
          "main",
          c =>
            FlowBuilder.CreateFlow(
              "main",
              p => p.AddStep("copy", (IEnumerable<Company> r) => r, c.Companies, c.Copy)
            )
        );
        b.UseCacheStorage(_ =>
          ItemFactory.Singleton.Json<CacheManifest>("flowthru.cache", _cachePath)
        );
      })
      .BuildServiceProvider();

  private async Task<FlowResult> RunAsync(ValidationDepth depth)
  {
    using var sp = Host();
    return await sp.GetRequiredService<IFlowthruService>()
      .RunAsync(options: new ExecutionOptions { ValidationDepth = depth });
  }

  [Test]
  public async Task ANewerManifest_FailsPreFlight_NamingTheFileBothVersionsAndTheCostOfDeletingIt()
  {
    File.WriteAllText(_cachePath, NewerManifest);

    var result = await RunAsync(ValidationDepth.Shallow);

    Assert.That(result.PreFlightFailed, Is.True);
    Assert.That(File.Exists(Path.Combine(_dir, "copy.json")), Is.False, "no step ran");
    var cause = result
      .StepResults.OfType<StepResult.Failed>()
      .Select(f => f.Error)
      .OfType<RuntimeError.PreFlightFailed>()
      .Select(e => e.Cause)
      .OfType<PreFlightError.CacheManifestRefused>()
      .Single();
    Assert.That(
      PreFlightErrorClassifier.Classify(cause).DiagnosticCode,
      Is.EqualTo(FlowthruDiagnosticCodes.PreFlightCacheManifestRefused)
    );
    Assert.That(cause.Message, Does.Contain(_cachePath));
    Assert.That(cause.Message, Does.Contain("version 99"));
    Assert.That(cause.Message, Does.Contain($"version {CacheManifestSchema.CurrentVersion}"));
    Assert.That(cause.Message, Does.Contain("newer Flowthru"));
    Assert.That(cause.Message, Does.Contain("every invalid-item mark"));
  }

  [Test]
  public async Task ACorruptManifest_FailsPreFlight()
  {
    File.WriteAllText(_cachePath, TruncatedManifest);

    var result = await RunAsync(ValidationDepth.Shallow);

    Assert.That(result.PreFlightFailed, Is.True);
    var cause = result
      .StepResults.OfType<StepResult.Failed>()
      .Select(f => f.Error)
      .OfType<RuntimeError.PreFlightFailed>()
      .Select(e => e.Cause)
      .OfType<PreFlightError.CacheManifestRefused>()
      .Single();
    Assert.That(cause.Message, Does.Contain(_cachePath));
    Assert.That(cause.Message, Does.Contain("every invalid-item mark"));
  }

  [TestCase(NewerManifest, ValidationDepth.Shallow)]
  [TestCase(NewerManifest, ValidationDepth.None)]
  [TestCase(TruncatedManifest, ValidationDepth.Shallow)]
  [TestCase(TruncatedManifest, ValidationDepth.None)]
  public async Task ARefusedManifest_IsUnchanged_AfterARunAttempt(
    string manifest,
    ValidationDepth depth
  )
  {
    File.WriteAllText(_cachePath, manifest);
    var before = File.ReadAllBytes(_cachePath);

    await RunAsync(depth);

    Assert.That(File.ReadAllBytes(_cachePath), Is.EqualTo(before));
  }

  [Test]
  public async Task AnOlderManifest_IsRebuiltAtTheCurrentVersion()
  {
    File.WriteAllText(_cachePath, """{ "SchemaVersion": 2, "Steps": {}, "Items": {} }""");

    var result = await RunAsync(ValidationDepth.Shallow);

    Assert.That(result.IsSuccess, Is.True, result.FirstFailure?.Error.Message);
    using var sp = Host();
    var load = await CacheManifestStore.LoadAsync(sp.GetRequiredService<IItem<CacheManifest>>());
    Assert.That(load, Is.InstanceOf<CacheManifestLoad.Current>());
  }

  [Test]
  public async Task FlowthruCheck_RefusesANewerManifest_AndLeavesItUnchanged()
  {
    File.WriteAllText(_cachePath, NewerManifest);
    var before = File.ReadAllBytes(_cachePath);
    using var sp = Host();

    var refused = Assert.ThrowsAsync<PreFlightFailedException>(
      () => sp.GetRequiredService<IFlowthruService>().CheckAsync()
    );

    Assert.That(refused!.Errors.Single(), Is.InstanceOf<PreFlightError.CacheManifestRefused>());
    Assert.That(File.ReadAllBytes(_cachePath), Is.EqualTo(before));
  }
}
