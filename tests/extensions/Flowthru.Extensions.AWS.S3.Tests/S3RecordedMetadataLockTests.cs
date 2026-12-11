using Flowthru.Data.Catalog;
using Flowthru.Data.Schema;
using Flowthru.Flow;
using Flowthru.Hosting;
using Flowthru.State;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Flowthru.Extensions.AWS.S3.Tests;

/// <summary>
/// Recorded metadata kept on S3 holds its state lock in the object
/// <c>&lt;key&gt;.lock</c> beside it: a run takes and releases it, and
/// <c>flowthru unlock</c> sees it.
/// </summary>
[TestFixture]
[Category("AwsS3")]
public class S3RecordedMetadataLockTests
{
  private string _root = null!;

  [SetUp]
  public void SetUp()
  {
    _root = Path.Combine(Path.GetTempPath(), $"flowthru-s3-lock-{Guid.NewGuid():N}");
    Directory.CreateDirectory(Path.Combine(_root, "demo"));
    File.WriteAllText(Path.Combine(_root, "demo", "seed.json"), """[{"id":1,"sku":"ABC"}]""");
  }

  [TearDown]
  public void TearDown()
  {
    try
    {
      Directory.Delete(_root, recursive: true);
    }
    catch (IOException) { }
  }

  private sealed class Catalog : CatalogAbstract
  {
    public IItem<IEnumerable<S3Order>> Seed =>
      Declare(
        Item.Of<IEnumerable<S3Order>>("Seed").Bind(b => b.Json().OnS3("demo").At("seed.json"))
      );

    public IItem<IEnumerable<S3Order>> Copy =>
      Declare(
        Item.Of<IEnumerable<S3Order>>("Copy").Bind(b => b.Json().OnS3("demo").At("copy.json"))
      );
  }

  private ServiceProvider Host()
  {
    var services = new ServiceCollection();
    services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
    services.AddFlowthru(b =>
    {
      b.UseLocalS3(_root);
      b.RegisterCatalog(_ => new Catalog());
      b.RegisterFlow<Catalog>(
        "main",
        c =>
          FlowBuilder.CreateFlow(
            "main",
            p => p.AddStep("copy", (IEnumerable<S3Order> r) => r, c.Seed, c.Copy)
          )
      );
      b.UseRecordedMetadataStorage(m => m.Json().OnS3("demo").At("state/metadata.json"));
    });
    return services.BuildServiceProvider();
  }

  [Test]
  public async Task ARun_TakesAndReleasesTheLockObjectBesideTheMetadata()
  {
    using var host = Host();

    var result = await host.GetRequiredService<IFlowthruService>().RunAsync();

    Assert.That(result.IsSuccess, Is.True, result.FirstFailure?.Error.Message);
    Assert.That(File.Exists(Path.Combine(_root, "demo", "state", "metadata.json.lock")), Is.True);
    var status = (await host.GetRequiredService<StateLocks>().ListAsync()).Single();
    Assert.That(status.Location, Is.EqualTo("s3://demo/state/metadata.json.lock"));
    Assert.That(status.CanLock, Is.True);
    Assert.That(status.Holders, Is.Empty, "the run released it");
  }
}
