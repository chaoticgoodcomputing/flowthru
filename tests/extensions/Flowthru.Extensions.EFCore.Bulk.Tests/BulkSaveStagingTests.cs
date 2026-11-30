using Flowthru.Data.Storage;
using Flowthru.Data.Storage.EFCore;
using Flowthru.Prelude;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Flowthru.Extensions.EFCore.Bulk.Tests;

/// <summary>
/// ADR 0013: a bulk save stages like any other EF Core save. EFCore.BulkExtensions
/// enlists in the context's current transaction, so the staged write reads
/// the bulk-loaded rows inside it, and discarding rolls them back.
/// </summary>
[TestFixture]
[Category("EFCore")]
public class BulkSaveStagingTests
{
  private SqliteConnection _connection = null!;
  private TestDbContextFactory _factory = null!;

  [SetUp]
  public async Task SetUp()
  {
    // One open in-memory connection that every context shares: a command
    // that didn't enlist in the staging transaction would throw.
    _connection = new SqliteConnection("Data Source=:memory:");
    await _connection.OpenAsync();
    _factory = new TestDbContextFactory(
      new DbContextOptionsBuilder<TestDbContext>().UseSqlite(_connection).Options
    );
    await using var ctx = _factory.CreateDbContext();
    await ctx.Database.EnsureCreatedAsync();
    ctx.TestEntities.AddRange(
      new TestEntity { Id = 1, Name = "one" },
      new TestEntity { Id = 2, Name = "two" }
    );
    await ctx.SaveChangesAsync();
  }

  [TearDown]
  public async Task TearDown() => await _connection.DisposeAsync();

  private static async Task<T> Ok<T>(FlowIO<T> io) => Unwrap(await io.Run());

  private static T Unwrap<T>(EffResult<T> result) =>
    result is EffResult<T>.Success success
      ? success.Value
      : throw new AssertionException($"Expected success, got {result}.");

  private static IEnumerable<string> Names(IEnumerable<TestEntity> rows) =>
    rows.OrderBy(r => r.Id).Select(r => $"{r.Id}:{r.Name}");

  private static IEnumerable<TestCaseData> Saves()
  {
    yield return new TestCaseData(
      BulkSave.InsertOrUpdate<TestEntity, TestDbContext>()
    ).SetArgDisplayNames("InsertOrUpdate");
    yield return new TestCaseData(
      BulkSave.TruncateAndInsert<TestEntity, TestDbContext>()
    ).SetArgDisplayNames("TruncateAndInsert");
  }

  private EFCoreStorageAdapter<TestEntity> Adapter(
    Func<TestDbContext, IEnumerable<TestEntity>, CancellationToken, Task> save
  ) =>
    new(
      () => _factory.CreateDbContext(),
      saveFunc: (db, rows, ct) => save((TestDbContext)db, rows, ct)
    );

  private static readonly TestEntity[] Incoming =
  [
    new() { Id = 2, Name = "two, changed" },
    new() { Id = 3, Name = "three" },
  ];

  [TestCaseSource(nameof(Saves))]
  public async Task ABulkSave_Stages_AndReadsBackInsideTheTransaction(
    Func<TestDbContext, IEnumerable<TestEntity>, CancellationToken, Task> save
  )
  {
    var adapter = Adapter(save);
    Assert.That(adapter.CanStage, Is.True);

    var staged = await Ok(adapter.Stage(Incoming));
    var read = Names(await Ok(staged.Load())).ToList();
    await Ok(staged.Discard());

    Assert.That(read, Does.Contain("2:two, changed").And.Contain("3:three"));
    Assert.That(Names(await Ok(adapter.Load())), Is.EqualTo(new[] { "1:one", "2:two" }));
  }

  [TestCaseSource(nameof(Saves))]
  public async Task ABulkSave_Promoted_IsCommitted(
    Func<TestDbContext, IEnumerable<TestEntity>, CancellationToken, Task> save
  )
  {
    var adapter = Adapter(save);

    var staged = await Ok(adapter.Stage(Incoming));
    var read = Names(await Ok(staged.Load())).ToList();
    await Ok(staged.Promote());

    Assert.That(Names(await Ok(adapter.Load())), Is.EqualTo(read));
  }
}
