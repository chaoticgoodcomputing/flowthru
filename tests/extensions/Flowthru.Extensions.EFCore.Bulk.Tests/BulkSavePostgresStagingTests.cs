using Flowthru.Data.Catalog;
using Flowthru.Data.Storage.EFCore;
using Flowthru.Prelude;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Flowthru.Extensions.EFCore.Bulk.Tests;

/// <summary>
/// The bulk saves stage on PostgreSQL too: binary <c>COPY</c>, the upsert's
/// temp table and <c>TRUNCATE</c> all run inside the staging transaction.
/// Runs only when <c>FLOWTHRU_PG_TEST_CONNSTRING</c> points at a server.
/// </summary>
[TestFixture]
[Category("RequiresDocker")]
public class BulkSavePostgresStagingTests
{
  private const string ServerVariable = "FLOWTHRU_PG_TEST_CONNSTRING";

  private TestDbContextFactory _factory = null!;

  [SetUp]
  public async Task SetUp()
  {
    var admin = Environment.GetEnvironmentVariable(ServerVariable);
    Assume.That(admin, Is.Not.Null.And.Not.Empty, $"Set {ServerVariable} to run.");
    var dbName = $"bulk_staged_{Guid.NewGuid():N}";
    await using (var connection = new NpgsqlConnection(admin))
    {
      await connection.OpenAsync();
      await using var create = new NpgsqlCommand($"CREATE DATABASE \"{dbName}\"", connection);
      await create.ExecuteNonQueryAsync();
    }
    var connectionString = new NpgsqlConnectionStringBuilder(admin)
    {
      Database = dbName,
    }.ConnectionString;
    _factory = new TestDbContextFactory(
      new DbContextOptionsBuilder<TestDbContext>().UseNpgsql(connectionString).Options
    );
    await using var ctx = _factory.CreateDbContext();
    await ctx.Database.EnsureCreatedAsync();
    ctx.TestEntities.AddRange(
      new TestEntity { Id = 1, Name = "one" },
      new TestEntity { Id = 2, Name = "two" }
    );
    await ctx.SaveChangesAsync();
  }

  private static async Task<T> Unwrap<T>(FlowIO<T> io)
  {
    var result = await io.Run();
    return result is EffResult<T>.Success success
      ? success.Value
      : throw new AssertionException($"Expected success, got {result}.");
  }

  private static IEnumerable<string> Names(IEnumerable<TestEntity> rows) =>
    rows.OrderBy(r => r.Id).Select(r => $"{r.Id}:{r.Name}");

  private static IEnumerable<TestCaseData> Saves()
  {
    yield return new TestCaseData(BulkSave.Insert<TestEntity, TestDbContext>()).SetArgDisplayNames(
      "Insert"
    );
    yield return new TestCaseData(
      BulkSave.InsertOrUpdate<TestEntity, TestDbContext>()
    ).SetArgDisplayNames("InsertOrUpdate");
    yield return new TestCaseData(
      BulkSave.TruncateAndInsert<TestEntity, TestDbContext>()
    ).SetArgDisplayNames("TruncateAndInsert");
  }

  private static readonly TestEntity[] Incoming =
  [
    new() { Id = 3, Name = "three" },
    new() { Id = 4, Name = "four" },
  ];

  [TestCaseSource(nameof(Saves))]
  public async Task ABulkSave_Staged_ReadsBackInside_AndDiscardRollsBack(
    EFCoreSave<TestDbContext, IEnumerable<TestEntity>> save
  )
  {
    var adapter = new EFCoreStorageAdapter<TestEntity>(
      () => _factory.CreateDbContext(),
      saveFunc: (db, rows, ct) => save.Write((TestDbContext)db, rows, ct)
    );
    Assert.That(adapter.CanStage, Is.True);

    var staged = await Unwrap(adapter.Stage(Incoming));
    // No read from another connection while staged: TRUNCATE holds an
    // ACCESS EXCLUSIVE lock until the transaction ends.
    var read = Names(await Unwrap(staged.Load())).ToList();
    await Unwrap(staged.Discard());

    Assert.That(read, Does.Contain("3:three").And.Contain("4:four"));
    Assert.That(Names(await Unwrap(adapter.Load())), Is.EqualTo(new[] { "1:one", "2:two" }));
  }
}
