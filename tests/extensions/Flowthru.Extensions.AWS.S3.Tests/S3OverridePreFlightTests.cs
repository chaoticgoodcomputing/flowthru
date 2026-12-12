using Flowthru.Data.Catalog;
using Flowthru.Data.Storage.S3.Local;
using Flowthru.Flow;
using Flowthru.Hosting;
using Flowthru.Validation.PreFlight;
using Flowthru.Validation.Runtime;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Flowthru.Extensions.AWS.S3.Tests;

/// <summary>
/// An item on S3 reads <c>Bucket</c> and <c>Key</c>. A configured
/// <c>Path</c>, as for a local file, reaches nothing, so it fails pre-flight
/// (FT3017) instead of leaving the item where the code put it.
/// </summary>
[TestFixture]
[Category("AwsS3")]
public class S3OverridePreFlightTests
{
  public sealed class LakeCatalog : CatalogAbstract
  {
    public IItem<IEnumerable<S3Order>> Orders =>
      Declare(
        Item.Of<IEnumerable<S3Order>>("Orders").Bind(b => b.Json().OnS3("lake").At("orders.json"))
      );

    public IItem<int> Count => Declare(Item.Of<int>("Count"));
  }

  private string _root = null!;

  [SetUp]
  public void SetUp()
  {
    _root = Path.Combine(Path.GetTempPath(), $"flowthru-s3-overrides-{Guid.NewGuid():N}");
    Directory.CreateDirectory(_root);
  }

  [TearDown]
  public void TearDown()
  {
    if (Directory.Exists(_root))
      Directory.Delete(_root, recursive: true);
  }

  private ServiceProvider Host(Dictionary<string, string?> configuration)
  {
    var services = new ServiceCollection();
    services.AddFlowthru(b =>
    {
      b.UseConfiguration(new ConfigurationBuilder().AddInMemoryCollection(configuration).Build());
      b.UseLocalS3(_root);
      b.RegisterCatalog<LakeCatalog>();
      b.RegisterFlow<LakeCatalog>(
        "main",
        c =>
          FlowBuilder.CreateFlow(
            "main",
            p => p.AddStep<IEnumerable<S3Order>, int>("count", o => o.Count(), c.Orders, c.Count)
          )
      );
    });
    return services.BuildServiceProvider();
  }

  [Test]
  public async Task APath_OnAnItemInS3_FailsPreFlight_NamingTheKeysItReads()
  {
    await using var sp = Host(new() { ["Flowthru:Catalog:Orders:Path"] = "/srv/orders.json" });

    var result = await sp.GetRequiredService<IFlowthruService>()
      .RunAsync("main", new ExecutionOptions { ValidationDepth = ValidationDepth.None });

    Assert.That(result.IsSuccess, Is.False);
    var cause = (PreFlightError.OverrideReachesNothing)
      ((RuntimeError.PreFlightFailed)result.FirstFailure!.Error).Cause;
    Assert.That(cause.Key, Is.EqualTo("Flowthru:Catalog:Orders:Path"));
    Assert.That(cause.Binding, Is.EqualTo("json on s3"));
    Assert.That(cause.AcceptedKeys, Is.EqualTo(new[] { "Bucket", "Key" }));
  }

  [Test]
  public void TheListing_MarksThePath_AndAcceptsTheKey()
  {
    using var sp = Host(
      new()
      {
        ["Flowthru:Catalog:Orders:Path"] = "/srv/orders.json",
        ["Flowthru:Catalog:Orders:Key"] = "raw/orders.json",
      }
    );

    var orders = sp.GetRequiredService<CatalogInspector>()
      .List()
      .SelectMany(c => c.Items)
      .Single(i => i.Label == "Orders");

    Assert.That(
      orders.Binding!.IgnoredConfigurationKeys,
      Is.EqualTo(new[] { "Flowthru:Catalog:Orders:Path" })
    );
  }
}
