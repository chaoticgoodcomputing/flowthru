using Flowthru.Cli;
using Flowthru.Data.Catalog;
using Flowthru.Diagnostics;
using Flowthru.Diagnostics.Json;
using Flowthru.Diagnostics.Mermaid;
using Flowthru.Hosting;
using Flowthru.Step.Python;
using FlowthruCoverage.Data;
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

    var configuration = new ConfigurationBuilder()
      .SetBasePath(basePath)
      .AddJsonFile("appsettings.json", optional: false, reloadOnChange: false)
      .AddJsonFile("appsettings.Local.json", optional: true, reloadOnChange: false)
      // FLOWTHRU_COVERAGE_INPUT=fixture selects the committed fixture run;
      // FLOWTHRU_COVERAGE_Flowthru__Roots__Staged=<dir> reads another staged run.
      .AddEnvironmentVariables("FLOWTHRU_COVERAGE_")
      .Build();
    services.AddSingleton<IConfiguration>(configuration);

    // Input selection. By default the flows read the run staged by
    // scripts/stage-coverage.mjs into Data/_01_Raw/Staged and write reports
    // under Data/. The fixture is a small committed staged run, used where no
    // real run has been staged (the examples harness); its outputs go to a
    // scratch directory so they never overwrite real reports.
    var fixture = string.Equals(configuration["Input"], "fixture", StringComparison.OrdinalIgnoreCase);
    var dataDir = fixture
      ? Path.Combine(basePath, ".flowthru", "fixture-run", "Data")
      : Path.Combine(basePath, "Data");
    var stagedDir = fixture
      ? Path.Combine(basePath, "Data", "_01_Raw", "Fixtures", "staged-run")
      : Path.Combine(basePath, "Data", "_01_Raw", "Staged");
    var cachePath = fixture
      ? Path.Combine(basePath, ".flowthru", "fixture-run", "cache.json")
      : Path.Combine(basePath, ".flowthru", "cache.json");

    services.AddFlowthru(flowthru =>
    {
      // UseConfiguration registers the IConfiguration that the Catalog's
      // configuration-bound options items resolve their sections against.
      flowthru.UseConfiguration(configuration);
      // Outputs are on LocalRoot.Data; the staged run and the report
      // template have roots of their own.
      flowthru.BindRoot(LocalRoot.Data, dataDir);
      flowthru.BindRoot(Roots.Staged, stagedDir);
      flowthru.BindRoot(Roots.Templates, Path.Combine(basePath, "Data", "_01_Raw", "Templates"));
      flowthru.RegisterCatalog(_ => new Catalog());

      // Persist the cache manifest under the project root so successive
      // runs from any working directory share the same state. The
      // file is gitignored alongside Data/ and Metadata/. C# steps
      // attributed with [FlowthruStep] over CSV-backed catalog items
      // automatically participate; Python steps and inline-Func steps
      // remain uncacheable (see ReportingFlow comments for why).
      flowthru.UseCacheStorage(b =>
        b.Json().AtPath(cachePath)
      );

      flowthru.ConfigureMetadata(meta =>
      {
        var metadataPath = Path.Combine(basePath, "Metadata");
        meta.AddJsonMetadata(opt => opt.WithOutputDirectory(metadataPath));
        meta.AddMermaidMetadata(opt =>
          opt.WithOutputDirectory(metadataPath)
            .WithPerFlow(opts => opts.WithMode(PerFlowMode.Enabled))
        );
      });

      flowthru.UsePython(python =>
      {
        python.ModuleSearchPaths.Add(basePath);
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
