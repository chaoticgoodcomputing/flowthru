using System.Net;
using System.Net.Http.Headers;
using Flowthru.Data.Catalog;
using Flowthru.Data.Storage;
using Flowthru.Data.Storage.Http;
using Flowthru.Tests.Kits;
using Flowthru.Tests.Kits.Catalog;

namespace Flowthru.Extensions.Http.Tests.Laws;

/// <summary>
/// Runs <see cref="IStorageMediumFactoryLaws{TMedium}"/> against
/// <see cref="HttpMediumFactory"/>, building plain media and, with a cache
/// configured, cached ones, over an in-memory web server.
/// </summary>
[LawsSubject(typeof(HttpMediumFactory))]
[TestFixture(false)]
[TestFixture(true)]
[Category("Http")]
public class HttpMediumFactoryLaws(bool cached) : IStorageMediumFactoryLaws<HttpMedium>
{
  private static readonly Uri BaseUri = new("https://example.com/data/");

  private InMemoryServer _server = null!;
  private string _cacheDir = null!;

  [SetUp]
  public void SetUp()
  {
    _server = new InMemoryServer();
    _cacheDir = Path.Combine(Path.GetTempPath(), $"flowthru-http-factory-laws-{Guid.NewGuid():N}");
  }

  [TearDown]
  public void TearDown()
  {
    _server.Dispose();
    if (Directory.Exists(_cacheDir))
      Directory.Delete(_cacheDir, recursive: true);
  }

  protected override IStorageMediumFactory<HttpMedium> CreateFactory() =>
    new HttpMediumFactory(
      new HttpClient(_server),
      cache: cached ? new HttpCacheOptions { Directory = _cacheDir } : null
    );

  protected override HttpMedium CreateDescription(string name) => new(BaseUri, $"{name}.bin");

  protected override Task Seed(HttpMedium description, byte[] bytes)
  {
    _server.Resources[description.Uri] = bytes;
    return Task.CompletedTask;
  }

  protected override int BackendOperations() => _server.Requests;

  /// <summary>Serves seeded resources by address, answers 404 for the rest, and counts requests.</summary>
  private sealed class InMemoryServer : HttpMessageHandler
  {
    public Dictionary<Uri, byte[]> Resources { get; } = new();

    public int Requests { get; private set; }

    protected override Task<HttpResponseMessage> SendAsync(
      HttpRequestMessage request,
      CancellationToken cancellationToken
    )
    {
      Requests++;
      if (!Resources.TryGetValue(request.RequestUri!, out var bytes))
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));

      var response = new HttpResponseMessage(HttpStatusCode.OK)
      {
        Content = new ByteArrayContent(request.Method == HttpMethod.Head ? [] : bytes),
      };
      response.Headers.ETag = new EntityTagHeaderValue($"\"{Convert.ToHexString(bytes)}\"");
      return Task.FromResult(response);
    }
  }
}
