using System.Text.Json;
using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;
using Flowthru.Data.Storage;
using Flowthru.Data.Storage.EFCore;
using Flowthru.Extensions.EFCore.Tests.Fixtures;
using Flowthru.Flow;
using Flowthru.Hosting;
using Flowthru.Prelude;
using Flowthru.Validation.Runtime;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;

namespace Flowthru.Extensions.EFCore.Tests;

/// <summary>
/// The EF Core adapters that can't stage a write: one over an injected
/// context, one whose provider isn't relational, and one whose execution
/// strategy retries. Each reports <c>CanStage == false</c> and saves directly,
/// so a failed <c>AfterWrite</c> check leaves the write in the store.
/// </summary>
[TestFixture]
[Category("EFCore")]
public class EFCoreUnstagedWriteTests
{
  private readonly List<string> _paths = [];

  [TearDown]
  public void TearDown()
  {
    foreach (var path in _paths)
    {
      try
      {
        File.Delete(path);
      }
      catch (IOException) { }
    }
    _paths.Clear();
  }

  private static readonly TestEntity[] Rows =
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

  private static async Task<TValue> Ok<TValue>(FlowIO<TValue> io)
  {
    var result = await io.Run();
    Assert.That(
      result,
      Is.InstanceOf<EffResult<TValue>.Success>(),
      () => $"Expected success, got {result}."
    );
    return ((EffResult<TValue>.Success)result).Value;
  }

  private IDbContextFactory<TestDbContext> SqliteFactory()
  {
    var (factory, path) = TestDbContextFactoryBuilder.Build();
    _paths.Add(path);
    return factory;
  }

  private static IDbContextFactory<TestDbContext> InMemoryFactory() =>
    new TestSqliteFactory(
      new DbContextOptionsBuilder<TestDbContext>()
        .UseInMemoryDatabase($"flowthru-unstaged-{Guid.NewGuid():N}")
        .Options
    );

  /// <summary>A SQLite file whose contexts retry on failure.</summary>
  private IDbContextFactory<TestDbContext> RetryingSqliteFactory()
  {
    var (_, path) = TestDbContextFactoryBuilder.Build();
    _paths.Add(path);
    return new TestSqliteFactory(
      new DbContextOptionsBuilder<TestDbContext>()
        .UseSqlite($"Data Source={path}", o => o.ExecutionStrategy(d => new RetryingStrategy(d)))
        .Options
    );
  }

  /// <summary>An execution strategy that retries, so it refuses user transactions.</summary>
  private sealed class RetryingStrategy(ExecutionStrategyDependencies dependencies)
    : ExecutionStrategy(dependencies, maxRetryCount: 3, maxRetryDelay: TimeSpan.FromMilliseconds(1))
  {
    protected override bool ShouldRetryOn(Exception exception) => false;
  }

  private static async Task<List<TestEntity>> StoredAsync(IDbContextFactory<TestDbContext> factory)
  {
    await using var db = factory.CreateDbContext();
    return await db.Items.AsNoTracking().OrderBy(e => e.Id).ToListAsync();
  }

  // ── An injected context ───────────────────────────────────────────────

  [Test]
  public async Task AnInjectedContext_CantStage_AndSavesWithoutATransaction()
  {
    var factory = SqliteFactory();
    await using var context = factory.CreateDbContext();
    var adapter = new EFCoreStorageAdapter<TestEntity>(context);

    Assert.That(adapter.CanStage, Is.False);
    await Ok(adapter.Save(Rows));

    Assert.That(context.Database.CurrentTransaction, Is.Null);
    Assert.That(await StoredAsync(factory), Is.EqualTo(Rows));
  }

  [Test]
  public async Task AnInjectedContext_RefusesToStage()
  {
    var factory = SqliteFactory();
    await using var context = factory.CreateDbContext();
    var adapter = new EFCoreStorageAdapter<TestEntity>(context);

    var result = await adapter.Stage(Rows).Run();

    Assert.That(result, Is.InstanceOf<EffResult<IStagedWrite<IEnumerable<TestEntity>>>.Failure>());
  }

