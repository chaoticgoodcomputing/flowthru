using Flowthru.Data.Storage.EFCore;
using Flowthru.Extensions.EFCore.Npgsql.Tests.Fixtures;
using Flowthru.Prelude;
using Flowthru.Tests.Kits.Prelude;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;
using Testcontainers.PostgreSql;

namespace Flowthru.Extensions.EFCore.Npgsql.Tests;

/// <summary>Source rows of the fused-save tests.</summary>
public sealed class FusedSource
{
  public int Id { get; set; }
  public string Name { get; set; } = "";
  public string Label { get; set; } = "";
}

/// <summary>
/// Destination rows. EF Core orders the properties key first, then by name
/// (<c>Id</c>, <c>Alpha</c>, <c>Zeta</c>), which isn't the order a step's
/// projection lists them in.
/// </summary>
public sealed class FusedTarget
{
  public int Id { get; set; }
  public string Zeta { get; set; } = "";
  public string Alpha { get; set; } = "";
}

/// <summary>One database, two tables.</summary>
public sealed class FusedDbContext(DbContextOptions<FusedDbContext> options) : DbContext(options)
{
  protected override void OnModelCreating(ModelBuilder modelBuilder)
  {
    modelBuilder.Entity<FusedSource>(e =>
    {
      e.ToTable("fused_source");
      e.HasKey(r => r.Id);
      e.Property(r => r.Id).ValueGeneratedNever();
    });
    modelBuilder.Entity<FusedTarget>(e =>
    {
      e.ToTable("fused_target");
      e.HasKey(r => r.Id);
      e.Property(r => r.Id).ValueGeneratedNever();
    });
  }
}

/// <summary>
/// <see cref="EFCoreQueryStorageAdapter{T}"/>'s fused
/// <c>DELETE</c> + <c>INSERT … SELECT</c> save against a real PostgreSQL
/// server: the INSERT's column list follows the query's projection, and a
/// query that reads the destination table (here through raw SQL the
/// adapter can't see into) falls back to the materialised save. Gated like
/// <see cref="NpgsqlRawCopyTransferTests"/>: point
/// <c>FLOWTHRU_PG_TEST_CONNSTRING</c> at a server, or have Docker.
/// </summary>
[TestFixture]
[Category("RequiresDocker")]
public class FusedSaveTests
{
  private PostgreSqlContainer? _container;
  private string _adminConnectionString = null!;

  [OneTimeSetUp]
  public async Task StartContainer()
  {
    var external = Environment.GetEnvironmentVariable(
      NpgsqlRawCopyTransferTests.ExternalServerVariable
    );
    if (!string.IsNullOrWhiteSpace(external))
    {
      _adminConnectionString = external;
      return;
    }

    Assume.That(
      TestCapabilities.Docker.IsAvailable(),
      $"[{TestCapabilities.Docker.Name}] {TestCapabilities.Docker.MissingMessage} "
        + $"(or point {NpgsqlRawCopyTransferTests.ExternalServerVariable} at an existing PostgreSQL server)"
    );
    _container = new PostgreSqlBuilder().WithImage("postgres:16-alpine").Build();
    await _container.StartAsync();
    _adminConnectionString = _container.GetConnectionString();
  }

  [OneTimeTearDown]
  public async Task StopContainer()
  {
    if (_container is not null)
      await _container.DisposeAsync();
  }

  [Test]
  public async Task Projection_InADifferentOrderThanTheModel_LandsInTheRightColumns()
  {
    var factory = await CreateDatabaseAsync();
    await using (var seed = factory.CreateDbContext())
    {
      seed.Set<FusedSource>()
        .AddRange(
          new FusedSource
          {
            Id = 1,
            Name = "name-1",
            Label = "label-1",
          },
          new FusedSource
          {
            Id = 2,
            Name = "name-2",
            Label = "label-2",
          }
        );
      seed.Set<FusedTarget>()
        .Add(
          new FusedTarget
          {
            Id = 99,
            Zeta = "stale",
            Alpha = "stale",
          }
        );
      await seed.SaveChangesAsync();
    }
    var projected = (await LoadAsync<FusedSource>(factory)).Project(ctx =>
      ctx.Set<FusedSource>()
        .Select(s => new FusedTarget
        {
          Id = s.Id,
          Zeta = s.Name,
          Alpha = s.Label,
        })
    );

    var materialised = await SaveAsync(factory, projected);

    Assert.That(materialised, Is.False, "The projection takes the fused INSERT … SELECT.");
    await using var check = factory.CreateDbContext();
    var rows = await check.Set<FusedTarget>().OrderBy(r => r.Id).AsNoTracking().ToListAsync();
    Assert.That(rows.Select(r => r.Id), Is.EqualTo(new[] { 1, 2 }));
    Assert.That(rows.Select(r => r.Zeta), Is.EqualTo(new[] { "name-1", "name-2" }));
    Assert.That(rows.Select(r => r.Alpha), Is.EqualTo(new[] { "label-1", "label-2" }));
  }

