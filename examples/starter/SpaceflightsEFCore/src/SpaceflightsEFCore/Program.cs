using Flowthru.Cli;
using Flowthru.Data.Catalog;
using Flowthru.Diagnostics;
using Flowthru.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SpaceflightsEFCore.Catalogs;
using SpaceflightsEFCore.Flows.DataProcessing;
using SpaceflightsEFCore.Flows.DataScience;
using SpaceflightsEFCore.Flows.Reporting;

namespace SpaceflightsEFCore;

/// <summary>
/// Main application entry point for the Spaceflights price prediction pipeline.
/// Demonstrates EFCore integration using a SQLite database for intermediate
/// pipeline state, with metadata emission via the JSON + Mermaid extensions.
/// </summary>
public class Program
{
  public static Task<int> Main(string[] args) =>
    FlowthruCli.RunStandaloneAsync(
      args,
      services => ConfigureServices(services, Directory.GetCurrentDirectory())
    );

  /// <summary>Build a service provider for tests / external host adapters.</summary>
  public static IServiceProvider ConfigureServices(string? basePath = null)
  {
    var services = new ServiceCollection();
    ConfigureServices(services, basePath ?? Directory.GetCurrentDirectory());
    return services.BuildServiceProvider();
  }

  private static void ConfigureServices(IServiceCollection services, string basePath)
  {
    // Everything the pipeline reads or writes is in data/, beside src/.
    var dataPath = Path.Combine(basePath, "data");
    var dbPath = Path.Combine(dataPath, "spaceflights.db");

    // IDbContextFactory produces a fresh DbContext per Load/Save operation —
    // the idiomatic pattern for concurrent pipeline execution.
    services.AddDbContextFactory<SpaceflightsDbContext>(options =>
      options.UseSqlite($"Data Source={dbPath}")
    );

    // Ensure the SQLite file + schema exist before pre-flight: the EF Core
    // items' "database should be reachable" resource check connects to it,
    // so creation has to be a host-level concern that runs before pre-flight
    // — not a catalog-construction side-effect (catalogs are resolved after
    // pre-flight). A real deployment would replace this
    // with EF Core migrations.
    Directory.CreateDirectory(dataPath);
    using (
      var ctx = new SpaceflightsDbContext(
        new DbContextOptionsBuilder<SpaceflightsDbContext>()
          .UseSqlite($"Data Source={dbPath}")
          .Options
      )
    )
    {
      ctx.Database.EnsureCreated();
    }

    var configuration = new ConfigurationBuilder()
      .SetBasePath(Path.Combine(basePath, "src", "SpaceflightsEFCore"))
      .AddJsonFile("appsettings.json", optional: false, reloadOnChange: false)
      .AddJsonFile("appsettings.Local.json", optional: true, reloadOnChange: false)
      .Build();
    services.AddSingleton<IConfiguration>(configuration);

    services.AddFlowthru(b =>
    {
      // UseConfiguration registers the IConfiguration so the Catalog's
      // configuration-bound options items can resolve their sections. Option
      // records are exposed on the catalog as ordinary inputs — flow
      // factories no longer take a second FlowConfig parameter
      // (Phase 5/8 of the smart-caching RFC).
      b.UseConfiguration(configuration);
      // The Catalog's items are on LocalRoot.Data, so their .At(…) paths are
      // under this directory.
      b.BindRoot(LocalRoot.Data, dataPath);
      // Flowthru's own state goes there too, not in the working directory.
      b.UseCacheStorage(item => item.Json().OnLocal(LocalRoot.Data).At(".flowthru/cache.json"));
      b.UseRecordedMetadataStorage(item =>
        item.Json().OnLocal(LocalRoot.Data).At(".flowthru/metadata.json")
      );
      b.RegisterCatalog<Catalog>();

      b.RegisterFlow<Catalog>("DataProcessing", DataProcessingFlow.Create)
        .WithDescription("Preprocesses companies and shuttles data");

      b.RegisterFlow<Catalog>("DataScience", DataScienceFlow.Create)
        .WithDescription("Trains linear regression model for price prediction");

      b.RegisterFlow<Catalog>("Reporting", ReportingFlow.Create)
        .WithDescription("Generates passenger capacity reports and visualizations");

      // The EF Core items' resource checks already probe the connection at
      // pre-flight. This hook builds the model offline, so a misconfigured
      // entity also fails a Hermetic smoke test.
      b.VerifyEFCoreConfiguration<SpaceflightsDbContext>();

      b.ConfigureMetadata(meta =>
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
