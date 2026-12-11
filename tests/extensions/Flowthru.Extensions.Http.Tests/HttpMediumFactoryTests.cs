using System.Net;
using Flowthru.Data.Catalog;
using Flowthru.Data.Storage.Http;

namespace Flowthru.Extensions.Http.Tests;

/// <summary>
/// <see cref="HttpMediumFactory"/> builds a plain medium, or a cached one
/// when a cache is configured, at the resource's joined address.
/// </summary>
[TestFixture]
[Category("Http")]
public class HttpMediumFactoryTests
{
  private string _cacheDir = null!;

  [SetUp]
  public void SetUp()
  {
    _cacheDir = Path.Combine(Path.GetTempPath(), $"flowthru-http-factory-{Guid.NewGuid():N}");
  }

  [TearDown]
  public void TearDown()
  {
    if (Directory.Exists(_cacheDir))
      Directory.Delete(_cacheDir, recursive: true);
  }

  private static readonly HttpMedium Rates = new(new Uri("https://example.com/data/"), "rates.csv");

  [Test]
  public void NoCache_BuildsAPlainMedium()
  {
    var factory = new HttpMediumFactory(new HttpClient(new FakeHandler(HttpStatusCode.OK, "")));

    var medium = factory.Create(Rates);

    Assert.That(medium, Is.InstanceOf<HttpStorageMedium>());
    Assert.That(medium, Is.Not.InstanceOf<CachedHttpStorageMedium>());
  }

  [Test]
  public void WithACache_BuildsACachedMedium()
  {
    var factory = new HttpMediumFactory(
      new HttpClient(new FakeHandler(HttpStatusCode.OK, "")),
      cache: new HttpCacheOptions { Directory = _cacheDir }
    );

    Assert.That(factory.Create(Rates), Is.InstanceOf<CachedHttpStorageMedium>());
  }

  [Test]
  public async Task TheMedium_RequestsTheJoinedAddress()
  {
    var handler = new FakeHandler(HttpStatusCode.OK, "a,b");
    var medium = new HttpMediumFactory(new HttpClient(handler)).Create(Rates);

    await medium.ReadStream().Run();

    Assert.That(
      handler.Requests.Select(r => r.RequestUri),
      Has.Member(new Uri("https://example.com/data/rates.csv"))
    );
  }
}
