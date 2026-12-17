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
using SpaceflightsStagingSchema.Catalogs;
using SpaceflightsStagingSchema.Flows.Conform;
using SpaceflightsStagingSchema.Flows.DataProcessing;
using SpaceflightsStagingSchema.Flows.DataScience;
using SpaceflightsStagingSchema.Flows.Reporting;
using Testcontainers.PostgreSql;

namespace SpaceflightsStagingSchema;

/// <summary>
/// Spaceflights pipeline over PostgreSQL: raw data lands in a <c>landing</c>
/// schema, and Conform writes the production tables through staging items
/// in the derived <c>public_staging</c> schema, audited there before
/// Flowthru publishes them into <c>public</c>. A run creates the schemas and tables it needs; only
/// <c>flowthru clean</c> drops anything. Flowthru's own state is kept in the
/// same database.
/// </summary>
public class Program
{
  /// <summary>
  /// The connection string's name: <c>ConnectionStrings:Spaceflights</c> in
  /// configuration, or the <c>ConnectionStrings__Spaceflights</c> environment
  /// variable. Without one, the example starts PostgreSQL in a container.
  /// </summary>
  public const string ConnectionStringName = "Spaceflights";

  public static Task<int> Main(string[] args) =>
    FlowthruCli.RunStandaloneAsync(
      args,
      services => ConfigureServices(services, Directory.GetCurrentDirectory())
    );

  /// <summary>
  /// Harness-conformant entry point: the services, wired against the
  /// configured database, or a PostgreSQL container the returned provider
  /// stops when it is disposed.
  /// </summary>
  public static IServiceProvider ConfigureServices(string? basePath = null)
  {
    var services = new ServiceCollection();
    ConfigureServices(services, basePath ?? Directory.GetCurrentDirectory());
    return services.BuildServiceProvider();
  }

  /// <summary>
  /// Wire the example into <paramref name="services"/>.
  /// <paramref name="connectionString"/> overrides the configured database.
  /// </summary>
  internal static void ConfigureServices(
    IServiceCollection services,
    string basePath,
    string? connectionString = null
  )
  {
    // Every file the pipeline reads or writes is in data/, beside src/.
    var dataPath = Path.Combine(basePath, "data");

    var configuration = new ConfigurationBuilder()
      .SetBasePath(Path.Combine(basePath, "src", "SpaceflightsStagingSchema"))
      .AddJsonFile("appsettings.json", optional: false, reloadOnChange: false)
      .AddJsonFile("appsettings.Local.json", optional: true, reloadOnChange: false)
      .AddEnvironmentVariables()
      .Build();
    services.AddSingleton<IConfiguration>(configuration);

    var database =
      connectionString
      ?? configuration.GetConnectionString(ConnectionStringName)
      ?? StartContainer(services);

    // Two contexts over one database, one per schema. The staged production
    // items need no context of their own: each derives its staging table
    // from ProductionDbContext. No schema or table is created here: a run
    // creates what its items write when it is missing.
    #region docs:register-efcore-npgsql
    services.AddDbContextFactory<LandingDbContext>(options => options.UseNpgsql(database));
    #endregion
    services.AddDbContextFactory<ProductionDbContext>(options => options.UseNpgsql(database));

    services.AddFlowthru(flowthru =>
    {
      // UseConfiguration registers the IConfiguration so the Catalog's
      // configuration-bound options items can resolve their sections.
      flowthru.UseConfiguration(configuration);
      // The catalogs' file items are on LocalRoot.Data, so their .At(…) paths
      // are under this directory.
      flowthru.BindRoot(LocalRoot.Data, dataPath);
      // Flowthru's own state lives in the production database, in the
      // flowthru_state table ProductionDbContext maps with AddFlowthruState():
      // the recorded metadata (the schemas and tables runs created, which
      // `flowthru clean` may drop; the run's state lock beside it) and the
      // cache manifest.
      #region docs:state-in-postgres
      flowthru.UseRecordedMetadataStorage(b =>
        b.Json().Using<ProductionDbContext>().EFCoreDocument("metadata")
      );
      flowthru.UseCacheStorage(b => b.Json().Using<ProductionDbContext>().EFCoreDocument("cache"));
      #endregion
      flowthru.RegisterCatalog(_ => new RawCatalog());
      flowthru.RegisterCatalog<LandingCatalog>();
      flowthru.RegisterCatalog<ProductionCatalog>();

      flowthru.ConfigureMetadata(meta =>
      {
        var metadataPath = Path.Combine(dataPath, ".flowthru", "Metadata");
        meta.AddJsonMetadata(opt => opt.WithOutputDirectory(metadataPath));
        meta.AddMermaidMetadata(opt => opt.WithOutputDirectory(metadataPath));
      });

      flowthru
        .RegisterFlow<RawCatalog, LandingCatalog>("DataProcessing", DataProcessingFlow.Create)
        .WithDescription(
          "Reads raw inputs and lands their preprocessed form in the landing schema."
        );

      flowthru
        .RegisterFlow<LandingCatalog, ProductionCatalog>("Conform", ConformFlow.Create)
        .WithDescription(
          "Conforms landed tables to production's foreign keys, audited in staging before publishing."
        );

      flowthru
        .RegisterFlow<ProductionCatalog>("DataScience", DataScienceFlow.Create)
        .WithDescription("Trains and evaluates a regression model from production data.");

      flowthru
        .RegisterFlow<ProductionCatalog>("Reporting", ReportingFlow.Create)
        .WithDescription("Generates capacity reports and a confusion matrix from production data.");
    });

    services.AddLogging(logging =>
    {
      logging.AddConsole();
      logging.SetMinimumLevel(LogLevel.Information);
    });
  }

  /// <summary>
  /// Start PostgreSQL in a container (blocking: the harness's entry point is
  /// synchronous) and register it so disposing the service provider stops it.
  /// Each container is a fresh database, so what one run created is gone
  /// with it; point <see cref="ConnectionStringName"/> at a server to keep it.
  /// </summary>
  private static string StartContainer(IServiceCollection services)
  {
    var pg = new PostgreSqlBuilder("postgres:17")
      .WithDatabase("spaceflights")
      .WithUsername("flowthru")
      .WithPassword("flowthru")
      .Build();
    Console.WriteLine("→ Starting PostgreSQL container...");
    pg.StartAsync().GetAwaiter().GetResult();
    Console.WriteLine($"  ✓ PostgreSQL ready at {pg.Hostname}:{pg.GetMappedPublicPort(5432)}");
    services.AddSingleton<PostgreSqlContainer>(_ => pg);
    return pg.GetConnectionString();
  }
}
