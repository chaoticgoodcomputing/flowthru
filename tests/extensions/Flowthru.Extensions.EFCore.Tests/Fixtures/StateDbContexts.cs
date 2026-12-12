using Flowthru.Data.Storage.EFCore;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace Flowthru.Extensions.EFCore.Tests.Fixtures;

/// <summary>A context that maps Flowthru's state table and has no migrations.</summary>
public sealed class StateDbContext(DbContextOptions<StateDbContext> options) : DbContext(options)
{
  public DbSet<TestEntity> Items => Set<TestEntity>();

  protected override void OnModelCreating(ModelBuilder modelBuilder)
  {
    modelBuilder.Entity<TestEntity>().HasKey(e => e.Id);
    modelBuilder.AddFlowthruState();
  }
}

/// <summary>A context that doesn't map Flowthru's state table.</summary>
public sealed class StatelessDbContext(DbContextOptions<StatelessDbContext> options)
  : DbContext(options)
{
  public DbSet<TestEntity> Items => Set<TestEntity>();

  protected override void OnModelCreating(ModelBuilder modelBuilder) =>
    modelBuilder.Entity<TestEntity>().HasKey(e => e.Id);
}

/// <summary>A context whose migrations create Flowthru's state table.</summary>
public sealed class MigratedStateDbContext(DbContextOptions<MigratedStateDbContext> options)
  : DbContext(options)
{
  protected override void OnModelCreating(ModelBuilder modelBuilder) =>
    modelBuilder.AddFlowthruState();
}

/// <summary>The latest snapshot of <see cref="MigratedStateDbContext"/>'s migrations: it maps the state table.</summary>
[DbContext(typeof(MigratedStateDbContext))]
public sealed class MigratedStateDbContextModelSnapshot : ModelSnapshot
{
  protected override void BuildModel(ModelBuilder modelBuilder) =>
    modelBuilder.Entity(
      typeof(FlowthruStateDocument).FullName!,
      b =>
      {
        b.Property<string>("Key").HasMaxLength(FlowthruStateDocument.MaxKeyLength);
        b.Property<string>("Content").IsRequired();
        b.Property<string>("Version").IsRequired().HasMaxLength(32).IsConcurrencyToken();
        b.HasKey("Key");
        b.ToTable(FlowthruStateModelBuilderExtensions.DefaultTable);
      }
    );
}

/// <summary>
/// A context that maps Flowthru's state table, but whose migrations were
/// written before it did.
/// </summary>
public sealed class UnmigratedStateDbContext(DbContextOptions<UnmigratedStateDbContext> options)
  : DbContext(options)
{
  public DbSet<TestEntity> Items => Set<TestEntity>();

  protected override void OnModelCreating(ModelBuilder modelBuilder)
  {
    modelBuilder.Entity<TestEntity>().HasKey(e => e.Id);
    modelBuilder.AddFlowthruState();
  }
}

/// <summary>The latest snapshot of <see cref="UnmigratedStateDbContext"/>'s migrations: no state table.</summary>
[DbContext(typeof(UnmigratedStateDbContext))]
public sealed class UnmigratedStateDbContextModelSnapshot : ModelSnapshot
{
  protected override void BuildModel(ModelBuilder modelBuilder) =>
    modelBuilder.Entity(
      typeof(TestEntity).FullName!,
      b =>
      {
        b.Property<int>("Id");
        b.HasKey("Id");
        b.ToTable("Items");
      }
    );
}

/// <summary>A factory over fixed options.</summary>
public sealed class OptionsFactory<TContext>(
  DbContextOptions<TContext> options,
  Func<DbContextOptions<TContext>, TContext> create
) : IDbContextFactory<TContext>
  where TContext : DbContext
{
  public TContext CreateDbContext() => create(options);
}

/// <summary>A unique SQLite database file per test, removed afterwards.</summary>
public sealed class SqliteFile : IDisposable
{
  public string Path { get; } =
    System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"flowthru-state-{Guid.NewGuid():N}.db");

  public string ConnectionString => $"Data Source={Path}";

  public IDbContextFactory<TContext> Factory<TContext>(
    Func<DbContextOptions<TContext>, TContext> create
  )
    where TContext : DbContext =>
    new OptionsFactory<TContext>(
      new DbContextOptionsBuilder<TContext>().UseSqlite(ConnectionString).Options,
      create
    );

  public long Count(string sql)
  {
    using var connection = new SqliteConnection(ConnectionString);
    connection.Open();
    using var command = connection.CreateCommand();
    command.CommandText = sql;
    return (long)command.ExecuteScalar()!;
  }

  public void Dispose()
  {
    SqliteConnection.ClearAllPools();
    try
    {
      File.Delete(Path);
    }
    catch (IOException) { }
  }
}
