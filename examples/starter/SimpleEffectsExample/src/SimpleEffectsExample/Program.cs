using Flowthru.Cli;
using Flowthru.Data.Catalog;
using Flowthru.Diagnostics;
using Flowthru.Diagnostics.Json;
using Flowthru.Diagnostics.Mermaid;
using Flowthru.Hosting;
using Flowthru.Validation.Runtime;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SimpleEffectsExample.Catalogs;
using SimpleEffectsExample.Flows.Reporting;
using SimpleEffectsExample.Services;

namespace SimpleEffectsExample;

/// <summary>
/// Entry point for the <c>SimpleEffectsExample</c> starter example. Demonstrates the
/// minimal ceremony needed to wire a service-bearing step into a Flowthru flow
/// with full preflight inspection and metadata emission.
/// </summary>
/// <remarks>
/// <para>
/// The pattern shown here is the recommended starting point for any external-system
/// integration: register the service, attach
/// <c>AddFlowServiceInspector&lt;TService&gt;</c> for preflight reachability, and
/// inject the service into the step's <c>Create(...)</c> factory. No Flowthru-specific
/// extension package is required — the user's own service implementation drops in.
/// </para>
/// </remarks>
public class Program
{
  public static Task<int> Main(string[] args) =>
    FlowthruCli.RunStandaloneAsync(
      args,
      services => ConfigureServices(services, Directory.GetCurrentDirectory())
    );

  /// <summary>
  /// Builds a configured service provider. Used by integration tests in
  /// <c>Flowthru.Tests.Examples</c> to run the example end-to-end without going
  /// through the CLI entry point.
  /// </summary>
  public static IServiceProvider ConfigureServices(string? basePath = null)
  {
    var services = new ServiceCollection();
    ConfigureServices(services, basePath ?? Directory.GetCurrentDirectory());
    return services.BuildServiceProvider();
  }

  private static void ConfigureServices(IServiceCollection services, string basePath)
  {
    var configuration = new ConfigurationBuilder()
      .SetBasePath(Path.Combine(basePath, "src", "SimpleEffectsExample"))
      .AddJsonFile("appsettings.json", optional: false, reloadOnChange: false)
      .AddJsonFile("appsettings.Local.json", optional: true, reloadOnChange: false)
      .AddEnvironmentVariables()
      .Build();
    services.AddSingleton<IConfiguration>(configuration);

    // Everything the pipeline reads or writes is in data/, beside src/.
    var dataPath = Path.Combine(basePath, "data");

    // ── External service registration ─────────────────────────────────────
    // RemoteTime:Source picks the implementation: "TimeApi" (the default)
    // calls timeapi.io; "SystemClock" reads the local clock, for offline runs.
    // The Steps depend only on IRemoteTimeService, so they don't change.
    var timeSource = configuration["RemoteTime:Source"];
    if (string.Equals(timeSource, "SystemClock", StringComparison.OrdinalIgnoreCase))
      services.AddSingleton<IRemoteTimeService, SystemClockTimeService>();
    else
      services.AddSingleton<IRemoteTimeService, TimeApiClient>();

    services.AddFlowthru(flowthru =>
    {
      // The Catalog's items are on LocalRoot.Data, so their .At(…) paths are
      // under this directory.
      flowthru.BindRoot(LocalRoot.Data, dataPath);
      // Flowthru's own state goes there too, not in the working directory.
      flowthru.UseCacheStorage(b => b.Json().OnLocal(LocalRoot.Data).At(".flowthru/cache.json"));
      flowthru.UseRecordedMetadataStorage(b =>
        b.Json().OnLocal(LocalRoot.Data).At(".flowthru/metadata.json")
      );
      flowthru.RegisterCatalog<Catalog>();

      // Pre-flight inspector — function-shape overload. Returns
      // Inspect.Pass()/Fail(...); the framework wraps to the internal
      // Validated<PreFlightError, FlowUnit> at the dispatcher boundary.
      flowthru.AddFlowServiceInspector<IRemoteTimeService>(
        async (svc, ct) =>
        {
          if (svc is TimeApiClient apiClient && !await apiClient.PingAsync(ct))
            return Inspect.Fail(
              "timeapi.io is unreachable. Check internet access or service status.",
              source: "RemoteTime"
            );
          return Inspect.Pass();
        }
      );

      flowthru.ConfigureMetadata(meta =>
      {
        var metadataPath = Path.Combine(dataPath, ".flowthru", "Metadata");
        meta.AddJsonMetadata(opt => opt.WithOutputDirectory(metadataPath));
        meta.AddMermaidMetadata(opt => opt.WithOutputDirectory(metadataPath));
        // Diagnostics: register the curated default provider set
        // (StepTimings + RunSummary, both free post-run computations).
        // RowCounts and OutputExistence remain opt-in via the configure
        // lambda when an example wants the heavier observation.
        #region docs:register-diagnostics
        meta.UseDiagnostics();
        #endregion
      });

      flowthru
        .RegisterFlow<Catalog, IRemoteTimeService, ILogger>(
          label: "ReportTime",
          factory: ReportTimeFlow.Create
        )
        .WithDescription(
          "Fetches the current UTC time from a public service and writes a "
            + "formatted report. Demonstrates the effect-as-step pattern."
        );
    });

    services.AddLogging(logging =>
    {
      logging.AddConsole();
      logging.SetMinimumLevel(LogLevel.Information);
    });
  }
}
