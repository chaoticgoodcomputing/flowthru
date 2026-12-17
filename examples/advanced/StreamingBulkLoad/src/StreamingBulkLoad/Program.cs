using System.Diagnostics;
using System.Globalization;
using Flowthru.Data.Catalog;
using Flowthru.Flow;
using Flowthru.Hosting;
using Flowthru.Prelude;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using StreamingBulkLoad.Catalogs;
using StreamingBulkLoad.Catalogs._01_Raw.Schemas;
using StreamingBulkLoad.Flows.EagerIngest;
using StreamingBulkLoad.Flows.Reporting;
using StreamingBulkLoad.Flows.StreamingIngest;

namespace StreamingBulkLoad;

/// <summary>
/// Self-instrumenting entry point. Unlike the CLI-driven examples, this harness
/// wraps each ingest variant in a background RSS sampler so it can measure — in
/// this very process — the peak memory eager and streaming ingest each hold
/// while loading the same Parquet dataset into the same SQLite schema. It then
/// runs a pure-Flowthru Reporting Flow over the samples to emit the verdict.
/// </summary>
/// <remarks>
/// Sequence: generate (once) → warm up → measure Streaming → measure Eager →
/// write <c>memory_samples.csv</c> → run the Reporting Flow → print the numbers.
/// Streaming is measured first, from a clean low baseline, because the OS does
/// not hand working-set back after the eager path balloons it.
/// </remarks>
public static class Program
{
  private const int DefaultRows = 200_000;

  // One in this many generated rows is invalid (zero amount) so the filter
  // demonstrably drops the same count on both paths.
  private const int InvalidEveryNth = 50;

  public static async Task<int> Main(string[] args)
  {
    var rows = ResolveRowCount(args);
    var generateOnly = args.Contains("--generate");
    var dryRun = args.Contains("--dry-run");

    // Everything a run reads or writes is in data/, beside src/.
    var dataDir = Path.Combine(Directory.GetCurrentDirectory(), "data");
    EnsureDirectories(dataDir);

    if (dryRun)
    {
      Console.WriteLine(
        "StreamingBulkLoad --dry-run: EagerIngest, StreamingIngest, Reporting flows registered. No compute."
      );
      return 0;
    }

    // No host here: the harness runs its flows directly, so the catalog is
    // built by hand and given the Data root and the context factory its
    // eager EFCore item takes from services.
    await using var services = new ServiceCollection()
      .AddTransactionsDb(dataDir)
      .BuildServiceProvider();
    var catalog = new Catalog().WithBindingContext(
      new BindingContext(services: services).WithRoot(LocalRoot.Data, dataDir)
    );
    var contexts = services.GetRequiredService<IDbContextFactory<TransactionsDbContext>>();

    if (generateOnly || !File.Exists(ParquetPath(dataDir)))
    {
      await GenerateDatasetAsync(catalog, rows);
      if (generateOnly)
      {
        return 0;
      }
    }

    var (eagerSample, streamingSample) = await MeasureAsync(catalog, contexts, rows);

    await RunFlowOrThrow(ReportingFlow.Create(catalog), "reporting");

    PrintFinalSummary(eagerSample, streamingSample, dataDir);
    return 0;
  }