  // ── A provider without transactions ───────────────────────────────────

  [Test]
  public async Task ANonRelationalProvider_CantStage_AndSavesDirectly()
  {
    var factory = InMemoryFactory();
    var adapter = new EFCoreStorageAdapter<TestEntity>(() => factory.CreateDbContext());

    Assert.That(adapter.CanStage, Is.False);
    await Ok(adapter.Save(Rows));

    Assert.That(await StoredAsync(factory), Is.EqualTo(Rows));
  }

  [Test]
  public async Task ANonRelationalProvider_KeepsAWriteItsAfterWriteCheckFails()
  {
    var factory = InMemoryFactory();

    var result = await RunRejectingStepAsync(factory);

    Assert.That(CheckFailure(result).Timing, Is.EqualTo(CheckAt.AfterWrite));
    Assert.That(await StoredAsync(factory), Is.EqualTo(Rows));
  }

  // ── A retrying execution strategy ─────────────────────────────────────

  [Test]
  public async Task ARetryingExecutionStrategy_CantStage_AndSavesDirectly()
  {
    var factory = RetryingSqliteFactory();
    var adapter = new EFCoreStorageAdapter<TestEntity>(() => factory.CreateDbContext());

    Assert.That(adapter.CanStage, Is.False);
    await Ok(adapter.Save(Rows));

    Assert.That(await StoredAsync(factory), Is.EqualTo(Rows));
  }

  [Test]
  public async Task ARetryingExecutionStrategy_KeepsAWriteItsAfterWriteCheckFails()
  {
    var factory = RetryingSqliteFactory();

    var result = await RunRejectingStepAsync(factory);

    Assert.That(CheckFailure(result).Timing, Is.EqualTo(CheckAt.AfterWrite));
    Assert.That(await StoredAsync(factory), Is.EqualTo(Rows));
  }

  // ── Through a step ────────────────────────────────────────────────────

  public sealed class RejectingCatalog : CatalogAbstract
  {
    public static string InputPath { get; set; } = "";

    public IItem<IEnumerable<TestEntity>> Incoming =>
      Declare(Item.Of<IEnumerable<TestEntity>>("Incoming").Bind(b => b.Json().AtPath(InputPath)));

    // Fails on any write, after it lands.
    public IItem<IEnumerable<TestEntity>> Items =>
      Declare(
        Item.Of<IEnumerable<TestEntity>>("Items")
          .Check(
            condition: r => r.RowCount().MustBeLessOrEqualTo(0),
            label: "the table should be empty",
            at: CheckAt.AfterWrite
          )
          .Bind(b => b.Using<TestDbContext>().EFCoreTable())
      );
  }

  /// <summary>Write <see cref="Rows"/> through a step whose AfterWrite check rejects them.</summary>
  private async Task<FlowResult> RunRejectingStepAsync(IDbContextFactory<TestDbContext> factory)
  {
    var inputPath = Path.Combine(
      Path.GetTempPath(),
      $"flowthru-unstaged-input-{Guid.NewGuid():N}.json"
    );
    _paths.Add(inputPath);
    await File.WriteAllTextAsync(inputPath, JsonSerializer.Serialize(Rows));
    RejectingCatalog.InputPath = inputPath;

    var services = new ServiceCollection();
    services.AddSingleton(factory);
    services.AddFlowthru(b => b.RegisterCatalog<RejectingCatalog>());
    await using var sp = services.BuildServiceProvider();
    var catalog = sp.GetRequiredService<RejectingCatalog>();
    var flow = FlowBuilder.CreateFlow(
      "reject",
      b =>
        b.AddStep<IEnumerable<TestEntity>, IEnumerable<TestEntity>>(
          "reject",
          rows => rows,
          catalog.Incoming,
          catalog.Items
        )
    );
    return await flow.RunAsync();
  }

  private static RuntimeError.CheckFailed CheckFailure(FlowResult result)
  {
    var failed = result.StepResults.OfType<StepResult.Failed>().Single();
    return (RuntimeError.CheckFailed)((RuntimeError.StepFailed)failed.Error).Cause;
  }
}
