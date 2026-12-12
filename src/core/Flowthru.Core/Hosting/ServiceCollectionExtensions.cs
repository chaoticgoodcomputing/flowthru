using Flowthru.Caching;
using Flowthru.Data.Catalog;
using Flowthru.Data.Storage;
using Flowthru.Flow;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Flowthru.Hosting;

/// <summary>
/// DI registration entry point. <c>services.AddFlowthru(b =&gt; …)</c>
/// is the canonical authoring shape for hosting Flowthru inside a
/// .NET app — the lambda receives an
/// <see cref="IFlowthruBuilder"/> and registers a catalog factory,
/// flow factories, validation hooks, and metadata providers.
/// </summary>
public static class ServiceCollectionExtensions
{
  /// <summary>
  /// Register Flowthru in <paramref name="services"/>. Inside the
  /// configuration callback, register at least one catalog and one
  /// flow; <see cref="IFlowthruService"/> is bound as a singleton
  /// you can resolve from DI.
  /// </summary>
  public static IServiceCollection AddFlowthru(
    this IServiceCollection services,
    Action<IFlowthruBuilder> configure
  )
  {
    if (services is null)
      throw new ArgumentNullException(nameof(services));
    if (configure is null)
      throw new ArgumentNullException(nameof(configure));

    var builder = new FlowthruServiceBuilder(services);
    configure(builder);

    // Logging registration — the engine and every step share one
    // ILogger (category "Flowthru"). The shared
    // ILogger resolves to whatever ILoggerFactory the host wired via
    // AddLogging(); if no factory is registered, the lambda falls
    // back to NullLoggerFactory.Instance and calls are silently
    // dropped. Avoid TryAdd<NullLoggerFactory> here — AddLogging()
    // also uses TryAdd, so whichever runs first wins, and an eager
    // NullLoggerFactory registration would block a real factory the
    // host registers afterward.
    services.TryAddSingleton<ILogger>(sp =>
      (sp.GetService<ILoggerFactory>() ?? NullLoggerFactory.Instance).CreateLogger("Flowthru")
    );

    // Default scheduler — TryAdd lets a host register its own
    // IFlowScheduler before AddFlowthru and have that win, the same
    // way TryAddSingleton works for any DI default.
    services.TryAddSingleton<IFlowScheduler, ParallelFlowScheduler>();

    // Service-profile provider — composes every registered
    // IServiceProfileContributor by conservative meet. With no contributors it returns Unbounded for everything, so conflict
    // gating is a no-op until an extension declares a resource's capacity.
    // TryAdd preserves any provider a host registered ahead of AddFlowthru.
    services.TryAddSingleton<IServiceProfileProvider>(sp => new CompositeServiceProfileProvider(
      sp.GetServices<IServiceProfileContributor>()
    ));

    // Execution defaults (Parallelism, …) flow through the standard
    // Options pipeline so they can be set via ConfigureExecution(...)
    // or bound from appsettings. The validator turns a nonsensical
    // value into a pre-flight failure (when the options are first
    // resolved, before any flow logic runs) instead of the scheduler
    // silently clamping it at runtime. ValidateOnStart upgrades that to
    // host-startup time under a generic host.
    services
      .AddOptions<ExecutionDefaults>()
      .Validate(d => d.Parallelism >= 1, "Flowthru: ExecutionDefaults.Parallelism must be >= 1.")
      .Validate(
        d => d.StateLockLease >= ExecutionDefaults.MinimumStateLockLease,
        "Flowthru: ExecutionDefaults.StateLockLease must be at least 3 seconds."
      )
      .ValidateOnStart();

    // Default cache manifest storage — TryAdd preserves any prior
    // UseCacheStorage(...) registration from the configure callback.
    // Phase 6 of the smart-caching RFC: framework-managed item, not
    // part of any user-visible DAG.
    services.TryAddSingleton<IItem<CacheManifest>>(sp =>
      CacheStorage.Bind(sp, CacheStorage.DefaultBinding)
    );

    // Recorded metadata: durable state (invalid-item marks) kept apart from
    // the cache. A catalog may bind its own; this is the host's, shared by
    // every catalog that doesn't. TryAdd preserves UseRecordedMetadataStorage.
    services.TryAddSingleton<IItem<Flowthru.State.RecordedMetadata>>(sp =>
      RecordedMetadataStorage.Bind(sp, RecordedMetadataStorage.DefaultBinding)
    );
    services.AddSingleton<Flowthru.State.IDocumentUpgrader, CacheManifestUpgrader>();
    services.AddSingleton<
      Flowthru.State.IDocumentUpgrader,
      Flowthru.State.RecordedMetadataOwnershipUpgrader
    >();
    services.AddSingleton<
      Flowthru.State.IDocumentUpgrader,
      Flowthru.State.RecordedMetadataMarkFailuresUpgrader
    >();
    services.AddSingleton<
      Flowthru.State.IDocumentUpgrader,
      Flowthru.State.RecordedMetadataTableOwnershipUpgrader
    >();
    // The state lock's protocol, with the host's lease; a host (or a test)
    // may register its own clock and timings first.
    services.TryAddSingleton(sp => new Flowthru.State.StateLocking(
      sp.GetService<TimeProvider>(),
      lease: sp.GetService<IOptions<ExecutionDefaults>>()?.Value.StateLockLease
    ));
    services.AddSingleton(sp => new Flowthru.State.StateLocks(
      sp,
      sp.GetRequiredService<FlowthruServiceBuilder>()
    ));
    services.AddSingleton(sp => new Flowthru.State.StateMigrator(
      sp,
      sp.GetRequiredService<FlowthruServiceBuilder>()
    ));
    services.AddSingleton(sp => new Flowthru.State.NamespaceCleaner(
      sp,
      sp.GetRequiredService<FlowthruServiceBuilder>()
    ));
    services.AddSingleton(sp => new Flowthru.Data.Catalog.CatalogInspector(
      sp,
      sp.GetRequiredService<FlowthruServiceBuilder>()
    ));

    services.AddSingleton(builder);
    services.AddSingleton<IFlowthruService>(sp => new FlowthruService(
      sp,
      sp.GetRequiredService<FlowthruServiceBuilder>(),
      sp.GetRequiredService<ILogger>()
    ));
    return services;
  }
}
