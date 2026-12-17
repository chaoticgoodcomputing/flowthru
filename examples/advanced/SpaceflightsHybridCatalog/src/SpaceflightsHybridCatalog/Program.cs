using Flowthru.Cli;
using Flowthru.Data.Catalog;
using Flowthru.Diagnostics;
using Flowthru.Diagnostics.Json;
using Flowthru.Diagnostics.Mermaid;
using Flowthru.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SpaceflightsHybridCatalog.Catalogs;
using SpaceflightsHybridCatalog.Flows.DataProcessing;
using SpaceflightsHybridCatalog.Flows.DataScience;
using SpaceflightsHybridCatalog.Flows.Reporting;

namespace SpaceflightsHybridCatalog;

/// <summary>
/// Spaceflights pipeline that swaps its data backend based on the selected
/// environment. In <c>Development</c> the pipeline reads and
/// writes flat files (CSV / Parquet / JSON) under <c>data/</c>; in
/// <c>Staging</c> and <c>Production</c> it persists intermediate, primary, and
/// model state to a SQLite database via EFCore. There is one
/// <see cref="Catalog"/>; each item declares its binding per
/// <see cref="Deployment"/> case, and the environment selects the case, so
/// flows and steps are completely unaware of which backend is in play.
/// </summary>
/// <remarks>
/// The environment resolves in this order: the <c>--env</c> CLI flag, then
/// <c>DOTNET_ENVIRONMENT</c> (the .NET generic host's convention), then
/// <c>ASPNETCORE_ENVIRONMENT</c> (so a <c>FlowthruService</c> embedded in an
/// ASP.NET Core host follows the same switch as the API), then
/// <c>Development</c>.
/// </remarks>
public class Program
{
  // The CLI resolves the environment (--env, then DOTNET_ENVIRONMENT, then
  // ASPNETCORE_ENVIRONMENT, then "Development") and passes it in, so the
  // appsettings file, the catalog and `catalog list` all name the same one.
  public static Task<int> Main(string[] args) =>
    FlowthruCli.RunStandaloneAsync(
      args,
      (services, environment) =>
        ConfigureServices(services, Directory.GetCurrentDirectory(), environment)
    );

  /// <summary>Build a service provider for tests / external host adapters.</summary>
  public static IServiceProvider ConfigureServices(string? basePath = null)
  {
    var services = new ServiceCollection();
    ConfigureServices(
      services,
      basePath ?? Directory.GetCurrentDirectory(),
      FlowthruEnvironment.Resolve([])
    );
    return services.BuildServiceProvider();
  }

  private static void ConfigureServices(
    IServiceCollection services,
    string basePath,
    string environment
  )
  {
    // Everything the pipeline reads or writes is in data/, beside src/.
    var dataPath = Path.Combine(basePath, "data");

    // Environment variables are added last, so they override every JSON file.
    // That's how a deployment supplies secrets and repoints items without a
    // rebuild: ConnectionStrings__Spaceflights for the database,
    // Flowthru__Catalog__<Label>__Path for a file-backed item.
    var configuration = new ConfigurationBuilder()
      .SetBasePath(Path.Combine(basePath, "src", "SpaceflightsHybridCatalog"))
      .AddJsonFile("appsettings.json", optional: false, reloadOnChange: false)
      .AddJsonFile($"appsettings.{environment}.json", optional: true, reloadOnChange: false)
      .AddJsonFile("appsettings.Local.json", optional: true, reloadOnChange: false)
      .AddEnvironmentVariables()
      .Build();
    services.AddSingleton<IConfiguration>(configuration);

    // The connection string comes from configuration
    // (appsettings.{Staging,Production}.json, or an environment variable).
    // Development has none, and that's fine: the options callback only runs
    // when an EFCore binding resolves the factory, and no Development binding
    // is EFCore.
    services.AddDbContextFactory<SpaceflightsDbContext>(options =>
      options.UseSqlite(
        configuration.GetConnectionString("Spaceflights")
          ?? throw new InvalidOperationException(
            "ConnectionStrings:Spaceflights is required when an item is bound to EFCore."
          )
      )
    );

    // Ensure the SQLite schema exists before pre-flight hooks run, for
    // environments that have a database. A real deployment would use EFCore
    // migrations instead. This keys off a connection string being present.
    if (configuration.GetConnectionString("Spaceflights") is { } connectionString)
    {
      Directory.CreateDirectory(dataPath);
      var optionsBuilder = new DbContextOptionsBuilder<SpaceflightsDbContext>().UseSqlite(
        connectionString
      );
      using var ctx = new SpaceflightsDbContext(optionsBuilder.Options);
      ctx.Database.EnsureCreated();
    }

    services.AddFlowthru(flowthru =>
    {
      // UseConfiguration registers the IConfiguration that the options items
      // and Flowthru:Catalog:<Label>:* overrides resolve against.
      flowthru.UseConfiguration(configuration);

      // Items on LocalRoot.Data are under this directory.
      flowthru.BindRoot(LocalRoot.Data, dataPath);

      // ── Environment selection ───────────────────────────────────────────
      // One Catalog. Each item's .Bind(...) covers every Deployment case;
      // SelectEnvironment picks the case whose type name matches. A name that
      // matches no case (e.g. "Prod") fails pre-flight (FT3012) before any
      // step runs, listing the valid names.
      flowthru.RegisterCatalog<Catalog>().SelectEnvironment(environment);

      // ── Flowthru's own state, per environment ───────────────────────────
      #region docs:state-storage-per-environment
      // The cache manifest and recorded metadata differ per environment, so
      // they're catalog items (Catalogs/StateCatalog.cs) handed to the item
      // overloads. Stores that are the same everywhere would use the binding
      // overloads instead: UseCacheStorage(b => b.Json().OnLocal(root).At(…)).
      flowthru.RegisterCatalog<StateCatalog>().SelectEnvironment(environment);
      flowthru.UseCacheStorage(sp => sp.GetRequiredService<StateCatalog>().Cache);
      flowthru.UseRecordedMetadataStorage(sp => sp.GetRequiredService<StateCatalog>().Metadata);
      #endregion

      // No `if (hasDatabase) VerifyEFCore…()` block: EFCore bindings
      // contribute "database should be reachable" and "every entity should
      // have a usable key" as resource checks, so they run, once, exactly when
      // the selected environment binds an item to EFCore (Staging, Production).

      flowthru
        .RegisterFlow<Catalog>("DataProcessing", DataProcessingFlow.Create)
        .WithDescription("Preprocesses raw company / shuttle data and joins it with reviews.");

      flowthru
        .RegisterFlow<Catalog>("DataScience", DataScienceFlow.Create)
        .WithDescription("Trains and evaluates a linear regression price model.");

      flowthru
        .RegisterFlow<Catalog>("Reporting", ReportingFlow.Create)
        .WithDescription("Generates the passenger-capacity report and confusion-matrix chart.");

      flowthru.ConfigureMetadata(meta =>
      {
        var metadataPath = Path.Combine(dataPath, ".flowthru", "Metadata");
        meta.AddJsonMetadata(opt => opt.WithOutputDirectory(metadataPath))
          .AddMermaidMetadata(opt => opt.WithOutputDirectory(metadataPath));
      });
    });

    services.AddLogging(logging =>
    {
      logging.AddConsole();
      logging.SetMinimumLevel(LogLevel.Information);
    });
  }
}