  [Test]
  public async Task TwoPropertiesFromOneColumn_FallBackToTheMaterialisedSave()
  {
    // EF Core selects s."Name" once for both, so a fused INSERT would get
    // fewer values than columns.
    var factory = await CreateDatabaseAsync();
    await using (var seed = factory.CreateDbContext())
    {
      seed.Set<FusedSource>()
        .Add(
          new FusedSource
          {
            Id = 1,
            Name = "name-1",
            Label = "label-1",
          }
        );
      await seed.SaveChangesAsync();
    }
    var projected = (await LoadAsync<FusedSource>(factory)).Project(ctx =>
      ctx.Set<FusedSource>()
        .Select(s => new FusedTarget
        {
          Id = s.Id,
          Zeta = s.Name,
          Alpha = s.Name,
        })
    );

    var materialised = await SaveAsync(factory, projected);

    Assert.That(materialised, Is.True);
    await using var check = factory.CreateDbContext();
    var row = await check.Set<FusedTarget>().AsNoTracking().SingleAsync();
    Assert.That((row.Zeta, row.Alpha), Is.EqualTo(("name-1", "name-1")));
  }

  [Test]
  public async Task ClientComputedProperty_WithAMatchingColumnCount_FallsBackToTheMaterialisedSave()
  {
    // EF Core selects s."Label" raw and runs Shout on the client, so the
    // SELECT still has three columns; a fused INSERT would write the raw
    // label where the shouted one belongs.
    var factory = await CreateDatabaseAsync();
    await using (var seed = factory.CreateDbContext())
    {
      seed.Set<FusedSource>()
        .Add(
          new FusedSource
          {
            Id = 1,
            Name = "name-1",
            Label = "label-1",
          }
        );
      await seed.SaveChangesAsync();
    }
    var projected = (await LoadAsync<FusedSource>(factory)).Project(ctx =>
      ctx.Set<FusedSource>()
        .Select(s => new FusedTarget
        {
          Id = s.Id,
          Zeta = Shout(s.Label),
          Alpha = s.Name,
        })
    );

    var materialised = await SaveAsync(factory, projected);

    Assert.That(materialised, Is.True);
    await using var check = factory.CreateDbContext();
    var row = await check.Set<FusedTarget>().AsNoTracking().SingleAsync();
    Assert.That((row.Zeta, row.Alpha), Is.EqualTo(("LABEL-1", "name-1")));
  }

  [Test]
  public async Task ClientComputedValueTypeProperty_FallsBackToTheMaterialisedSave()
  {
    // The value-type branch of the client-evaluation probe: EF Core selects
    // s."Id" raw and runs Twice on the client, so a fused INSERT would write
    // the raw id where the doubled one belongs.
    var factory = await CreateDatabaseAsync();
    await using (var seed = factory.CreateDbContext())
    {
      seed.Set<FusedSource>()
        .Add(
          new FusedSource
          {
            Id = 1,
            Name = "name-1",
            Label = "label-1",
          }
        );
      await seed.SaveChangesAsync();
    }
    var projected = (await LoadAsync<FusedSource>(factory)).Project(ctx =>
      ctx.Set<FusedSource>()
        .Select(s => new FusedTarget
        {
          Id = Twice(s.Id),
          Zeta = s.Label,
          Alpha = s.Name,
        })
    );

    var materialised = await SaveAsync(factory, projected);

    Assert.That(materialised, Is.True);
    await using var check = factory.CreateDbContext();
    var row = await check.Set<FusedTarget>().AsNoTracking().SingleAsync();
    Assert.That(row.Id, Is.EqualTo(2));
  }