  /// <summary>
  /// Hosted-run seam, discovered and run by the example integration harness
  /// (which passes the example's root directory as <paramref name="basePath"/>).
  /// </summary>
  /// <remarks>
  /// Stages the inputs first, the way <c>dotnet run</c> would: generate the
  /// dataset and measure both ingest variants if <c>memory_samples.csv</c> is
  /// missing, then empty the table. The hosted run then streams the dataset
  /// into SQLite and renders the report from the staged samples. EagerIngest
  /// is not registered: it would insert the same rows into the same table.
  /// Sync-over-async is confined to this configure-time seam; Task.Run keeps
  /// it safe under test hosts that install a SynchronizationContext.
  /// </remarks>
  public static IServiceProvider ConfigureServices(string? basePath = null)
  {
    var dataDir = Path.Combine(basePath ?? Directory.GetCurrentDirectory(), "data");
    EnsureDirectories(dataDir);

    var services = new ServiceCollection().AddTransactionsDb(dataDir);
    services.AddFlowthru(flowthru =>
    {
      flowthru.BindRoot(LocalRoot.Data, dataDir);
      // Flowthru's own state goes there too, not in the working directory.
      flowthru.UseCacheStorage(item =>
        item.Json().OnLocal(LocalRoot.Data).At(".flowthru/cache.json")
      );
      flowthru.UseRecordedMetadataStorage(item =>
        item.Json().OnLocal(LocalRoot.Data).At(".flowthru/metadata.json")
      );
      flowthru.RegisterCatalog<Catalog>();
      flowthru
        .RegisterFlow<Catalog, IDbContextFactory<TransactionsDbContext>>(
          "StreamingIngest",
          StreamingIngestFlow.Create
        )
        .WithDescription("Streams the Parquet dataset into SQLite one row group at a time");
      flowthru
        .RegisterFlow<Catalog>("Reporting", ReportingFlow.Create)
        .WithDescription("Renders memory_report.md from the measured memory samples");
    });
    var provider = services.BuildServiceProvider();

    Task.Run(() => StageAsync(provider, dataDir, ResolveRowCount([]))).GetAwaiter().GetResult();
    return provider;
  }

  // The one context factory every SQLite context comes from: the eager EFCore
  // item's (through the catalog's services), the streaming sink's, and the
  // harness's clear/count contexts.
  private static IServiceCollection AddTransactionsDb(
    this IServiceCollection services,
    string dataDir
  )
  {
    var dbPath = Path.Combine(dataDir, "02_Intermediate", "transactions.db");
    return services.AddDbContextFactory<TransactionsDbContext>(options =>
      options.UseSqlite($"Data Source={dbPath}")
    );
  }

  private static async Task StageAsync(IServiceProvider provider, string dataDir, int rows)
  {
    var catalog = provider.GetRequiredService<Catalog>();
    var contexts = provider.GetRequiredService<IDbContextFactory<TransactionsDbContext>>();

    if (!File.Exists(ParquetPath(dataDir)))
    {
      await GenerateDatasetAsync(catalog, rows);
    }

    if (!File.Exists(Path.Combine(dataDir, "01_Raw", "memory_samples.csv")))
    {
      await MeasureAsync(catalog, contexts, rows);
    }

    EnsureDatabase(contexts);
    ClearTable(contexts);
  }

  private static string ParquetPath(string dataDir) =>
    Path.Combine(dataDir, "01_Raw", "transactions.parquet");

  /// <summary>
  /// Warms up, measures Streaming then Eager ingest, and writes the samples to
  /// <c>memory_samples.csv</c> for the Reporting Flow.
  /// </summary>
  private static async Task<(MemorySample Eager, MemorySample Streaming)> MeasureAsync(
    Catalog catalog,
    IDbContextFactory<TransactionsDbContext> contexts,
    int rows
  )
  {
    EnsureDatabase(contexts);

    // Warm up the ingest code paths (JIT, Parquet reader, EF bulk) so the
    // first measured run isn't charged for one-time startup cost.
    Console.WriteLine("Warming up ingest paths...");
    ClearTable(contexts);
    await RunFlowOrThrow(StreamingIngestFlow.Create(catalog, contexts), "warmup streaming ingest");

    Console.WriteLine(
      $"\nMeasuring ingest of {rows:N0} rows ({Catalog.WriteRowGroupSize:N0}-row Parquet groups, {Catalog.BulkBatchSize:N0}-row bulk batches)...\n"
    );

    var streamingSample = await MeasureVariantAsync(
      "Streaming",
      contexts,
      () => StreamingIngestFlow.Create(catalog, contexts)
    );
    PrintSample(streamingSample);

    var eagerSample = await MeasureVariantAsync(
      "Eager",
      contexts,
      () => EagerIngestFlow.Create(catalog)
    );
    PrintSample(eagerSample);

    // Persist the measured facts as a Raw CSV, then let a pure Flowthru Flow
    // read them back and render the report — the example proving its own thesis.
    await RunIoOrThrow(
      catalog.MemorySamples.Save(new[] { eagerSample, streamingSample }),
      "write memory_samples.csv"
    );

    return (eagerSample, streamingSample);
  }

