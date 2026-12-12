using System.Collections.Concurrent;
using System.Text.Json;
using Flowthru.Caching;
using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;
using Flowthru.Extensions.EFCore.Tests.Fixtures;
using Flowthru.Flow;
using Flowthru.Hosting;
using Flowthru.State;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Flowthru.Extensions.EFCore.Tests;

/// <summary>
/// An EF Core item declared <c>.Staged()</c> derives its staging table. On
/// SQLite, which has no schemas, that is a table named <c>{table}_staging</c>
/// in the same database: a run creates it, the item's checks audit it, and
/// Core publishes it into the item's table with one <c>INSERT … SELECT</c>.
/// </summary>
[TestFixture]
[Category("EFCore")]
public class EFCoreDerivedStagingTests
{
  private IDbContextFactory<TestDbContext> _factory = null!;
  private string _dbPath = null!;
  private string _dir = null!;

  [SetUp]
  public void SetUp()
  {
    (_factory, _dbPath) = TestDbContextFactoryBuilder.Build();
    _dir = Path.Combine(Path.GetTempPath(), $"flowthru-ef-derived-{Guid.NewGuid():N}");
    Directory.CreateDirectory(_dir);
  }

  [TearDown]
  public void TearDown()
  {
    SqliteConnection.ClearAllPools();
    File.Delete(_dbPath);
    try
    {
      Directory.Delete(_dir, recursive: true);
    }
    catch (IOException) { }
  }

  private static readonly TestEntity[] Good =
  [
    new()
    {
      Id = 1,
      Name = "one",
      Value = 1,
    },
    new()
    {
      Id = 2,
      Name = "two",
      Value = 2,
    },
  ];

  private static readonly TestEntity[] Negative =
  [
    new()
    {
      Id = 3,
      Name = "three",
      Value = 3,
    },
    new()
    {
      Id = 4,
      Name = "four",
      Value = -4,
    },
  ];

  public sealed class StagedCatalog(string dir) : CatalogAbstract("Staged")
  {
    public IItem<IEnumerable<TestEntity>> Incoming =>
      Declare(
        Item.Of<IEnumerable<TestEntity>>("Incoming")
          .Bind(b => b.Json().AtPath(Path.Combine(dir, "incoming.json")))
      );

    public IItem<IEnumerable<TestEntity>> Items =>
      Declare(
        Item.Of<IEnumerable<TestEntity>>("Items")
          .CheckEach(
            condition: e => e.Value >= 0,
            label: "values should not be negative",
            at: CheckAt.AfterWrite
          )
          .Staged()
          .Bind(b => b.Using<TestDbContext>().EFCoreTable())
      );
  }

  private sealed class Captured : ILoggerProvider
  {
    public ConcurrentQueue<string> Lines { get; } = new();

    public ILogger CreateLogger(string categoryName) => new Logger(Lines);

    public void Dispose() { }

    private sealed class Logger(ConcurrentQueue<string> lines) : ILogger
    {
      public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => null;

      public bool IsEnabled(LogLevel logLevel) => true;

      public void Log<TState>(
        LogLevel logLevel,
        EventId eventId,
        TState state,
        Exception? exception,
        Func<TState, Exception?, string> formatter
      ) => lines.Enqueue(formatter(state, exception));
    }
  }

  private async Task<(FlowResult Result, IReadOnlyList<string> Log)> RunAsync(
    IEnumerable<TestEntity> incoming
  )
  {
    File.WriteAllText(Path.Combine(_dir, "incoming.json"), JsonSerializer.Serialize(incoming));
    var log = new Captured();
    var services = new ServiceCollection();
    services.AddLogging(l => l.AddProvider(log));
    services.AddSingleton(_factory);
    services.AddFlowthru(b =>
    {
      b.RegisterCatalog(_ => new StagedCatalog(_dir));
      b.RegisterFlow<StagedCatalog>(
        "main",
        c =>
          FlowBuilder.CreateFlow(
            "main",
            p =>
              p.AddStep(
                "load",
                (IEnumerable<TestEntity> r) => r,
                c.Incoming,
                c.Items,
                codeVersion: null
              )
          )
      );
      b.UseCacheStorage(c => c.Json().AtPath(Path.Combine(_dir, "cache.json")));
      b.UseRecordedMetadataStorage(m => m.Json().AtPath(Path.Combine(_dir, "metadata.json")));
    });
    await using var sp = services.BuildServiceProvider();
    var result = await sp.GetRequiredService<IFlowthruService>()
      .RunAsync((string?)null, ExecutionOptions.Default);
    return (result, log.Lines.ToList());
  }

  private List<(int Id, double Value)> Rows(string table)
  {
    using var connection = new SqliteConnection($"Data Source={_dbPath}");
    connection.Open();
    using var command = connection.CreateCommand();
    command.CommandText = $"SELECT \"Id\", \"Value\" FROM \"{table}\" ORDER BY \"Id\"";
    using var reader = command.ExecuteReader();
    var rows = new List<(int, double)>();
    while (reader.Read())
      rows.Add((reader.GetInt32(0), reader.GetDouble(1)));
    return rows;
  }

