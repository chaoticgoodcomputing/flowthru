using System.Runtime.CompilerServices;
using Flowthru.Data.Catalog;
using Flowthru.Data.Storage.EFCore;
using Flowthru.Extensions.EFCore.Tests.Fixtures;
using Flowthru.Prelude;
using Flowthru.Validation.Runtime;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Flowthru.Extensions.EFCore.Tests;

/// <summary>
/// <see cref="BulkSink.Insert{T, TContext}(IDbContextFactory{TContext}, BulkSaveOptions?)"/>:
/// the streaming bulk-insert sink writes one bulk copy per batch inside one
/// transaction, commits when the stream ends, and rolls the whole write back
/// when it fails partway.
/// </summary>
[TestFixture]
[Category("EFCore")]
public class EFCoreBulkSinkTests
{
  private IDbContextFactory<TestDbContext> _factory = null!;
  private string _dbPath = null!;

  private static readonly BulkSaveOptions TwoAtATime = new() { BatchSize = 2, KeepIdentity = true };

  [SetUp]
  public void SetUp() => (_factory, _dbPath) = TestDbContextFactoryBuilder.Build();

  [TearDown]
  public void TearDown()
  {
    SqliteConnection.ClearAllPools();
    File.Delete(_dbPath);
  }

  [Test]
  public void BatchSize_ComesFromTheOptions() =>
    Assert.That(
      BulkSink
        .Insert<TestEntity, TestDbContext>(_factory, new BulkSaveOptions { BatchSize = 500 })
        .BatchSize,
      Is.EqualTo(500)
    );

  [Test]
  public void BatchSize_DefaultsTo2000() =>
    Assert.That(BulkSink.Insert<TestEntity, TestDbContext>(_factory).BatchSize, Is.EqualTo(2000));

  [Test]
  public async Task Into_WritesEveryRow_OnSuccess()
  {
    var sink = BulkSink.Insert<TestEntity, TestDbContext>(_factory, TwoAtATime);

    var result = await FlowSource.FromEnumerable(Rows(1, 5)).Compile().Into(sink).Run();

    Assert.That(result, Is.InstanceOf<EffResult<FlowUnit>.Success>());
    Assert.That((await ReadAllAsync()).Select(e => e.Id), Is.EquivalentTo(new[] { 1, 2, 3, 4, 5 }));
  }

  [Test]
  public async Task Into_WritesOneBulkCopyPerBatch()
  {
    // Five rows two at a time are three writes: [2, 2, 1].
    var sink =
      (EFCoreBulkSink<TestEntity, TestDbContext>)
        BulkSink.Insert<TestEntity, TestDbContext>(_factory, TwoAtATime);

    var result = await FlowSource.FromEnumerable(Rows(1, 5)).Compile().Into(sink).Run();

    Assert.That(result, Is.InstanceOf<EffResult<FlowUnit>.Success>());
    Assert.That(sink.BatchesWritten, Is.EqualTo(3));
  }

  [Test]
  public async Task Into_AnEmptyStream_WritesNothing()
  {
    var sink = BulkSink.Insert<TestEntity, TestDbContext>(_factory);

    var result = await FlowSource
      .FromEnumerable(Array.Empty<TestEntity>())
      .Compile()
      .Into(sink)
      .Run();

    Assert.That(result, Is.InstanceOf<EffResult<FlowUnit>.Success>());
    Assert.That(await ReadAllAsync(), Is.Empty);
  }

  [Test]
  public async Task Into_AFailureMidStream_RollsBackTheWholeWrite()
  {
    var sink =
      (EFCoreBulkSink<TestEntity, TestDbContext>)
        BulkSink.Insert<TestEntity, TestDbContext>(_factory, TwoAtATime);

    var result = await FlowSource
      .Lift<TestEntity>(ct => FailAfter(3, ct))
      .Compile()
      .Into(sink)
      .Run();

    Assert.That(result, Is.InstanceOf<EffResult<FlowUnit>.Failure>());
    Assert.That(
      ((EffResult<FlowUnit>.Failure)result).Error,
      Is.InstanceOf<RuntimeError.External>()
    );
    // A batch reached the transaction before the failure, so the empty table
    // is a real rollback.
    Assert.That(sink.BatchesWritten, Is.EqualTo(1));
    Assert.That(await ReadAllAsync(), Is.Empty);
  }

  [Test]
  public async Task Into_AFailedRunAfterACommittedOne_LeavesTheCommittedRows()
  {
    await FlowSource
      .FromEnumerable(Rows(1, 3))
      .Compile()
      .Into(BulkSink.Insert<TestEntity, TestDbContext>(_factory, TwoAtATime))
      .Run();

    var result = await FlowSource
      .Lift<TestEntity>(ct => FailAfter(4, ct, startId: 100))
      .Compile()
      .Into(BulkSink.Insert<TestEntity, TestDbContext>(_factory, TwoAtATime))
      .Run();

    Assert.That(result, Is.InstanceOf<EffResult<FlowUnit>.Failure>());
    Assert.That((await ReadAllAsync()).Select(e => e.Id), Is.EquivalentTo(new[] { 1, 2, 3 }));
  }

  [Test]
  public void Insert_OnANonRelationalProvider_ThrowsWhenTheFlowIsBuilt()
  {
    var options = new DbContextOptionsBuilder<TestDbContext>()
      .UseInMemoryDatabase($"bulk-sink-{Guid.NewGuid():N}")
      .Options;

    Assert.That(
      () => BulkSink.Insert<TestEntity, TestDbContext>(() => new TestDbContext(options)),
      Throws.InvalidOperationException.With.Message.StartsWith("FTEF3001")
    );
  }

  private static IEnumerable<TestEntity> Rows(int startId, int count) =>
    Enumerable
      .Range(startId, count)
      .Select(i => new TestEntity
      {
        Id = i,
        Name = $"row-{i}",
        Value = i,
      });

  private static async IAsyncEnumerable<TestEntity> FailAfter(
    int emit,
    [EnumeratorCancellation] CancellationToken ct,
    int startId = 1
  )
  {
    await Task.CompletedTask.ConfigureAwait(false);
    foreach (var row in Rows(startId, emit))
    {
      ct.ThrowIfCancellationRequested();
      yield return row;
    }
    throw new InvalidOperationException("boom");
  }

  private async Task<List<TestEntity>> ReadAllAsync()
  {
    await using var db = _factory.CreateDbContext();
    return await db.Items.AsNoTracking().ToListAsync();
  }
}