  [Test]
  public async Task InsideTheCallersOpenTransaction_TakesTheFusedPathInThatTransaction()
  {
    var factory = await CreateDatabaseAsync();
    await using (var seed = factory.CreateDbContext())
    {
      seed.Set<FusedSource>()
        .Add(
          new FusedSource
          {
            Id = 1,
            Name = "name-1",
            Label = "label-1",
          }
        );
      seed.Set<FusedTarget>()
        .Add(
          new FusedTarget
          {
            Id = 99,
            Zeta = "stale",
            Alpha = "stale",
          }
        );
      await seed.SaveChangesAsync();
    }
    await using var shared = factory.CreateDbContext();
    var source = new EFCoreQueryStorageAdapter<FusedSource>(shared, allowEmptyData: true);
    var target = new EFCoreQueryStorageAdapter<FusedTarget>(shared, allowEmptyData: true);
    var loaded =
      (DbQuery<FusedSource>)
        ((EffResult<IEnumerable<FusedSource>>.Success)await source.Load().Run()).Value;
    var projected = loaded.Project(ctx =>
      ctx.Set<FusedSource>()
        .Select(s => new FusedTarget
        {
          Id = s.Id,
          Zeta = s.Name,
          Alpha = s.Label,
        })
    );
    await using var tx = await shared.Database.BeginTransactionAsync();
    var before = _saveChanges.Count;

    var saved = await target.Save(projected).Run();

    Assert.That(saved, Is.InstanceOf<EffResult<FlowUnit>.Success>(), () => saved.ToString());
    Assert.That(_saveChanges.Count, Is.EqualTo(before), "The save takes the fused path.");
    Assert.That(
      shared.Database.CurrentTransaction,
      Is.SameAs(tx),
      "The caller's transaction stays open."
    );
    await tx.RollbackAsync();
    await using var check = factory.CreateDbContext();
    var rows = await check.Set<FusedTarget>().AsNoTracking().ToListAsync();
    Assert.That(
      rows.Select(r => r.Id),
      Is.EqualTo(new[] { 99 }),
      "Rolling back the caller's transaction undoes the save."
    );
  }

  [Test]
  public async Task FailingInsideTheCallersOpenTransaction_RollsBackToTheSavepoint_AndKeepsTheCallersWork()
  {
    var factory = await CreateDatabaseAsync();
    await using (var seed = factory.CreateDbContext())
    {
      seed.Set<FusedSource>()
        .AddRange(
          new FusedSource
          {
            Id = 1,
            Name = "name-1",
            Label = "label-1",
          },
          new FusedSource
          {
            Id = 2,
            Name = "name-2",
            Label = "label-2",
          }
        );
      seed.Set<FusedTarget>()
        .Add(
          new FusedTarget
          {
            Id = 99,
            Zeta = "stale",
            Alpha = "stale",
          }
        );
      await seed.SaveChangesAsync();
    }
    await using var shared = factory.CreateDbContext();
    var source = new EFCoreQueryStorageAdapter<FusedSource>(shared, allowEmptyData: true);
    var target = new EFCoreQueryStorageAdapter<FusedTarget>(shared, allowEmptyData: true);
    var loaded =
      (DbQuery<FusedSource>)
        ((EffResult<IEnumerable<FusedSource>>.Success)await source.Load().Run()).Value;
    // Every source row maps to Id 0, so the INSERT violates the key after
    // the DELETE has run.
    var projected = loaded.Project(ctx =>
      ctx.Set<FusedSource>()
        .Select(s => new FusedTarget
        {
          Id = s.Id / 10,
          Zeta = s.Name,
          Alpha = s.Label,
        })
    );
    await using var tx = await shared.Database.BeginTransactionAsync();
    shared
      .Set<FusedSource>()
      .Add(
        new FusedSource
        {
          Id = 3,
          Name = "callers-work",
          Label = "callers-work",
        }
      );
    await shared.SaveChangesAsync();

    var saved = await target.Save(projected).Run();

    Assert.That(saved, Is.InstanceOf<EffResult<FlowUnit>.Failure>());
    // Without the rollback to the savepoint PostgreSQL would reject every
    // later command in the transaction.
    var targetIds = await shared.Set<FusedTarget>().AsNoTracking().Select(r => r.Id).ToListAsync();
    Assert.That(targetIds, Is.EqualTo(new[] { 99 }), "The save's DELETE is rolled back.");
    await tx.CommitAsync();
    await using var check = factory.CreateDbContext();
    Assert.That(
      await check.Set<FusedSource>().AnyAsync(s => s.Name == "callers-work"),
      Is.True,
      "The caller's earlier work in the transaction survives."
    );
  }

