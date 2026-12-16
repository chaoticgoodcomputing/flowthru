using Flowthru.Cli;
using Flowthru.Data.Catalog;
using Flowthru.Diagnostics;
using Flowthru.Diagnostics.Json;
using Flowthru.Diagnostics.Mermaid;
using Flowthru.Hosting;
using Flowthru.Step.Python;
using IrisPython.Data;
using IrisPython.Flows.DataEngineering;
using IrisPython.Flows.DataScience;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IrisPython;

/// <summary>
/// Main application entry point for the Iris pipeline with Python nodes.
/// </summary>
public class Program
{
  public static Task<int> Main(string[] args) =>
    FlowthruCli.RunStandaloneAsync(
      args,
      services =>
        ConfigureServices(
          services,
          Directory.GetCurrentDirectory(),
          AppDomain.CurrentDomain.BaseDirectory
        )
    );

  public static IServiceProvider ConfigureServices(
    string? basePath = null,
    string? outputPath = null
  )
  {
    var services = new ServiceCollection();
    ConfigureServices(
      services,
      basePath ?? Directory.GetCurrentDirectory(),
      outputPath ?? AppDomain.CurrentDomain.BaseDirectory
    );
    return services.BuildServiceProvider();
  }

  private static void ConfigureServices(
    IServiceCollection services,
    string basePath,
    string outputPath
  )
  {
    services.AddLogging(logging =>
    {
      logging.AddConsole();
      logging.SetMinimumLevel(LogLevel.Information);
    });

    var programPath = Path.Combine(basePath, "Program");
    var configuration = new ConfigurationBuilder()
      .SetBasePath(programPath)
      .AddJsonFile("appsettings.json", optional: false, reloadOnChange: false)
      .AddJsonFile("appsettings.Local.json", optional: true, reloadOnChange: false)
      .Build();
    services.AddSingleton<IConfiguration>(configuration);

    // Everything the pipeline reads or writes is in Data/, beside Program/.
    var dataPath = Path.Combine(basePath, "Data");

    services.AddFlowthru(flowthru =>
    {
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
        meta.AddJsonMetadata(opt => opt.WithOutputDirectory(metadataPath));
        meta.AddMermaidMetadata(opt => opt.WithOutputDirectory(metadataPath));
      });

      flowthru.UsePython(python =>
      {
        // Step modules are named from Program/ down: "Flows.DataScience.Steps.predict".
        python.ModuleSearchPaths.Add(programPath);
        python.ModuleSearchPaths.Add(Path.Combine(outputPath, "Program"));
        python.VenvPath = outputPath;
      });

      flowthru
        .RegisterFlow<Catalog, IPythonExecutor>("DataEngineering", DataEngineeringFlow.Create)
        .WithDescription("Splits iris data into training and test sets using Python");

      flowthru
        .RegisterFlow<Catalog, IPythonExecutor>("DataScience", DataScienceFlow.Create)
        .WithDescription(
          "Trains multi-class logistic regression model and evaluates predictions using Python"
        );
    });
  }
}
