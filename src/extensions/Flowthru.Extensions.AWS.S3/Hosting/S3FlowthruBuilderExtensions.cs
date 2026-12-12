using Flowthru.Data.Catalog;
using Flowthru.Data.Storage.S3;
using Flowthru.Data.Storage.S3.Local;
using Flowthru.Validation.Runtime;
using Flowthru.Validation.Runtime.S3;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Flowthru.Hosting;

/// <summary>
/// Connect the host to S3. Once one of these is called, a catalog item bound
/// to an S3 object (<c>.Bind(b =&gt; b.Csv().OnS3("lake").At("orders.csv"))</c>)
/// reads and writes it; any file format works the same on S3 as on disk.
/// </summary>
/// <remarks>
/// <para>
/// <strong>The gateway is the swap point.</strong> <see cref="UseS3(IFlowthruBuilder)"/>
/// wires the AWS-backed gateway (credentials via the standard SDK chain);
/// <see cref="UseLocalS3"/> wires the shipped file-backed stub for offline
/// development; <see cref="UseS3(IFlowthruBuilder, IS3Gateway)"/> wires any
/// gateway you supply. The provider, the medium, and every catalog item are
/// identical across all three.
/// </para>
/// </remarks>
public static class S3FlowthruBuilderExtensions
{
  /// <summary>
  /// Connect to AWS S3. Configuration is bound from the <c>Flowthru:S3</c>
  /// section; credentials resolve via the standard SDK chain (environment,
  /// profile, instance role).
  /// </summary>
  /// <example>
  /// <code>
  /// services.AddFlowthru(b =>
  /// {
  ///   b.UseS3();
  ///   // An item binds .Bind(b =&gt; b.Json().OnS3("bucket").At("key.json")).
  ///   b.RegisterCatalog&lt;Catalog&gt;();
  /// });
  /// </code>
  /// </example>
  public static IFlowthruBuilder UseS3(this IFlowthruBuilder builder)
  {
    if (builder is null)
      throw new ArgumentNullException(nameof(builder));

    builder
      .Services.AddOptions<S3Options>()
      .Configure<IConfiguration>((opts, cfg) => cfg.GetSection("Flowthru:S3").Bind(opts))
      .ValidateOnStart();

    builder.Services.AddSingleton<IS3Gateway, AmazonS3Gateway>();
    return RegisterMedium(builder);
  }

  /// <summary>
  /// Connect to AWS S3 with code-first option overrides. The callback
  /// runs after configuration-section binding, so it can selectively override
  /// individual values (region, endpoint, path-style).
  /// </summary>
  /// <example>
  /// <code>
  /// b.UseS3(s3 =>
  /// {
  ///   s3.Region = "us-west-2";
  ///   s3.ServiceUrl = "http://localhost:9000"; // MinIO / LocalStack
  ///   s3.ForcePathStyle = true;
  /// });
  /// </code>
  /// </example>
  public static IFlowthruBuilder UseS3(this IFlowthruBuilder builder, Action<S3Options> configure)
  {
    if (builder is null)
      throw new ArgumentNullException(nameof(builder));
    if (configure is null)
      throw new ArgumentNullException(nameof(configure));

    builder.UseS3();
    builder.Services.PostConfigure(configure);
    return builder;
  }

  /// <summary>
  /// Connect to S3 through an explicit <see cref="IS3Gateway"/> — the
  /// swap point. Pass the offline <see cref="LocalFileS3Gateway"/>, a gateway
  /// wired to LocalStack/MinIO, or any custom gateway, with no change to the
  /// catalog or the flow.
  /// </summary>
  /// <param name="builder">The Flowthru builder.</param>
  /// <param name="gateway">The gateway every S3 item routes through.</param>
  public static IFlowthruBuilder UseS3(this IFlowthruBuilder builder, IS3Gateway gateway)
  {
    if (builder is null)
      throw new ArgumentNullException(nameof(builder));
    if (gateway is null)
      throw new ArgumentNullException(nameof(gateway));

    builder.Services.AddSingleton(gateway);
    return RegisterMedium(builder);
  }

  /// <summary>
  /// Connect to the shipped file-based stand-in for S3, rooted at
  /// <paramref name="rootDirectory"/> — a fully offline stand-in for S3 with no
  /// AWS account, credentials, or network. Each object lands at
  /// <c>{rootDirectory}/{bucket}/{key}</c>. For local development, demos, and
  /// tests; not for shared or production storage.
  /// </summary>
  public static IFlowthruBuilder UseLocalS3(this IFlowthruBuilder builder, string rootDirectory)
  {
    if (builder is null)
      throw new ArgumentNullException(nameof(builder));
    return builder.UseS3(new LocalFileS3Gateway(rootDirectory));
  }

  private static IFlowthruBuilder RegisterMedium(IFlowthruBuilder builder)
  {
    // Resolve the read profile for the medium's shared memory-domain dependency
    // (#111). Registered on every UseS3 path; a no-op until a finite
    // MaxConcurrentReads is declared, so default behaviour is unchanged.
    builder.Services.TryAddEnumerable(
      ServiceDescriptor.Singleton<IServiceProfileContributor, S3ReadProfileContributor>()
    );

    builder.Services.TryAddSingleton<IStorageMediumFactory<S3Medium>>(sp => new S3MediumFactory(
      sp.GetRequiredService<IS3Gateway>(),
      sp.GetService<IOptions<S3Options>>()?.Value.MaxConcurrentReads ?? int.MaxValue
    ));
    return builder;
  }
}
