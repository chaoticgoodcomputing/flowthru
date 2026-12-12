using System.Net;
using System.Net.Http.Headers;
using Flowthru.Data.Storage;
using Flowthru.Data.Storage.Http;
using Flowthru.Tests.Kits;
using Flowthru.Tests.Kits.Storage;

namespace Flowthru.Extensions.Http.Tests.Laws;

/// <summary>
/// An in-process HTTP server for the laws: GET and HEAD of the documents it
/// holds, each with an ETag (a conditional GET whose ETag matches gets 304),
/// and 404 for anything else.
/// </summary>
internal sealed class DocumentServer : HttpMessageHandler
{
  private readonly Dictionary<string, (byte[] Body, string ETag)> _documents = new();
  private int _version;

  public static Uri Base { get; } = new("https://laws.example/");

  /// <summary>Hold <paramref name="body"/> at <paramref name="path"/>, with a new ETag.</summary>
  public Uri Put(string path, byte[] body)
  {
    lock (_documents)
      _documents[path] = (body, $"\"v{Interlocked.Increment(ref _version)}\"");
    return new Uri(Base, path);
  }

  /// <summary>Give the document at <paramref name="path"/> a new ETag, as a server does when it changes.</summary>
  public void Touch(string path)
  {
    lock (_documents)
      _documents[path] = (_documents[path].Body, $"\"v{Interlocked.Increment(ref _version)}\"");
  }

  protected override Task<HttpResponseMessage> SendAsync(
    HttpRequestMessage request,
    CancellationToken cancellationToken
  )
  {
    (byte[] Body, string ETag) document;
    lock (_documents)
    {
      if (!_documents.TryGetValue(request.RequestUri!.AbsolutePath.TrimStart('/'), out document))
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
    }

    if (request.Headers.TryGetValues("If-None-Match", out var tags) && tags.Contains(document.ETag))
      return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotModified));

    var response = new HttpResponseMessage(HttpStatusCode.OK)
    {
      Content =
        request.Method == HttpMethod.Head
          ? new ByteArrayContent([])
          : new ByteArrayContent(document.Body),
    };
    response.Headers.ETag = new EntityTagHeaderValue(document.ETag);
    return Task.FromResult(response);
  }
}

/// <summary>Builds an HTTP medium over a <see cref="DocumentServer"/>.</summary>
public abstract class HttpMediumLawsBase : IStorageMediumLaws
{
  private DocumentServer _server = null!;

  /// <summary>A scratch directory the cached medium keeps its cache in.</summary>
  protected string CacheDirectory { get; private set; } = null!;

  [SetUp]
  public void StartServer()
  {
    _server = new DocumentServer();
    CacheDirectory = Path.Combine(Path.GetTempPath(), $"flowthru-http-laws-{Guid.NewGuid():N}");
  }

  [TearDown]
  public void StopServer()
  {
    _server.Dispose();
    if (Directory.Exists(CacheDirectory))
      Directory.Delete(CacheDirectory, recursive: true);
  }

  /// <summary>Build the medium under test reading <paramref name="uri"/> through <paramref name="client"/>.</summary>
  private protected abstract IStorageMedium Over(Uri uri, HttpClient client);

  protected override IStorageMedium CreateMedium() =>
    Over(new Uri(DocumentServer.Base, $"missing-{Guid.NewGuid():N}.json"), new HttpClient(_server));

  protected override Task<IStorageMedium> CreateMediumHolding(byte[] payload) =>
    Task.FromResult(
      Over(_server.Put($"held-{Guid.NewGuid():N}.json", payload), new HttpClient(_server))
    );
}

/// <summary>Runs <see cref="IStorageMediumLaws"/> against <see cref="HttpStorageMedium"/> (read-only).</summary>
[LawsSubject(typeof(HttpStorageMedium))]
[TestFixture]
public class HttpStorageMediumLaws : HttpMediumLawsBase
{
  private protected override IStorageMedium Over(Uri uri, HttpClient client) =>
    new HttpStorageMedium(uri, client);
}

/// <summary>Runs <see cref="IStorageMediumLaws"/> against <see cref="CachedHttpStorageMedium"/> (read-only).</summary>
[LawsSubject(typeof(CachedHttpStorageMedium))]
[TestFixture]
public class CachedHttpStorageMediumLaws : HttpMediumLawsBase
{
  private protected override IStorageMedium Over(Uri uri, HttpClient client) =>
    new CachedHttpStorageMedium(uri, client, CacheDirectory, TimeSpan.FromHours(1));
}

/// <summary>
/// Builds an HTTP medium over a document a <see cref="DocumentServer"/>
/// holds; the mutation gives the document a new ETag.
/// </summary>
public abstract class HttpFingerprintLawsBase : ISupportsFingerprintLaws
{
  private DocumentServer _server = null!;
  private string? _path;

  /// <summary>A scratch directory the cached medium keeps its cache in.</summary>
  protected string CacheDirectory { get; private set; } = null!;

  [SetUp]
  public void StartServer()
  {
    _server = new DocumentServer();
    CacheDirectory = Path.Combine(Path.GetTempPath(), $"flowthru-http-fp-laws-{Guid.NewGuid():N}");
  }

  [TearDown]
  public void StopServer()
  {
    _server.Dispose();
    if (Directory.Exists(CacheDirectory))
      Directory.Delete(CacheDirectory, recursive: true);
  }

  /// <summary>Build the medium under test reading <paramref name="uri"/> through <paramref name="client"/>.</summary>
  private protected abstract ISupportsFingerprint Over(Uri uri, HttpClient client);

  protected override ISupportsFingerprint CreateProbe()
  {
    _path = $"doc-{Guid.NewGuid():N}.json";
    return Over(_server.Put(_path, "[]"u8.ToArray()), new HttpClient(_server));
  }

  protected override Task Mutate(ISupportsFingerprint probe)
  {
    _server.Touch(_path ?? throw new InvalidOperationException("CreateProbe was not called."));
    return Task.CompletedTask;
  }
}

/// <summary>Runs <see cref="ISupportsFingerprintLaws"/> against <see cref="HttpStorageMedium"/>.</summary>
[LawsSubject(typeof(HttpStorageMedium))]
[TestFixture]
public class HttpStorageMediumFingerprintLaws : HttpFingerprintLawsBase
{
  private protected override ISupportsFingerprint Over(Uri uri, HttpClient client) =>
    new HttpStorageMedium(uri, client);
}

/// <summary>
/// Runs <see cref="ISupportsFingerprintLaws"/> against
/// <see cref="CachedHttpStorageMedium"/> with a cold cache, where the
/// fingerprint revalidates against the server.
/// </summary>
[LawsSubject(typeof(CachedHttpStorageMedium))]
[TestFixture]
public class CachedHttpStorageMediumFingerprintLaws : HttpFingerprintLawsBase
{
  private protected override ISupportsFingerprint Over(Uri uri, HttpClient client) =>
    new CachedHttpStorageMedium(uri, client, CacheDirectory, TimeSpan.FromHours(1));
}
