using Flowthru.Data.Catalog;
using Microsoft.Extensions.Options;

namespace Flowthru.Data.Storage.Http;

/// <summary>
/// Builds the live medium for an <see cref="HttpMedium"/>. Registered by
/// <c>UseHttp()</c>; register one yourself to supply your own
/// <see cref="HttpClient"/> (a test handler, a configured client).
/// </summary>
/// <remarks>
/// When a cache is configured (<see cref="HttpOptions.Cache"/>), the factory
/// builds a <see cref="CachedHttpStorageMedium"/> that keeps response bodies
/// on disk and uses conditional-GET semantics to avoid redundant downloads.
/// Otherwise it builds the plain <see cref="HttpStorageMedium"/>. Both are
/// read-only and stream.
/// </remarks>
public sealed class HttpMediumFactory : IStorageMediumFactory<HttpMedium>
{
  private readonly HttpClient _httpClient;
  private readonly HttpCacheOptions? _cache;
  private readonly int _maxConcurrentRequestsPerHost;

  /// <summary>A factory configured from the host's <see cref="HttpOptions"/>.</summary>
  public HttpMediumFactory(IOptions<HttpOptions> options)
  {
    ArgumentNullException.ThrowIfNull(options);
    var opts = options.Value;
    _httpClient = opts.CreateClient();
    _cache = opts.Cache;
    _maxConcurrentRequestsPerHost = opts.MaxConcurrentRequestsPerHost;
  }

  /// <summary>
  /// A factory over <paramref name="httpClient"/>, with an optional disk
  /// <paramref name="cache"/> and an optional per-host concurrency cap.
  /// </summary>
  public HttpMediumFactory(
    HttpClient httpClient,
    HttpCacheOptions? cache = null,
    int maxConcurrentRequestsPerHost = int.MaxValue
  )
  {
    _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
    _cache = cache;
    _maxConcurrentRequestsPerHost = maxConcurrentRequestsPerHost;
  }

  /// <inheritdoc/>
  public IStorageMedium Create(HttpMedium medium)
  {
    ArgumentNullException.ThrowIfNull(medium);
    return _cache is not null
      ? new CachedHttpStorageMedium(
        medium.Uri,
        _httpClient,
        _cache.Directory,
        _cache.MaxAge,
        _maxConcurrentRequestsPerHost
      )
      : new HttpStorageMedium(medium.Uri, _httpClient, _maxConcurrentRequestsPerHost);
  }
}
