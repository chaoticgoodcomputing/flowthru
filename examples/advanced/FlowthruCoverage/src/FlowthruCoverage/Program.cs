using Flowthru.Cli;
using Flowthru.Data.Catalog;
using Flowthru.Diagnostics;
using Flowthru.Diagnostics.Json;
using Flowthru.Diagnostics.Mermaid;
using Flowthru.Hosting;
using Flowthru.Step.Python;
using FlowthruCoverage.Catalogs;
using FlowthruCoverage.Flows.Coverage;
using FlowthruCoverage.Flows.Reporting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace FlowthruCoverage;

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

    // Everything the pipeline reads or writes is in data/, beside src/.
    var projectPath = Path.Combine(basePath, "src", "FlowthruCoverage");
    var dataPath = Path.Combine(basePath, "data");

    var configuration = new ConfigurationBuilder()
      .SetBasePath(projectPath)
      .AddJsonFile("appsettings.json", optional: false, reloadOnChange: false)
      .AddJsonFile("appsettings.Local.json", optional: true, reloadOnChange: false)
      // FLOWTHRU_COVERAGE_INPUT=fixture selects the committed sample run;
      // FLOWTHRU_COVERAGE_Flowthru__Roots__Staged=<dir> reads another staged run.
      .AddEnvironmentVariables("FLOWTHRU_COVERAGE_")
      .Build();
    services.AddSingleton<IConfiguration>(configuration);

    // Input selection. The flows read the run staged by
    // scripts/stage-coverage.mjs into data/01_Raw/Staged and write reports
    // under data/. Where nothing has been staged (the examples harness, or a
    // copy of this example outside the Flowthru repo) they read a small
    // committed sample run instead, and its outputs go to a scratch directory
    // so they never overwrite real reports.
    var stagedPath = Path.Combine(dataPath, "01_Raw", "Staged");
    var samplePath = Path.Combine(dataPath, "01_Raw", "SampleRun");
    var asked = string.Equals(
      configuration["Input"],
      "fixture",
      StringComparison.OrdinalIgnoreCase
    );
    var nothingStaged =
      configuration["Flowthru:Roots:Staged"] is null
      && !File.Exists(Path.Combine(stagedPath, "staged.json"));
    var sample = asked || nothingStaged;
    var outputDataPath = sample ? Path.Combine(dataPath, ".flowthru", "sample-run") : dataPath;
    if (sample)
    {
      Console.Error.WriteLine(
        $"{(asked ? "FLOWTHRU_COVERAGE_INPUT=fixture" : "No coverage is staged")}: "
          + $"analysing the committed sample run. Its reports go to {outputDataPath}, and its numbers mean nothing."
      );
    }

    services.AddFlowthru(flowthru =>
    {
      // UseConfiguration registers the IConfiguration that the Catalog's
      // configuration-bound options items resolve their sections against.
      flowthru.UseConfiguration(configuration);
      // Outputs are on LocalRoot.Data; the staged run and the report
      // template have roots of their own.
      flowthru.BindRoot(LocalRoot.Data, outputDataPath);
      flowthru.BindRoot(Roots.Staged, sample ? samplePath : stagedPath);
      flowthru.BindRoot(Roots.Templates, Path.Combine(dataPath, "01_Raw"));
      flowthru.RegisterCatalog(_ => new Catalog());

      // Flowthru's own state goes there too. C# steps attributed with
      // [FlowthruStep] over CSV-backed catalog items participate in caching
      // automatically; Python steps and inline-Func steps remain uncacheable
      // (see ReportingFlow comments for why).
      flowthru.UseCacheStorage(b => b.Json().OnLocal(LocalRoot.Data).At(".flowthru/cache.json"));
      flowthru.UseRecordedMetadataStorage(b =>
        b.Json().OnLocal(LocalRoot.Data).At(".flowthru/metadata.json")
      );

      flowthru.ConfigureMetadata(meta =>
      {
        var metadataPath = Path.Combine(dataPath, ".flowthru", "Metadata");
        meta.AddJsonMetadata(opt => opt.WithOutputDirectory(metadataPath));
        meta.AddMermaidMetadata(opt =>
          opt.WithOutputDirectory(metadataPath)
            .WithPerFlow(opts => opts.WithMode(PerFlowMode.Enabled))
        );
      });

      flowthru.UsePython(python =>
      {
        python.ModuleSearchPaths.Add(projectPath);
        python.ModuleSearchPaths.Add(outputPath);
        python.VenvPath = outputPath;
      });

      flowthru
        .RegisterFlow<Catalog>("Coverage", CoverageAnalysisFlow.Create)
        .WithDescription(
          "Aggregates a staged coverage run's Cobertura reports; the raw items' checks enforce the coverage input contract first."
        );

      flowthru
        .RegisterFlow<Catalog, IPythonExecutor>("Reporting", ReportingFlow.Create)
        .WithDescription(
          "Generates an interactive Plotly HTML heatmap from the aggregated coverage CSV."
        );
    });
  }
}
