using System.Text;
using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;
using Flowthru.Data.Storage.S3;
using Flowthru.Extensions.AWS.S3.Tests.Backends;
using Flowthru.Extensions.AWS.S3.Tests.Support;
using Flowthru.Flow;
using Flowthru.Hosting;
using Flowthru.Validation.Runtime;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Flowthru.Extensions.AWS.S3.Tests;

/// <summary>
/// An item on S3 declared <c>.Staged()</c>: its staging item is the same
/// object name under <c>.staging/</c> beside it, audited there, and published
/// in place by a server-side copy that leaves no staging object behind. Over
/// the offline gateway always, and over a live bucket (S3 or MinIO) when one
/// is configured. The recorded metadata lives on the same store, so its
/// state lock (and the probe of its conditional writes) runs there too.
/// </summary>
[TestFixture(typeof(LocalFileS3Backend))]
[TestFixture(typeof(LiveS3Backend))]
[Category("AwsS3")]
public sealed class S3StagedItemTests<TBackend>
  where TBackend : IS3GatewayBackend, new()
{
  private TBackend _backend = default!;
  private S3GatewayContext _ctx = null!;

  [OneTimeSetUp]
  public async Task GateAndInitialiseBackend()
  {
    _backend = new TBackend();
    foreach (var capability in _backend.RequiredCapabilities)
      Assume.That(capability.IsAvailable(), $"[{capability.Name}] {capability.MissingMessage}");
    await _backend.InitializeAsync();
  }

  [OneTimeTearDown]
  public async Task ReleaseBackendResources()
  {
    if (_backend is not null)
      await _backend.Cleanup();
  }

  [SetUp]
  public void FreshContext() => _ctx = _backend.CreateResource();

  private sealed class Catalog(string bucket, string prefix) : CatalogAbstract
  {
    public IItem<IEnumerable<S3Order>> Seed =>
      Declare(
        Item.Of<IEnumerable<S3Order>>("Seed")
          .Bind(b => b.Json().OnS3(bucket).At($"{prefix}seed.json"))
      );

    public IItem<IEnumerable<S3Order>> Orders =>
      Declare(
        Item.Of<IEnumerable<S3Order>>("Orders")
          .CheckEach(
            condition: o => o.Sku.Length > 0,
            label: "sku should not be blank",
            at: CheckAt.AfterWrite
          )
          .Staged()
          .Bind(b => b.Json().OnS3(bucket).At($"{prefix}out/orders.json"))
      );
  }

  private ServiceProvider Host()
  {
    var services = new ServiceCollection();
    services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
    var (bucket, prefix) = (_ctx.Bucket, _ctx.KeyPrefix);
    services.AddFlowthru(b =>
    {
      b.UseS3(_ctx.Gateway);
      b.RegisterCatalog(_ => new Catalog(bucket, prefix));
      b.RegisterFlow<Catalog>(
        "main",
        c =>
          FlowBuilder.CreateFlow(
            "main",
            p => p.AddStep("copy", (IEnumerable<S3Order> r) => r, c.Seed, c.Orders)
          )
      );
      b.UseCacheStorage(m => m.Json().OnS3(bucket).At($"{prefix}state/cache.json"));
      b.UseRecordedMetadataStorage(m => m.Json().OnS3(bucket).At($"{prefix}state/metadata.json"));
    });
    return services.BuildServiceProvider();
  }

  private Task Put(string key, string json) =>
    _ctx.Gateway.PutObject(
      _ctx.Bucket,
      _ctx.Key(key),
      new MemoryStream(Encoding.UTF8.GetBytes(json)),
      default
    );

  private async Task<string?> Get(string key)
  {
    if (!await _ctx.Gateway.ObjectExists(_ctx.Bucket, _ctx.Key(key), default))
      return null;
    await using var stream = await _ctx.Gateway.GetObject(_ctx.Bucket, _ctx.Key(key), default);
    using var reader = new StreamReader(stream);
    return await reader.ReadToEndAsync();
  }

  [Test]
  public async Task AStagedItem_IsAuditedBesideIt_AndPublishedInPlace()
  {
    await Put("seed.json", """[{"id":1,"sku":"NEW"}]""");
    await Put("out/orders.json", """[{"id":0,"sku":"OLD"}]""");
    using var host = Host();

    var result = await host.GetRequiredService<IFlowthruService>().RunAsync();

    Assert.That(result.IsSuccess, Is.True, string.Join("; ", result.StepResults));
    Assert.That(await Get("out/orders.json"), Does.Contain("NEW"));
    Assert.That(
      await Get("out/.staging/orders.json"),
      Is.Null,
      "published in place: the staging object moved into the item's"
    );
  }

  [Test]
  public async Task AFailedAudit_KeepsTheItem_AndTheStagingObjectForInspection()
  {
    await Put("seed.json", """[{"id":1,"sku":""}]""");
    await Put("out/orders.json", """[{"id":0,"sku":"OLD"}]""");
    using var host = Host();

    var result = await host.GetRequiredService<IFlowthruService>().RunAsync();

    Assert.That(result.IsSuccess, Is.False);
    var cause = (RuntimeError.CheckFailed)
      ((RuntimeError.StepFailed)result.FirstFailure!.Error).Cause;
    Assert.That(cause.ItemLabel, Is.EqualTo("Orders.Staging"));
    Assert.That(await Get("out/orders.json"), Does.Contain("OLD"));
    Assert.That(
      await Get("out/.staging/orders.json"),
      Does.Contain("\"id\": 1").Or.Contain("\"id\":1")
    );
  }
}
