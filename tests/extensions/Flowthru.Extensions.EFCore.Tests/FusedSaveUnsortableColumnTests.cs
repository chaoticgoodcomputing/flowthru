using Flowthru.Data.Storage.EFCore;
using Flowthru.Prelude;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Flowthru.Extensions.EFCore.Tests;

/// <summary>Source rows with columns SQLite can't sort or compare.</summary>
public sealed class UnsortableSource
{
  public int Id { get; set; }
  public DateTimeOffset When { get; set; }
  public TimeSpan Span { get; set; }
  public ulong Big { get; set; }
}

/// <summary>Destination rows of the same shape.</summary>
public sealed class UnsortableTarget
{
  public int Id { get; set; }
  public DateTimeOffset When { get; set; }
  public TimeSpan Span { get; set; }
  public ulong Big { get; set; }
}

/// <summary>One SQLite database holding both tables.</summary>
public sealed class UnsortableDbContext(DbContextOptions<UnsortableDbContext> options)
  : DbContext(options)
{
  protected override void OnModelCreating(ModelBuilder modelBuilder)
  {
    modelBuilder.Entity<UnsortableSource>().Property(r => r.Id).ValueGeneratedNever();
    modelBuilder.Entity<UnsortableTarget>().Property(r => r.Id).ValueGeneratedNever();
  }
}

/// <summary>
/// <see cref="EFCoreQueryStorageAdapter{T}"/>'s fused save into a table
/// whose columns SQLite can't <c>ORDER BY</c> (<c>DateTimeOffset</c>,
/// <c>TimeSpan</c>, <c>ulong</c>): checking the projection for client
/// evaluation mustn't depend on whether a column can be sorted.
/// </summary>
[TestFixture]
[Category("EFCore")]
[Category("Query")]
public class FusedSaveUnsortableColumnTests
{
  private string _dbPath = null!;
  private IDbContextFactory<UnsortableDbContext> _factory = null!;
  private readonly SaveChangesCounter _saveChanges = new();

  [SetUp]
  public void SetUp()
  {
    _dbPath = Path.Combine(Path.GetTempPath(), $"flowthru-efcore-unsortable-{Guid.NewGuid():N}.db");
    var options = new DbContextOptionsBuilder<UnsortableDbContext>()
      .UseSqlite($"Data Source={_dbPath}")
      .AddInterceptors(_saveChanges)
      .Options;
    _factory = new Factory(options);
    using var ctx = _factory.CreateDbContext();
    ctx.Database.EnsureCreated();
  }

  [TearDown]
  public void TearDown()
  {
    Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
    if (File.Exists(_dbPath))
    {
      try
      {
        File.Delete(_dbPath);
      }
      catch
      { /* best effort */
      }
    }
  }

  [Test]
  public async Task Save_IntoDateTimeOffsetTimeSpanAndULongColumns_TakesTheFusedPath()
  {
    var when = new DateTimeOffset(2026, 11, 30, 12, 0, 0, TimeSpan.FromHours(-5));
    await using (var seed = _factory.CreateDbContext())
    {
      seed.Set<UnsortableSource>()
        .Add(
          new UnsortableSource
          {
            Id = 1,
            When = when,
            Span = TimeSpan.FromMinutes(90),
            Big = ulong.MaxValue,
          }
        );
      await seed.SaveChangesAsync();
    }
    var source = new EFCoreQueryStorageAdapter<UnsortableSource>(
      () => _factory.CreateDbContext(),
      allowEmptyData: true,
      scope: DbScope.Inferred(_factory)
    );
    var target = new EFCoreQueryStorageAdapter<UnsortableTarget>(
      () => _factory.CreateDbContext(),
      allowEmptyData: true,
      scope: DbScope.Inferred(_factory)
    );
    var loaded =
      (DbQuery<UnsortableSource>)
        ((EffResult<IEnumerable<UnsortableSource>>.Success)await source.Load().Run()).Value;
    var projected = loaded.Project(ctx =>
      ctx.Set<UnsortableSource>()
        .Select(s => new UnsortableTarget
        {
          Id = s.Id,
          When = s.When,
          Span = s.Span,
          Big = s.Big,
        })
    );
    var before = _saveChanges.Count;

    var saved = await target.Save(projected).Run();

    Assert.That(saved, Is.InstanceOf<EffResult<FlowUnit>.Success>(), () => saved.ToString());
    Assert.That(_saveChanges.Count, Is.EqualTo(before), "The save takes the fused path.");
    await using var check = _factory.CreateDbContext();
    var row = await check.Set<UnsortableTarget>().AsNoTracking().SingleAsync();
    Assert.That(
      (row.When, row.Span, row.Big),
      Is.EqualTo((when, TimeSpan.FromMinutes(90), ulong.MaxValue))
    );
  }

  private sealed class Factory(DbContextOptions<UnsortableDbContext> options)
    : IDbContextFactory<UnsortableDbContext>
  {
    public UnsortableDbContext CreateDbContext() => new(options);
  }

  private sealed class SaveChangesCounter : SaveChangesInterceptor
  {
    private int _count;

    public int Count => _count;

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
      DbContextEventData eventData,
      InterceptionResult<int> result,
      CancellationToken cancellationToken = default
    )
    {
      Interlocked.Increment(ref _count);
      return base.SavingChangesAsync(eventData, result, cancellationToken);
    }
  }
}