  // ── Measurement ────────────────────────────────────────────────────────

  private static async Task<MemorySample> MeasureVariantAsync(
    string variant,
    IDbContextFactory<TransactionsDbContext> contexts,
    Func<BuiltFlow> buildFlow
  )
  {
    ClearTable(contexts);

    // Establish a clean managed baseline so the in-window peak reflects this
    // variant's own allocations.
    GC.Collect(2, GCCollectionMode.Forced, blocking: true);
    GC.WaitForPendingFinalizers();
    GC.Collect(2, GCCollectionMode.Forced, blocking: true);

    using var sampler = new RssSampler();
    sampler.Start();
    var stopwatch = Stopwatch.StartNew();

    var result = await buildFlow().RunAsync();

    stopwatch.Stop();
    sampler.Stop();

    if (!result.IsSuccess)
    {
      var failure = result.FirstFailure;
      throw new InvalidOperationException(
        $"{variant} ingest failed: {failure?.Error?.ToString() ?? "unknown error"}"
      );
    }

    var rowCount = CountRows(contexts);

    return new MemorySample
    {
      Variant = variant,
      RowCount = rowCount,
      PeakWorkingSetBytes = sampler.PeakWorkingSetBytes,
      PeakManagedBytes = sampler.PeakManagedBytes,
      DurationMs = stopwatch.ElapsedMilliseconds,
    };
  }

  /// <summary>
  /// Background sampler tracking the peak OS working set and managed heap over a
  /// measurement window. Polls every 25 ms — fast enough to catch a transient
  /// O(file) spike, cheap enough not to perturb the run.
  /// </summary>
  private sealed class RssSampler : IDisposable
  {
    private readonly Process _process = Process.GetCurrentProcess();
    private volatile bool _running;
    private Thread? _thread;

    public long PeakWorkingSetBytes { get; private set; }
    public long PeakManagedBytes { get; private set; }

    public void Start()
    {
      _process.Refresh();
      PeakWorkingSetBytes = _process.WorkingSet64;
      PeakManagedBytes = GC.GetTotalMemory(forceFullCollection: false);
      _running = true;
      _thread = new Thread(Loop) { IsBackground = true, Name = "rss-sampler" };
      _thread.Start();
    }

    private void Loop()
    {
      while (_running)
      {
        Observe();
        Thread.Sleep(25);
      }
    }

    private void Observe()
    {
      _process.Refresh();
      var workingSet = _process.WorkingSet64;
      if (workingSet > PeakWorkingSetBytes)
        PeakWorkingSetBytes = workingSet;
      var managed = GC.GetTotalMemory(forceFullCollection: false);
      if (managed > PeakManagedBytes)
        PeakManagedBytes = managed;
    }

    public void Stop()
    {
      _running = false;
      _thread?.Join();
      Observe();
    }

    public void Dispose()
    {
      _running = false;
      _process.Dispose();
    }
  }

  // ── Dataset generation ───────────────────────────────────────────────────

  private static async Task GenerateDatasetAsync(Catalog catalog, int rows)
  {
    Console.WriteLine($"Generating {rows:N0}-row multi-row-group Parquet dataset...");
    await RunIoOrThrow(
      catalog.RawTransactions.Save(GenerateRows(rows)),
      "generate transactions.parquet"
    );
    Console.WriteLine("Dataset written to data/01_Raw/transactions.parquet");
  }

  private static IEnumerable<TransactionRecord> GenerateRows(int count)
  {
    // Deterministic seed so re-runs produce the same dataset (stable report).
    var random = new Random(12345);
    var baseTime = new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    // Noisy source categories — mixed case and stray whitespace — so the
    // streaming .Map normalisation has real work to do.
    string[] categories =
    {
      " groceries ",
      "RENT",
      "utilities",
      " Travel",
      "dining ",
      "Salary",
      "  Fees",
    };

    for (var i = 0; i < count; i++)
    {
      var invalid = i % InvalidEveryNth == 0;
      yield return new TransactionRecord
      {
        Id = i,
        AccountId = 1_000 + (i % 5_000),
        AmountCents = invalid ? 0 : random.Next(-50_000, 500_000),
        Category = categories[i % categories.Length],
        TimestampUtc = baseTime.AddSeconds(i),
      };
    }
  }

