using Flowthru.Core.Tests.Storage;
using Flowthru.Data.Catalog;
using Flowthru.Data.Storage;
using Flowthru.Flow;
using Flowthru.Hosting;
using Flowthru.Prelude;
using Flowthru.Tests.Kits.Catalog;
using Microsoft.Extensions.DependencyInjection;

namespace Flowthru.Core.Tests.Validation;

/// <summary>
/// Pre-flight removes the hidden staging an earlier run left beside the
/// flow's output items, before the run writes; a dry run writes nothing and
/// so leaves it.
/// </summary>
[TestFixture]
public class StagedLeftoverPreFlightTests
{
  private string _dir = null!;

  [SetUp]
  public void SetUp()
  {
    _dir = Path.Combine(Path.GetTempPath(), $"flowthru-preflight-leftover-{Guid.NewGuid():N}");
    Directory.CreateDirectory(_dir);
  }

  [TearDown]
  public void TearDown()
  {
    if (Directory.Exists(_dir))
      Directory.Delete(_dir, recursive: true);
  }

  private string Leftover => Path.Combine(_dir, ".out.json.flowthru-staged-0123");

  private IFlowthruService Service()
  {
    var input = TestItems.Over<IEnumerable<TestRow>>(
      "In",
      new MemoryStorageAdapter<IEnumerable<TestRow>>()
    );
    var output = TestItems.Over<IEnumerable<TestRow>>(
      "Out",
      new ComposedStorageAdapter<IEnumerable<TestRow>, TestRow>(
        medium: new FileStorageMedium(Path.Combine(_dir, "out.json")),
        format: new JsonFormatSerializer<TestRow>(),
        container: new EnumerableContainerAdapter<TestRow>()
      )
    );
    input.Save([new TestRow { Id = 1, Name = "a" }]).Run().GetAwaiter().GetResult();
    var services = new ServiceCollection();
    services.AddFlowthru(b =>
    {
      b.RegisterCatalog(_ => new EmptyCatalog());
      b.RegisterFlow(
        "copy",
        () =>
          FlowBuilder.CreateFlow(
            "copy",
            p =>
              p.AddStep<IEnumerable<TestRow>, IEnumerable<TestRow>>("copy", r => r, input, output)
          )
      );
    });
    return services.BuildServiceProvider().GetRequiredService<IFlowthruService>();
  }

  [Test]
  public async Task ARun_RemovesLeftoverStagingBesideItsOutputs()
  {
    File.WriteAllText(Leftover, "half-written");
    // A crashed run's: written longer than a lease ago.
    File.SetLastWriteTimeUtc(Leftover, DateTime.UtcNow - TimeSpan.FromHours(1));

    var result = await Service()
      .RunAsync(
        flowLabel: null,
        new ExecutionOptions { ValidationDepth = ValidationDepth.Hermetic }
      );

    Assert.That(result.HasFailures, Is.False);
    Assert.That(File.Exists(Leftover), Is.False);
    Assert.That(File.Exists(Path.Combine(_dir, "out.json")), Is.True);
  }

  [Test]
  public async Task ADryRun_LeavesLeftoverStaging()
  {
    File.WriteAllText(Leftover, "half-written");

    await Service()
      .RunAsync(
        flowLabel: null,
        new ExecutionOptions
        {
          ValidationDepth = ValidationDepth.Hermetic,
          DryRun = DryRunOption.On,
        }
      );

    Assert.That(File.Exists(Leftover), Is.True);
  }

  public sealed class EmptyCatalog : CatalogAbstract { }
}
