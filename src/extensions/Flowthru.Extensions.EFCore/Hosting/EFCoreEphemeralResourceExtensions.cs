using Flowthru.Data.Storage.EFCore;
using Flowthru.Prelude;
using Flowthru.Validation.Runtime;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Flowthru.Hosting;

/// <summary>
/// Extension methods on <see cref="IFlowthruBuilder"/> that provision an
/// ephemeral EF Core database or schema around every flow run. The host owns
/// the lifecycle and the context factory comes from DI, so catalogs hold no
/// connections (ADR 0011).
/// </summary>
/// <remarks>
/// <code>
/// services.AddDbContextFactory&lt;StagingDbContext&gt;(o =&gt; o.UseNpgsql(connectionString));
/// services.AddFlowthru(b =&gt;
/// {
///   b.UseEphemeralSchema&lt;StagingDbContext&gt;("staging", o =&gt; o.PreserveOnFailure = true);
///   b.RegisterCatalog&lt;StagingCatalog&gt;();
/// });
/// </code>
/// <para>
/// The resource is acquired before pre-flight and released after the run,
/// beside every other <see cref="IFlowResourceProvider"/>. A dry run below
/// <c>Shallow</c> validation doesn't acquire it.
/// </para>
/// </remarks>
public static class EFCoreEphemeralResourceExtensions
{
  /// <summary>
  /// Provision a fresh database through <typeparamref name="TContext"/> before
  /// each run and drop it afterwards
  /// (<see cref="EFCoreLifecycleExtensions.EphemeralDatabase{TContext}"/>).
  /// </summary>
  /// <typeparam name="TContext">
  /// The EF Core context; register its factory with
  /// <c>services.AddDbContextFactory&lt;TContext&gt;(…)</c>.
  /// </typeparam>
  /// <param name="builder">The Flowthru builder.</param>
  /// <param name="dbPath">The database's name or path, for log messages.</param>
  /// <param name="configure">Optional configurator for <see cref="EphemeralDatabaseOptions"/>.</param>
  public static IFlowthruBuilder UseEphemeralDatabase<TContext>(
    this IFlowthruBuilder builder,
    string dbPath,
    Action<EphemeralDatabaseOptions>? configure = null
  )
    where TContext : DbContext
  {
    ArgumentNullException.ThrowIfNull(builder);
    ArgumentNullException.ThrowIfNull(dbPath);
    builder.Services.AddSingleton<IFlowResourceProvider>(
      sp => new EphemeralResourceProvider<TContext>(
        sp,
        factory => factory.EphemeralDatabase(dbPath, configure),
        $"EphemeralDatabase[{typeof(TContext).Name}]"
      )
    );
    return builder;
  }

  /// <summary>
  /// Provision a fresh PostgreSQL schema (and the model's tables in it)
  /// through <typeparamref name="TContext"/> before each run and drop it
  /// afterwards
  /// (<see cref="EFCoreLifecycleExtensions.EphemeralSchema{TContext}"/>).
  /// </summary>
  /// <typeparam name="TContext">
  /// The EF Core context, configured for <paramref name="schemaName"/>
  /// (typically <c>modelBuilder.HasDefaultSchema(schemaName)</c>); register
  /// its factory with <c>services.AddDbContextFactory&lt;TContext&gt;(…)</c>.
  /// </typeparam>
  /// <param name="builder">The Flowthru builder.</param>
  /// <param name="schemaName">The schema to provision and drop.</param>
  /// <param name="configure">Optional configurator for <see cref="EphemeralSchemaOptions"/>.</param>
  public static IFlowthruBuilder UseEphemeralSchema<TContext>(
    this IFlowthruBuilder builder,
    string schemaName,
    Action<EphemeralSchemaOptions>? configure = null
  )
    where TContext : DbContext
  {
    ArgumentNullException.ThrowIfNull(builder);
    if (string.IsNullOrWhiteSpace(schemaName))
    {
      throw new ArgumentException("Schema name must be non-empty.", nameof(schemaName));
    }
    builder.Services.AddSingleton<IFlowResourceProvider>(
      sp => new EphemeralResourceProvider<TContext>(
        sp,
        factory => factory.EphemeralSchema(schemaName, configure),
        $"EphemeralSchema[{typeof(TContext).Name},{schemaName}]"
      )
    );
    return builder;
  }

  /// <summary>
  /// Builds the resource from the context factory in DI the first time the
  /// engine asks for it. A missing factory fails acquisition with how to
  /// register it, instead of failing the host's service resolution.
  /// </summary>
  private sealed class EphemeralResourceProvider<TContext>(
    IServiceProvider services,
    Func<IDbContextFactory<TContext>, IFlowResource> build,
    string source
  ) : IFlowResourceProvider
    where TContext : DbContext
  {
    // Concurrent first runs share one build: a second build would provision
    // a second database or schema that the first run's release never drops.
    // Only a success is kept: a Lazy<T> would cache an exception from
    // resolving the factory and fail every later run with it.
    private readonly object _gate = new();
    private volatile IFlowResource? _resource;

    public IFlowResource FlowResource
    {
      get
      {
        if (_resource is { } built)
          return built;
        lock (_gate)
        {
          return _resource ??= Build(services, build, source);
        }
      }
    }

    private static IFlowResource Build(
      IServiceProvider services,
      Func<IDbContextFactory<TContext>, IFlowResource> build,
      string source
    )
    {
      if (services.GetService<IDbContextFactory<TContext>>() is { } factory)
      {
        return build(factory);
      }
      return Prelude.FlowResource.Make<FlowUnit>(
        acquire: FlowIO.Fail<FlowUnit>(
          new RuntimeError.External(
            $"{source}.acquire",
            new InvalidOperationException(
              $"IDbContextFactory<{typeof(TContext).Name}> is not registered. Register it with "
                + $"services.AddDbContextFactory<{typeof(TContext).Name}>(…)."
            )
          )
        ),
        release: (_, _) => FlowIO.Pure(FlowUnit.Default)
      );
    }
  }
}
