using Flowthru.Cli;
using Flowthru.Data.Catalog;
using Flowthru.Diagnostics;
using Flowthru.Diagnostics.Json;
using Flowthru.Diagnostics.Mermaid;
using Flowthru.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SpaceflightsDistributed.DataProcessing.Catalogs;
using SpaceflightsDistributed.DataProcessing.Flows.DataProcessing;
using SpaceflightsDistributed.DataScience.Catalogs;
using SpaceflightsDistributed.DataScience.Flows.DataScience;
using SpaceflightsDistributed.Reporting.Catalogs;
using SpaceflightsDistributed.Reporting.Flows.Reporting;

namespace SpaceflightsDistributed;

/// <summary>
/// Entry point for the SpaceflightsDistributed pipeline.
/// </summary>
public class Program
{
  public static Task<int> Main(string[] args) =>
    FlowthruCli.RunStandaloneAsync(
      args,
      services => ConfigureServices(services, Directory.GetCurrentDirectory())
    );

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

    var configuration = new ConfigurationBuilder()
      .SetBasePath(Path.Combine(basePath, "src", "SpaceflightsDistributed"))
      .AddJsonFile("appsettings.json", optional: false, reloadOnChange: false)
      .AddJsonFile("appsettings.Local.json", optional: true, reloadOnChange: false)
      .Build();
    services.AddSingleton<IConfiguration>(configuration);

    services.AddFlowthru(flowthru =>
    {
      // UseConfiguration registers the IConfiguration so each subproject's
      // configuration-bound options items can resolve their sections.
      // Option records are exposed on the catalogs as ordinary inputs —
      // flow factories no longer take separate FlowConfig parameters
      // (Phase 5/8 of the smart-caching RFC).
      flowthru.UseConfiguration(configuration);
      // Every subproject's catalog binds its files on LocalRoot.Data; this
      // says where that root is.
      flowthru.BindRoot(LocalRoot.Data, dataPath);
      // Flowthru's own state goes there too, not in the working directory.
      flowthru.UseCacheStorage(b => b.Json().OnLocal(LocalRoot.Data).At(".flowthru/cache.json"));
      flowthru.UseRecordedMetadataStorage(b =>
        b.Json().OnLocal(LocalRoot.Data).At(".flowthru/metadata.json")
      );
      flowthru.RegisterCatalog(_ => new DataProcessingCatalog());
      flowthru.RegisterCatalog(_ => new DataScienceCatalog());
      flowthru.RegisterCatalog(_ => new ReportingCatalog());

      flowthru.ConfigureMetadata(meta =>
      {
        var metadataPath = Path.Combine(dataPath, ".flowthru", "Metadata");
        meta.AddJsonMetadata(opt => opt.WithOutputDirectory(metadataPath));
        meta.AddMermaidMetadata(opt => opt.WithOutputDirectory(metadataPath));
      });

      flowthru
        .RegisterFlow<DataProcessingCatalog>("DataProcessing", DataProcessingFlow.Create)
        .WithDescription("Preprocesses companies and shuttles data into a model input table");

      flowthru
        .RegisterFlow<DataProcessingCatalog, DataScienceCatalog>(
          "DataScience",
          DataScienceFlow.Create
        )
        .WithDescription("Trains linear regression model for shuttle price prediction");

      flowthru
        .RegisterFlow<DataProcessingCatalog, DataScienceCatalog, ReportingCatalog>(
          "Reporting",
          ReportingFlow.Create
        )
        .WithDescription(
          "Generates passenger capacity reports and confusion matrix visualizations"
        );
    });

    services.AddLogging(logging =>
    {
      logging.AddConsole();
      logging.SetMinimumLevel(LogLevel.Information);
    });
  }
}