  private static string Shout(string value) => value.ToUpperInvariant();

  private static int Twice(int value) => value * 2;

  [Test]
  public async Task RawSqlThatReadsTheDestination_FallsBackToTheMaterialisedSave()
  {
    var factory = await CreateDatabaseAsync();
    await using (var seed = factory.CreateDbContext())
    {
      seed.Set<FusedTarget>()
        .AddRange(
          new FusedTarget
          {
            Id = 1,
            Zeta = "z1",
            Alpha = "a1",
          },
          new FusedTarget
          {
            Id = 2,
            Zeta = "z2",
            Alpha = "a2",
          }
        );
      await seed.SaveChangesAsync();
    }
    // Upper case: PostgreSQL folds it to fused_target, but the SQL text never
    // contains the table name as EF Core writes it.
    var selfRead = (await LoadAsync<FusedTarget>(factory)).Project(ctx =>
      ctx.Set<FusedTarget>().FromSqlRaw("SELECT * FROM FUSED_TARGET WHERE \"Id\" > 0")
    );

    var materialised = await SaveAsync(factory, selfRead);

    Assert.That(materialised, Is.True);
    await using var check = factory.CreateDbContext();
    Assert.That(
      await check.Set<FusedTarget>().CountAsync(),
      Is.EqualTo(2),
      "A fused DELETE before the INSERT … SELECT would leave the table empty."
    );
  }

  private static async Task<DbQuery<T>> LoadAsync<T>(IDbContextFactory<FusedDbContext> factory)
    where T : class
  {
    var adapter = new EFCoreQueryStorageAdapter<T>(
      () => factory.CreateDbContext(),
      allowEmptyData: true,
      scope: DbScope.Inferred(factory)
    );
    var loaded = await adapter.Load().Run();
    return (DbQuery<T>)((EffResult<IEnumerable<T>>.Success)loaded).Value;
  }

  /// <summary>
  /// Save <paramref name="query"/> into the target table; <c>true</c> when
  /// the save took the materialised path (it calls <c>SaveChanges</c>, the
  /// fused path doesn't).
  /// </summary>
  private async Task<bool> SaveAsync(
    IDbContextFactory<FusedDbContext> factory,
    DbQuery<FusedTarget> query
  )
  {
    var target = new EFCoreQueryStorageAdapter<FusedTarget>(
      () => factory.CreateDbContext(),
      allowEmptyData: true,
      scope: DbScope.Inferred(factory)
    );
    var before = _saveChanges.Count;
    var saved = await target.Save(query).Run();
    Assert.That(saved, Is.InstanceOf<EffResult<FlowUnit>.Success>(), () => saved.ToString());
    return _saveChanges.Count > before;
  }

  private async Task<IDbContextFactory<FusedDbContext>> CreateDatabaseAsync()
  {
    var dbName = $"fused_{Guid.NewGuid():N}";
    await using (var admin = new NpgsqlConnection(_adminConnectionString))
    {
      await admin.OpenAsync();
      await using var create = new NpgsqlCommand($"CREATE DATABASE \"{dbName}\"", admin);
      await create.ExecuteNonQueryAsync();
    }
    var connectionString = new NpgsqlConnectionStringBuilder(_adminConnectionString)
    {
      Database = dbName,
    }.ConnectionString;
    var factory = new Factory<FusedDbContext>(
      new DbContextOptionsBuilder<FusedDbContext>()
        .UseNpgsql(connectionString)
        .AddInterceptors(_saveChanges)
        .Options,
      options => new FusedDbContext(options)
    );
    await using (var context = factory.CreateDbContext())
    {
      await context.Database.EnsureCreatedAsync();
    }
    return factory;
  }

  private readonly SaveChangesCounter _saveChanges = new();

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
