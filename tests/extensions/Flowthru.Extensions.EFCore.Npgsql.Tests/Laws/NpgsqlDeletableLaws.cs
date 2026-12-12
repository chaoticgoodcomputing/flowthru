using Flowthru.Data.Catalog;
using Flowthru.Extensions.EFCore.Npgsql.Tests.Fixtures;
using Flowthru.Tests.Kits;
using Flowthru.Tests.Kits.Catalog;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Flowthru.Extensions.EFCore.Npgsql.Tests.Laws;

/// <summary>
/// Runs <see cref="IDeletableBindingLaws{T}"/> against EF Core bindings on
/// PostgreSQL, each test over its own fresh database.
/// </summary>
public abstract class NpgsqlDeletableLawsBase<T> : IDeletableBindingLaws<T>
  where T : notnull
{
  private StagingServer _server = null!;
  private ServiceProvider? _services;

  [OneTimeSetUp]
  public async Task StartServer() => _server = await StagingServer.StartAsync();

  [OneTimeTearDown]
  public async Task StopServer()
  {
    if (_server is not null)
      await _server.DisposeAsync();
  }

  [SetUp]
  public async Task CreateDatabase()
  {
    var connectionString = await _server.CreateEmptyDatabaseAsync();
    IDbContextFactory<StampedDbContext> factory = new Factory<StampedDbContext>(
      new DbContextOptionsBuilder<StampedDbContext>().UseNpgsql(connectionString).Options,
      options => new StampedDbContext(options)
    );
    await using (var context = factory.CreateDbContext())
      await context.Database.EnsureCreatedAsync();
    _services = new ServiceCollection().AddSingleton(factory).BuildServiceProvider();
  }

  [TearDown]
  public async Task DisposeServices()
  {
    if (_services is not null)
      await _services.DisposeAsync();
  }

  protected override BindingContext Context =>
    new BindingContext(services: _services).ForItem("Transient");
}

/// <summary>An <c>EFCoreTable()</c> on PostgreSQL deletes its rows.</summary>
[TestFixture]
[Category("RequiresDocker")]
public class NpgsqlEFCoreTableDeletableLaws : NpgsqlDeletableLawsBase<IEnumerable<StampedRecord>>
{
  protected override IBinding<IEnumerable<StampedRecord>> CreateBinding() =>
    Item.Of<IEnumerable<StampedRecord>>("Records")
      .Bind(b => b.Using<StampedDbContext>().EFCoreTable())
      .Binding!;

  protected override IEnumerable<StampedRecord> Sample =>
    [StampedRecord.At(1, "a", 1), StampedRecord.At(2, "b", 2)];
}

/// <summary>An <c>NpgsqlTable()</c> deletes its rows.</summary>
[LawsSubject(typeof(NpgsqlTableBinding<,>))]
[TestFixture]
[Category("RequiresDocker")]
public class NpgsqlTableDeletableLaws : NpgsqlDeletableLawsBase<IEnumerable<StampedRecord>>
{
  protected override IBinding<IEnumerable<StampedRecord>> CreateBinding() =>
    Item.Of<IEnumerable<StampedRecord>>("Records")
      .Bind(b => b.Using<StampedDbContext>().NpgsqlTable())
      .Binding!;

  protected override IEnumerable<StampedRecord> Sample =>
    [StampedRecord.At(1, "a", 1), StampedRecord.At(2, "b", 2)];
}

/// <summary>An <c>EFCoreEntity()</c> on PostgreSQL deletes its row.</summary>
[TestFixture]
[Category("RequiresDocker")]
public class NpgsqlEFCoreEntityDeletableLaws : NpgsqlDeletableLawsBase<StampedRecord>
{
  protected override IBinding<StampedRecord> CreateBinding() =>
    Item.Of<StampedRecord>("Latest").Bind(b => b.Using<StampedDbContext>().EFCoreEntity()).Binding!;

  protected override StampedRecord Sample => StampedRecord.At(1, "a", 1);
}
