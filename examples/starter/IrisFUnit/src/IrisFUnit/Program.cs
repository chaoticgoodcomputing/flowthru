using Flowthru.Cli;
using Flowthru.Data.Catalog;
using Flowthru.Diagnostics;
using Flowthru.Diagnostics.Json;
using Flowthru.Diagnostics.Mermaid;
using Flowthru.Hosting;
using IrisFUnit.Catalogs;
using IrisFUnit.Flows.DataEngineering;
using IrisFUnit.Flows.DataScience;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IrisFUnit;

/// <summary>
/// Main entry point for the Iris classification pipeline. Runtime exercises
/// <c>Flowthru.Core</c> + <c>FUnit</c> only — no runtime extension packages —
/// covering schemas, catalog with attribute-driven items,
/// canonical <c>Create() => Func</c> step shapes, <c>FlowBuilder</c>, and the
/// hosting + CLI surface. The docs-time metadata extensions
/// (<c>Flowthru.Extensions.Metadata.Json</c>, <c>Flowthru.Extensions.Metadata.Mermaid</c>)
/// are referenced so the example participates in <c>nx run examples:sync-readmes</c>;
/// they emit during flow build, not transform execution, and don't affect the
/// runtime surface under test.
/// </summary>
public class Program
{
  public static Task<int> Main(string[] args) =>
    FlowthruCli.RunStandaloneAsync(
      args,
      services => ConfigureServices(services, basePath: Directory.GetCurrentDirectory())
    );

  /// <summary>
  /// Build a service provider for tests / external host adapters.
  /// </summary>
  public static IServiceProvider ConfigureServices(string? basePath = null)
  {
    var services = new ServiceCollection();
    ConfigureServices(services, basePath ?? Directory.GetCurrentDirectory());
    return services.BuildServiceProvider();
  }

  /// <summary>
  /// Shared service-configuration logic. Per Phase 5/8: option
  /// records are exposed on the catalog via
  /// configuration bindings and wire into steps as
  /// ordinary inputs — flow factories no longer take a second
  /// <c>FlowConfig</c> parameter.
  /// </summary>
  public static void ConfigureServices(IServiceCollection services, string basePath)
  {
    var configuration = new ConfigurationBuilder()
      .SetBasePath(Path.Combine(basePath, "src", "IrisFUnit"))
      .AddJsonFile("appsettings.json", optional: false, reloadOnChange: false)
      .AddJsonFile("appsettings.Local.json", optional: true, reloadOnChange: false)
      .Build();
    services.AddSingleton<IConfiguration>(configuration);

    // Everything the pipeline reads or writes is in data/, beside src/.
    var dataPath = Path.Combine(basePath, "data");

    services.AddFlowthru(b =>
    {
      // UseConfiguration registers the IConfiguration so the Catalog's
      // configuration-bound options items can resolve their sections.
      b.UseConfiguration(configuration);
      // The Catalog's items are on LocalRoot.Data, so their .At(…) paths are
      // under this directory.
      b.BindRoot(LocalRoot.Data, dataPath);
      // Flowthru's own state goes there too, not in the working directory.
      b.UseCacheStorage(s => s.Json().OnLocal(LocalRoot.Data).At(".flowthru/cache.json"));
      b.UseRecordedMetadataStorage(s =>
        s.Json().OnLocal(LocalRoot.Data).At(".flowthru/metadata.json")
      );
      b.RegisterCatalog<Catalog>();

      b.ConfigureMetadata(meta =>
      {
        var metadataPath = Path.Combine(dataPath, ".flowthru", "Metadata");
        meta.AddJsonMetadata(opt => opt.WithOutputDirectory(metadataPath));
        meta.AddMermaidMetadata(opt => opt.WithOutputDirectory(metadataPath));
      });

      b.RegisterFlow<Catalog, ILogger>("DataEngineering", DataEngineeringFlow.Create)
        .WithDescription("Splits iris data into training and test sets with one-hot encoding");

      b.RegisterFlow<Catalog, ILogger>("DataScience", DataScienceFlow.Create)
        .WithDescription("Trains multi-class logistic regression model for iris classification");
    });

    services.AddLogging(logging =>
    {
      logging.AddConsole();
      logging.SetMinimumLevel(LogLevel.Information);
    });
  }
}
