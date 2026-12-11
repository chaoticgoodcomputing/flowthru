using Flowthru.Data.Catalog;
using Flowthru.Data.Storage.Http;
using Flowthru.Validation.Runtime;
using Flowthru.Validation.Runtime.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Flowthru.Hosting;

/// <summary>
/// Connect the host to web servers. Once <see cref="UseHttp(IFlowthruBuilder)"/>
/// is called, a catalog item bound to a web resource
/// (<c>.Bind(b =&gt; b.Csv().OnHttp("https://example.org/data/").At("rates.csv"))</c>)
/// reads it; any file format reads the same over HTTP as from disk.
/// </summary>
public static class HttpFlowthruBuilderExtensions
{
  /// <summary>
  /// Read catalog items from web servers. Configuration is bound from the
  /// <c>Flowthru:Http</c> section; properties not present in configuration
  /// retain their defaults.
  /// </summary>
  /// <example>
  /// <code>
  /// services.AddFlowthru(b =>
  /// {
  ///   b.UseHttp();
  ///   // An item binds .Bind(b =&gt; b.Json().OnHttp("https://host/").At("data.json")).
  ///   b.RegisterCatalog&lt;Catalog&gt;();
  /// });
  /// </code>
  /// </example>
  public static IFlowthruBuilder UseHttp(this IFlowthruBuilder builder)
  {
    if (builder is null)
      throw new ArgumentNullException(nameof(builder));

    builder
      .Services.AddOptions<HttpOptions>()
      .Configure<IConfiguration>((opts, cfg) => cfg.GetSection("Flowthru:Http").Bind(opts))
      .ValidateOnStart();

    builder.Services.TryAddSingleton<IStorageMediumFactory<HttpMedium>, HttpMediumFactory>();

    // Conflict gating (#104): resolves the opt-in per-host
    // concurrency cap (HttpOptions.MaxConcurrentRequestsPerHost) into an
    // enforced capacity. A no-op unless a cap is set — HTTP is unbounded
    // and parallel-safe by default. TryAddEnumerable keeps it idempotent.
    builder.Services.TryAddEnumerable(
      ServiceDescriptor.Singleton<IServiceProfileContributor, HttpEndpointProfileContributor>()
    );

    return builder;
  }

  /// <summary>
  /// Read catalog items from web servers, with code-first option overrides. The
  /// callback runs after configuration-section binding, so it can
  /// selectively override individual values.
  /// </summary>
  /// <example>
  /// <code>
  /// b.UseHttp(http =>
  /// {
  ///   http.Timeout = TimeSpan.FromMinutes(15);
  ///   http.UserAgent = "MyOrg-Pipeline/2.0";
  ///   http.Cache = new HttpCacheOptions { Directory = "/var/cache/flowthru" };
  /// });
  /// </code>
  /// </example>
  public static IFlowthruBuilder UseHttp(
    this IFlowthruBuilder builder,
    Action<HttpOptions> configure
  )
  {
    if (builder is null)
      throw new ArgumentNullException(nameof(builder));
    if (configure is null)
      throw new ArgumentNullException(nameof(configure));

    builder.UseHttp();
    builder.Services.PostConfigure(configure);
    return builder;
  }
}