  [Test]
  public async Task AStagedTable_StagesInASuffixedTable_AndPublishesNatively()
  {
    var (result, log) = await RunAsync(Good);

    Assert.That(result.IsSuccess, Is.True, () => string.Join("; ", result.StepResults));
    Assert.That(Rows("Items"), Is.EqualTo(new[] { (1, 1.0), (2, 2.0) }));
    Assert.That(
      Rows("Items_staging"),
      Is.EqualTo(new[] { (1, 1.0), (2, 2.0) }),
      "A native copy leaves the staging table's rows."
    );
    Assert.That(
      log.Any(l => l.Contains("Items.Staging → Items: Native", StringComparison.Ordinal)),
      Is.True,
      string.Join("\n", log.Where(l => l.Contains('⇪')))
    );
  }

  [Test]
  public async Task AFailedAudit_KeepsTheTable_AndMarksTheStagingTableInvalid()
  {
    await RunAsync(Good);

    var (result, _) = await RunAsync(Negative);

    Assert.That(result.IsSuccess, Is.False);
    Assert.That(Rows("Items"), Is.EqualTo(new[] { (1, 1.0), (2, 2.0) }));
    Assert.That(Rows("Items_staging"), Is.EqualTo(new[] { (3, 3.0), (4, -4.0) }));
    Assert.That(InvalidItems(), Does.Contain("Items.Staging"));
  }

  [Test]
  public async Task ARerunWithGoodRows_PublishesThem_AndClearsTheMark()
  {
    await RunAsync(Good);
    await RunAsync(Negative);

    var (result, _) = await RunAsync(
      [
        new()
        {
          Id = 5,
          Name = "five",
          Value = 5,
        },
      ]
    );

    Assert.That(result.IsSuccess, Is.True, () => string.Join("; ", result.StepResults));
    Assert.That(Rows("Items"), Is.EqualTo(new[] { (5, 5.0) }));
    Assert.That(InvalidItems(), Does.Not.Contain("Items.Staging"));
  }

  /// <summary>The labels the recorded metadata marks invalid.</summary>
  private IEnumerable<string> InvalidItems()
  {
    using var metadata = JsonDocument.Parse(File.ReadAllText(Path.Combine(_dir, "metadata.json")));
    return metadata
      .RootElement.GetProperty("InvalidItems")
      .EnumerateObject()
      .Select(p => p.Name)
      .ToList();
  }

  // ── Where a staging table can't be derived ──────────────────────────────

  private static IBinding<IEnumerable<TestEntity>> StagingOf(
    Func<
      ServiceBinding<IEnumerable<TestEntity>, TestDbContext>,
      IBinding<IEnumerable<TestEntity>>
    > bind
  )
  {
    var binding = Item.Of<IEnumerable<TestEntity>>("Items")
      .Bind(b => bind(b.Using<TestDbContext>()))
      .Binding!;
    return ((IStageableBinding)binding).DeriveStaging(
      new StagingRequest<IEnumerable<TestEntity>>("Items", binding)
    );
  }

  [Test]
  public void AProviderWithoutTables_CantDeriveAStagingTable()
  {
    using var services = new ServiceCollection()
      .AddDbContextFactory<TestDbContext>(o => o.UseInMemoryDatabase($"derived-{Guid.NewGuid()}"))
      .BuildServiceProvider();
    var staging = StagingOf(b => b.EFCoreTable());

    var error = Assert.Throws<InvalidOperationException>(
      () => staging.CreateAdapter(new BindingContext(services: services).ForItem("Items.Staging"))
    );

    Assert.That(error!.Message, Does.Contain("has no tables"));
  }

  [Test]
  public void AStagingSchema_OnAProviderWithoutSchemas_IsRefused()
  {
    using var services = new ServiceCollection().AddSingleton(_factory).BuildServiceProvider();
    var staging = StagingOf(b => b.EFCoreTable().WithStagingSchema("staging"));

    var error = Assert.Throws<InvalidOperationException>(
      () => staging.CreateAdapter(new BindingContext(services: services).ForItem("Items.Staging"))
    );

    Assert.That(error!.Message, Does.Contain("has no schemas"));
  }

  [Test]
  public void TheStagingBinding_SaysItIsOne_AndKeepsTheItemsOptions()
  {
    var binding = Item.Of<IEnumerable<TestEntity>>("Items")
      .Bind(b => b.Using<TestDbContext>().EFCoreTable().AllowEmpty().WithStagingSchema("audit"))
      .Binding!;

    var staging = ((IStageableBinding)binding).DeriveStaging(
      new StagingRequest<IEnumerable<TestEntity>>("Items", binding)
    );

    Assert.That(staging, Is.InstanceOf<EFCoreTableBinding<TestEntity, TestDbContext>>());
    Assert.That(
      staging.Values,
      Is.EquivalentTo(
        new Dictionary<string, string>
        {
          ["AllowEmpty"] = "true",
          ["StagingSchema"] = "audit",
          ["Staging"] = "true",
        }
      )
    );
  }
}