  // ── SQLite helpers ───────────────────────────────────────────────────────

  private static void EnsureDatabase(IDbContextFactory<TransactionsDbContext> contexts)
  {
    using var db = contexts.CreateDbContext();
    db.Database.EnsureCreated();
  }

  private static void ClearTable(IDbContextFactory<TransactionsDbContext> contexts)
  {
    using var db = contexts.CreateDbContext();
    db.Transactions.ExecuteDelete();
  }

  private static int CountRows(IDbContextFactory<TransactionsDbContext> contexts)
  {
    using var db = contexts.CreateDbContext();
    return db.Transactions.Count();
  }

  // ── Plumbing ─────────────────────────────────────────────────────────────

  private static int ResolveRowCount(string[] args)
  {
    for (var i = 0; i < args.Length - 1; i++)
    {
      if (
        args[i] == "--rows"
        && int.TryParse(
          args[i + 1],
          NumberStyles.Integer,
          CultureInfo.InvariantCulture,
          out var parsed
        )
        && parsed > 0
      )
      {
        return parsed;
      }
    }

    var env = Environment.GetEnvironmentVariable("STREAMINGBULKLOAD_ROWS");
    if (
      int.TryParse(env, NumberStyles.Integer, CultureInfo.InvariantCulture, out var fromEnv)
      && fromEnv > 0
    )
    {
      return fromEnv;
    }

    return DefaultRows;
  }

  private static void EnsureDirectories(string dataDir)
  {
    Directory.CreateDirectory(Path.Combine(dataDir, "01_Raw"));
    Directory.CreateDirectory(Path.Combine(dataDir, "02_Intermediate"));
    Directory.CreateDirectory(Path.Combine(dataDir, "04_Reporting"));
  }

  private static async Task RunFlowOrThrow(BuiltFlow flow, string what)
  {
    var result = await flow.RunAsync();
    if (!result.IsSuccess)
    {
      var failure = result.FirstFailure;
      throw new InvalidOperationException(
        $"{what} failed: {failure?.Error?.ToString() ?? "unknown error"}"
      );
    }
  }

  private static async Task RunIoOrThrow(FlowIO<FlowUnit> io, string what)
  {
    var result = await io.Run();
    if (result is EffResult<FlowUnit>.Failure failure)
    {
      throw new InvalidOperationException($"{what} failed: {failure.Error}");
    }
  }

  // ── Console output ───────────────────────────────────────────────────────

  private static void PrintSample(MemorySample sample)
  {
    Console.WriteLine(
      $"  {sample.Variant, -9} | rows {sample.RowCount, 10:N0} | peak managed {Mb(sample.PeakManagedBytes), 8:N1} MB "
        + $"| peak working set {Mb(sample.PeakWorkingSetBytes), 8:N1} MB | {sample.DurationMs, 6:N0} ms"
    );
  }

  private static void PrintFinalSummary(MemorySample eager, MemorySample streaming, string dataDir)
  {
    var ratio =
      eager.PeakManagedBytes > 0
        ? 100.0 * streaming.PeakManagedBytes / eager.PeakManagedBytes
        : 0.0;

    Console.WriteLine();
    Console.WriteLine("──────────────────────────────────────────────────────────────");
    Console.WriteLine($"  Eager peak managed:     {Mb(eager.PeakManagedBytes), 8:N1} MB");
    Console.WriteLine($"  Streaming peak managed: {Mb(streaming.PeakManagedBytes), 8:N1} MB");
    Console.WriteLine(
      $"  Streaming held peak to {ratio:N1}% of eager (both loaded {eager.RowCount:N0} rows)."
    );
    Console.WriteLine("──────────────────────────────────────────────────────────────");
    Console.WriteLine($"  Report: {Path.Combine(dataDir, "04_Reporting", "memory_report.md")}");
    Console.WriteLine();
  }

  private static double Mb(long bytes) => bytes / (1024.0 * 1024.0);
}
