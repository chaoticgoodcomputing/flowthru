using Flowthru.Cli;
using Flowthru.Data.Catalog;
using Flowthru.Diagnostics;
using Flowthru.Diagnostics.Json;
using Flowthru.Diagnostics.Mermaid;
using Flowthru.Hosting;
using Flowthru.Step.Python;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using RetailDataMultipipeline.Catalogs;
using RetailDataMultipipeline.Flows.Analysis;
using RetailDataMultipipeline.Flows.Consolidation;
using RetailDataMultipipeline.Flows.DataIngestion;
using RetailDataMultipipeline.Flows.Graphing;
using RetailDataMultipipeline.Flows.Reporting;

namespace RetailDataMultipipeline;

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
    var projectPath = Path.Combine(basePath, "src", "RetailDataSplitFlow");
    var configuration = new ConfigurationBuilder()
      .SetBasePath(projectPath)
      .AddJsonFile("appsettings.json", optional: false, reloadOnChange: false)
      .AddJsonFile("appsettings.Local.json", optional: true, reloadOnChange: false)
      .Build();
    services.AddSingleton<IConfiguration>(configuration);

    // Everything the pipeline reads or writes is in data/, beside src/.
    var dataPath = Path.Combine(basePath, "data");
    var countries =
      configuration.GetSection("Analysis:Countries").Get<string[]>()
      ?? throw new InvalidOperationException(
        "Analysis:Countries not configured in appsettings.json"
      );

    // Shard catalogs are constructed once and closure-captured by the
    // flow factories below; no DI registration needed because each shard
    // is bound to a specific country. They bind against the same root
    // directory and configuration overrides the host gives CoreCatalog.
    var shardContext = new BindingContext(configuration: configuration).WithRoot(
      LocalRoot.Data,
      dataPath
    );
    var shardCatalogs = countries
      .Select(c => new CountryShardCatalog(c).WithBindingContext(shardContext))
      .ToList();

    services.AddFlowthru(flowthru =>
    {
      // Each country is an independent, CPU-bound analysis branch that
      // scans the full transaction set — exactly the fan-out parallelism
      // is built for. Run up to N at once; the degree is config-driven
      // (Analysis:Parallelism) alongside the country list. Steps with
      // cross-dependencies still respect topological order.
      flowthru.ConfigureExecution(o =>
        o.Parallelism = configuration.GetValue("Analysis:Parallelism", 8)
      );

      // HTTP storage medium — routes https:// catalog item paths through
      // a cached HTTP client. Conditional GET avoids re-downloading the
      // 43MB CSV on every run.
      #region docs:register-http
      flowthru.UseHttp(http =>
      {
        http.Cache = new Flowthru.Data.Storage.Http.HttpCacheOptions
        {
          Directory = Path.Combine(dataPath, ".http-cache"),
          MaxAge = TimeSpan.FromHours(24),
        };
      });
      #endregion

      flowthru.UsePython(python =>
      {
        // Step modules are named from the project directory down: "Flows.Graphing.Steps.plot_dtu_charts".
        python.ModuleSearchPaths.Add(projectPath);
        python.ModuleSearchPaths.Add(outputPath);
        python.VenvPath = outputPath;
      });

      // CoreCatalog's items are on LocalRoot.Data, under this directory.
      flowthru.BindRoot(LocalRoot.Data, dataPath);
      // Flowthru's own state goes there too, not in the working directory.
      flowthru.UseCacheStorage(b => b.Json().OnLocal(LocalRoot.Data).At(".flowthru/cache.json"));
      flowthru.UseRecordedMetadataStorage(b =>
        b.Json().OnLocal(LocalRoot.Data).At(".flowthru/metadata.json")
      );
      flowthru.RegisterCatalog<CoreCatalog>(_ => new CoreCatalog());

      flowthru
        .RegisterFlow<CoreCatalog>("DataIngestion", DataIngestionFlow.Create)
        .WithDescription("Parses raw retail CSV (HTTP) into typed Parquet");

      flowthru
        .RegisterFlow<CoreCatalog>("Analysis", core => AnalysisFlow.Create(core, shardCatalogs))
        .WithDescription("Per-country weekly DTU computation (one step per country)");

      flowthru
        .RegisterFlow<CoreCatalog>(
          "Consolidation",
          core => ConsolidationFlow.Create(core, shardCatalogs)
        )
        .WithDescription("Variadic fan-in over all per-country shards");

      flowthru
        .RegisterFlow<CoreCatalog, IPythonExecutor>("Graphing", GraphingFlow.Create)
        .WithDescription("Plotly line charts (PNG) from consolidated DTU dataset");

      flowthru
        .RegisterFlow<CoreCatalog>("Reporting", ReportingFlow.Create)
        .WithDescription("Country debit/credit summary CSV");

      flowthru.ConfigureMetadata(meta =>
      {
        var metadataPath = Path.Combine(dataPath, ".flowthru", "Metadata");
        meta.AddJsonMetadata(opt => opt.WithOutputDirectory(metadataPath));
        meta.AddMermaidMetadata(opt => opt.WithOutputDirectory(metadataPath));
      });
    });

    services.AddLogging(logging =>
    {
      logging.AddConsole();
      logging.SetMinimumLevel(LogLevel.Information);
    });
  }
}
