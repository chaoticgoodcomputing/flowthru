using Flowthru.Cli;
using Flowthru.Data.Catalog;
using Flowthru.Diagnostics;
using Flowthru.Diagnostics.Json;
using Flowthru.Diagnostics.Mermaid;
using Flowthru.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Spaceflights.Catalogs;
using Spaceflights.Flows.DataProcessing;
using Spaceflights.Flows.DataScience;
using Spaceflights.Flows.Reporting;

namespace Spaceflights;

/// <summary>
/// Main application entry point for the Spaceflights price prediction pipeline.
/// </summary>
public class Program
{
  /// <summary>
  /// Main entry point for the Spaceflights pipeline CLI application.
  /// </summary>
  /// <param name="args">Command-line arguments</param>
  public static Task<int> Main(string[] args) =>
    FlowthruCli.RunStandaloneAsync(
      args,
      services => ConfigureServices(services, Directory.GetCurrentDirectory())
    );

  /// <summary>
  /// Configures services for the application. Used by test infrastructure.
  /// </summary>
  /// <param name="basePath">The example's root directory, which holds <c>src/</c> and <c>data/</c> (defaults to the current directory)</param>
  public static IServiceProvider ConfigureServices(string? basePath = null)
  {
    var services = new ServiceCollection();
    ConfigureServices(services, basePath ?? Directory.GetCurrentDirectory());
    return services.BuildServiceProvider();
  }

  /// <summary>
  /// Shared service configuration logic.
  /// </summary>
  private static void ConfigureServices(IServiceCollection services, string basePath)
  {
    var configuration = new ConfigurationBuilder()
      .SetBasePath(Path.Combine(basePath, "src", "Spaceflights"))
      .AddJsonFile("appsettings.json", optional: false, reloadOnChange: false)
      .AddJsonFile("appsettings.Local.json", optional: true, reloadOnChange: false)
      .Build();
    services.AddSingleton<IConfiguration>(configuration);

    // Everything the pipeline reads or writes is in data/, beside src/.
    var dataPath = Path.Combine(basePath, "data");

    services.AddFlowthru(flowthru =>
    {
      // UseConfiguration registers the IConfiguration so the Catalog's
      // configuration-bound options items can resolve their sections. Option
      // records are exposed on the catalog as ordinary inputs — flow
      // factories no longer take a second FlowConfig parameter
      // (Phase 5/8 of the smart-caching RFC).
      flowthru.UseConfiguration(configuration);
      // The Catalog's items are on LocalRoot.Data, so their .At(…) paths are
      // under this directory.
      flowthru.BindRoot(LocalRoot.Data, dataPath);
      // Flowthru's own state goes there too, not in the working directory.
      flowthru.UseCacheStorage(b => b.Json().OnLocal(LocalRoot.Data).At(".flowthru/cache.json"));
      flowthru.UseRecordedMetadataStorage(b =>
        b.Json().OnLocal(LocalRoot.Data).At(".flowthru/metadata.json")
      );
      flowthru.RegisterCatalog<Catalog>();

      flowthru.ConfigureMetadata(meta =>
      {
        var metadataPath = Path.Combine(dataPath, ".flowthru", "Metadata");
        #region docs:register-metadata-json
        meta.AddJsonMetadata(opt => opt.WithOutputDirectory(metadataPath));
        #endregion
        #region docs:register-metadata-mermaid
        meta.AddMermaidMetadata(opt =>
          opt.WithOutputDirectory(metadataPath).WithShowFullDag(false)
        );
        #endregion
      });

      flowthru
        .RegisterFlow<Catalog, ILogger>("DataProcessing", DataProcessingFlow.Create)
        .WithDescription("Preprocesses companies and shuttles data");

      flowthru
        .RegisterFlow<Catalog, ILogger>("DataScience", DataScienceFlow.Create)
        .WithDescription("Trains linear regression model for price prediction");

      flowthru
        .RegisterFlow<Catalog>("Reporting", ReportingFlow.Create)
        .WithDescription("Generates passenger capacity reports and visualizations");
    });

    services.AddLogging(logging =>
    {
      logging.AddConsole();
      logging.SetMinimumLevel(LogLevel.Information);
    });
  }
}
