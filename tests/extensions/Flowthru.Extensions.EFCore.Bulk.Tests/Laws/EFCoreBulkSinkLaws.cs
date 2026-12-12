using Flowthru.Prelude;
using Flowthru.Tests.Kits;
using Flowthru.Tests.Kits.Prelude;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Flowthru.Extensions.EFCore.Bulk.Tests.Laws;

/// <summary>
/// Runs <see cref="IFlowSinkLaws{T}"/> against
/// <see cref="EFCoreBulkSink{T, TContext}"/> over a shared in-memory SQLite
/// database, three rows a batch.
/// </summary>
[LawsSubject(typeof(EFCoreBulkSink<,>))]
[TestFixture]
public class EFCoreBulkSinkLaws : IFlowSinkLaws<TestEntity>
{
  private SqliteConnection _connection = null!;
  private TestDbContextFactory _factory = null!;

  [SetUp]
  public void OpenDatabase()
  {
    _connection = new SqliteConnection("DataSource=:memory:");
    _connection.Open();
    _factory = new TestDbContextFactory(
      new DbContextOptionsBuilder<TestDbContext>().UseSqlite(_connection).Options
    );
    using var db = _factory.CreateDbContext();
    db.Database.EnsureCreated();
  }

  [TearDown]
  public void CloseDatabase() => _connection.Dispose();

  protected override IFlowSink<TestEntity> CreateSink() =>
    BulkSink.Insert<TestEntity, TestDbContext>(_factory, new BulkSaveOptions { BatchSize = 3 });

  protected override IReadOnlyList<TestEntity> SampleRows =>
    [.. Enumerable.Range(1, 7).Select(i => new TestEntity { Id = i, Name = $"row-{i}" })];

  protected override async Task<IReadOnlyList<TestEntity>> ReadPublishedAsync()
  {
    await using var db = _factory.CreateDbContext();
    return await db.TestEntities.AsNoTracking().ToListAsync();
  }

  protected override object? KeyOf(TestEntity row) => (row.Id, row.Name);
}
