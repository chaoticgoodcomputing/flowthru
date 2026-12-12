using Flowthru.Cli;
using Flowthru.Data.Catalog;
using Flowthru.Diagnostics;
using Flowthru.Diagnostics.Json;
using Flowthru.Diagnostics.Mermaid;
using Flowthru.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SpaceflightsEnhanced.Data;
using SpaceflightsEnhanced.Flows.DataDiagnostics;
using SpaceflightsEnhanced.Flows.DataEvaluation;
using SpaceflightsEnhanced.Flows.DataProcessing;
using SpaceflightsEnhanced.Flows.DataScience;
using SpaceflightsEnhanced.Flows.Reporting;

namespace SpaceflightsEnhanced;

/// <summary>
/// Entry point for the Spaceflights FlowThru example.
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
    var configuration = new ConfigurationBuilder()
      .SetBasePath(basePath)
      .AddJsonFile("appsettings.json", optional: false, reloadOnChange: false)
      .AddJsonFile("appsettings.Local.json", optional: true, reloadOnChange: false)
      .Build();
    services.AddSingleton<IConfiguration>(configuration);

    services.AddFlowthru(flowthru =>
    {
      // UseConfiguration registers the IConfiguration so the Catalog's
      // configuration-bound options items can resolve their sections. Option
      // records are exposed on the catalog as ordinary inputs — flow
      // factories no longer take a second FlowConfig parameter
      // (Phase 5/8 of the smart-caching RFC).
      flowthru.UseConfiguration(configuration);
      // Relative AtPath(...) values in the catalog resolve against this root.
      flowthru.BindRoot(LocalRoot.Data, Path.Combine(basePath, "Data"));
      flowthru.RegisterCatalog(_ => new Catalog());

      flowthru.ConfigureMetadata(meta =>
      {
        var metadataPath = Path.Combine(basePath, "Metadata");
        meta.AddJsonMetadata(opt => opt.WithOutputDirectory(metadataPath));
        meta.AddMermaidMetadata(opt => opt.WithOutputDirectory(metadataPath));
      });

      flowthru
        .RegisterFlow<Catalog>("DataProcessing", DataProcessingFlow.Create)
        .WithDescription("Preprocesses raw data and creates model input table");

      flowthru
        .RegisterFlow<Catalog>("DataScience", DataScienceFlow.Create)
        .WithDescription("Trains ML model");

      flowthru
        .RegisterFlow<Catalog>("DataDiagnostics", DataDiagnosticsFlow.Create)
        .WithDescription(
          "Validates pipeline outputs against Kedro reference and exports diagnostic data"
        );

      flowthru
        .RegisterFlow<Catalog>("DataEvaluation", DataEvaluationFlow.Create)
        .WithDescription("Evaluates ML model performance and cross-validation");

      flowthru
        .RegisterFlow<Catalog>("Reporting", ReportingFlow.Create)
        .WithDescription("Generates reports and visualizations");
    });

    services.AddLogging(logging =>
    {
      logging.AddConsole();
      logging.SetMinimumLevel(LogLevel.Information);
    });
  }
}
