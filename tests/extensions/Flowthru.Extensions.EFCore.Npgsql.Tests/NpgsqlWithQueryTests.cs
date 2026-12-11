using Flowthru.Data.Catalog;
using Flowthru.Data.Storage;
using Flowthru.Data.Storage.EFCore.Npgsql;
using Flowthru.Extensions.EFCore.Npgsql.Tests.Fixtures;
using Flowthru.Flow;
using Flowthru.Hosting;
using Flowthru.Prelude;
using Flowthru.Tests.Kits.Prelude;
using Flowthru.Validation.PreFlight;
using Flowthru.Validation.Runtime;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Testcontainers.PostgreSql;

namespace Flowthru.Extensions.EFCore.Npgsql.Tests;

/// <summary>
/// A PostgreSQL table item whose <c>WithQuery</c> filters reads a subset of
/// the table, so a raw <c>COPY</c> of the whole table would carry rows the
/// item doesn't show. Its export declines, and a bulk transfer from it runs
/// on the streaming rung (or fails under <c>RequireNative</c>). As a target
/// it is read-only, like every filtered EF Core item. Everything here is
/// zero-I/O: the connection string is never opened.
/// </summary>
[TestFixture]
public class NpgsqlWithQueryTests
{
  private const string OfflineConnectionString =
    "Host=localhost;Port=1;Database=flowthru_offline;Username=nobody;Password=nothing";

  private static IStorageAdapter<IEnumerable<TransferRecord>> Adapter(
    Func<IQueryable<TransferRecord>, IQueryable<TransferRecord>> query
  )
  {
    var services = new ServiceCollection()
      .AddDbContextFactory<TransferDbContext>(o => o.UseNpgsql(OfflineConnectionString))
      .BuildServiceProvider();
    return Item.Of<IEnumerable<TransferRecord>>("Records")
      .Bind(b => b.Using<TransferDbContext>().NpgsqlTable().WithQuery(query))
      .Binding!.CreateAdapter(new BindingContext(services: services));
  }

  [Test]
  public void AFilteringQuery_DeclinesBulkExport()
  {
    var adapter = (ISupportsBulkExport)Adapter(q => q.Where(r => r.Active));

    Assert.That(adapter.SupportsBulkExport, Is.False);
  }

  [Test]
  public void AnOrderingQuery_StillExports()
  {
    var adapter = (ISupportsBulkExport)Adapter(q => q.OrderBy(r => r.Id));

    Assert.That(adapter.SupportsBulkExport, Is.True);
  }

  [Test]
  public void AFilteringQuery_MakesTheBindingReadOnly_WhateverTheImportMode()
  {
    var binding = Item.Of<IEnumerable<TransferRecord>>("Records")
      .Bind(b =>
        b.Using<TransferDbContext>()
          .NpgsqlTable()
          .WithImportMode(NpgsqlBulkImportMode.Append)
          .WithQuery(q => q.Where(r => r.Active))
      )
      .Binding!;

    Assert.That(binding.Traits.ReadOnlyReason, Does.Contain("WithQuery"));
    Assert.That(binding.Traits.WriteMode, Is.EqualTo(WriteMode.Append));
  }

  [Test]
  public async Task AFilteredAdapter_RefusesEveryWayIn()
  {
    var adapter = Adapter(q => q.Where(r => r.Active));

    var import = await ((ISupportsBulkImport)adapter).OpenBulkImport().Run();
    var export = await ((ISupportsBulkExport)adapter).OpenBulkExport().Run();
    var sink = ((ISupportsStreamingSink<TransferRecord>)adapter).OpenStreamingSink();

    Assert.That(
      ((EffResult<BulkImportChannel>.Failure)import).Error.Message,
      Does.Contain("WithQuery")
    );
    Assert.That(((EffResult<Stream>.Failure)export).Error.Message, Does.Contain("WithQuery"));
    Assert.That(
      async () => await sink.OpenAsync(CancellationToken.None),
      Throws.InvalidOperationException.With.Message.Contain("WithQuery")
    );
  }

  [Test]
  public void AGlobalQueryFilter_DeclinesBulkExport_ButLeavesTheItemWritable()
  {
    var services = new ServiceCollection()
      .AddDbContextFactory<ActiveOnlyTransferDbContext>(o => o.UseNpgsql(OfflineConnectionString))
      .BuildServiceProvider();
    var binding = Item.Of<IEnumerable<TransferRecord>>("Records")
      .Bind(b => b.Using<ActiveOnlyTransferDbContext>().NpgsqlTable())
      .Binding!;
    var adapter = binding.CreateAdapter(new BindingContext(services: services));

    Assert.That(((ISupportsBulkExport)adapter).SupportsBulkExport, Is.False);
    Assert.That(binding.Traits.ReadOnlyReason, Is.Null);
    Assert.That(adapter.Traits.CanWrite, Is.True);
  }

  public sealed class TransferCatalog : CatalogAbstract
  {
    public IItem<IEnumerable<TransferRecord>> Staging =>
      Declare(
        Item.Of<IEnumerable<TransferRecord>>("Staging")
          .Bind(b => b.Using<TransferDbContext>().NpgsqlTable())
      );

    public IItem<IEnumerable<TransferRecord>> ActiveRecords =>
      Declare(
        Item.Of<IEnumerable<TransferRecord>>("ActiveRecords")
          .Bind(b =>
            b.Using<TransferDbContext>().NpgsqlTable().WithQuery(q => q.Where(r => r.Active))
          )
      );
  }

  [Test]
  public async Task ABulkTransferIntoAFilteredItem_FailsHermeticPreFlight()
  {
    var services = new ServiceCollection();
    services.AddDbContextFactory<TransferDbContext>(o => o.UseNpgsql(OfflineConnectionString));
    services.AddFlowthru(b =>
    {
      b.RegisterCatalog<TransferCatalog>();
      b.RegisterFlow<TransferCatalog>(
        "promote",
        c => FlowBuilder.CreateFlow("promote", p => p.AddBulkTransfer(c.Staging, c.ActiveRecords))
      );
    });
    await using var sp = services.BuildServiceProvider();

    var result = await sp.GetRequiredService<IFlowthruService>()
      .RunAsync("promote", new ExecutionOptions { ValidationDepth = ValidationDepth.Hermetic });

    var error = result
      .StepResults.OfType<StepResult.Failed>()
      .Select(f => ((RuntimeError.PreFlightFailed)f.Error).Cause)
      .OfType<PreFlightError.ReadOnlyItemWritten>()
      .Single();
    Assert.That(error.ItemId, Is.EqualTo("ActiveRecords"));
  }
}

/// <summary>
/// Postgres-backed transfers from and into a filtered PostgreSQL table item.
/// Gated like <see cref="NpgsqlRawCopyTransferTests"/>: point
/// <c>FLOWTHRU_PG_TEST_CONNSTRING</c> at a server, or have Docker.
/// </summary>
[TestFixture]
[Category("RequiresDocker")]
public class NpgsqlWithQueryTransferTests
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
  public async Task AFilteredSource_TransfersOnTheStreamingRung_OnlyTheRowsItShows()
  {
    var sourceOptions = await CreateDatabaseAsync();
    var targetOptions = await CreateDatabaseAsync();
    await SeedAsync(sourceOptions, NpgsqlRawCopyTransferTests.MakeRows(1, 10));
    var source = Pg("active_records", sourceOptions, q => q.Where(r => r.Active));
    var target = Pg("promoted", targetOptions);

    var decision = (
      (Validated<PreFlightError, BulkTransferDecision>.Valid)
        BulkTransferNegotiation.Negotiate(source, target)
    ).Value;
    var result = await FlowBuilder
      .CreateFlow("promote", p => p.AddBulkTransfer(source, target))
      .RunAsync();

    Assert.That(decision.Rung, Is.EqualTo(BulkTransferRung.Streaming));
    Assert.That(decision.Reason, Does.Contain("declines bulk export"));
    Assert.That(result.IsSuccess, Is.True, () => result.ToString());
    Assert.That(await IdsAsync(targetOptions), Is.EqualTo(new[] { 2, 4, 6, 8, 10 }));
  }

  [Test]
  public async Task AFilteredSource_FailsUnderRequireNative_AndLeavesTheTarget()
  {
    var sourceOptions = await CreateDatabaseAsync();
    var targetOptions = await CreateDatabaseAsync();
    await SeedAsync(sourceOptions, NpgsqlRawCopyTransferTests.MakeRows(1, 10));
    await SeedAsync(targetOptions, NpgsqlRawCopyTransferTests.MakeRows(100, 2));
    var source = Pg("active_records", sourceOptions, q => q.Where(r => r.Active));
    var target = Pg("promoted", targetOptions);

    var result = await FlowBuilder
      .CreateFlow(
        "promote",
        p => p.AddBulkTransfer(source, target, new BulkTransferOptions { RequireNative = true })
      )
      .RunAsync();

    Assert.That(result.IsSuccess, Is.False);
    Assert.That(await IdsAsync(targetOptions), Is.EqualTo(new[] { 100, 101 }));
  }

  [Test]
  public async Task AFilteredTarget_WithValidationOff_RefusesTheTransfer_AndKeepsItsRows()
  {
    var sourceOptions = await CreateDatabaseAsync();
    var targetOptions = await CreateDatabaseAsync();
    await SeedAsync(sourceOptions, NpgsqlRawCopyTransferTests.MakeRows(1, 10));
    await SeedAsync(targetOptions, NpgsqlRawCopyTransferTests.MakeRows(100, 2));
    var source = Pg("staging", sourceOptions);
    var target = Pg("active_records", targetOptions, q => q.Where(r => r.Active));

    var result = await FlowBuilder
      .CreateFlow("promote", p => p.AddBulkTransfer(source, target))
      .RunAsync(new ExecutionOptions { ValidationDepth = ValidationDepth.None });

    Assert.That(result.IsSuccess, Is.False);
    Assert.That(await IdsAsync(targetOptions), Is.EqualTo(new[] { 100, 101 }));
  }

  // ── A global query filter (HasQueryFilter) on the entity ──────────────

  [Test]
  public async Task AGloballyFilteredSource_TransfersOnTheStreamingRung_OnlyTheRowsItShows()
  {
    var sourceOptions = await CreateDatabaseAsync();
    var targetOptions = await CreateDatabaseAsync();
    await SeedAsync(sourceOptions, NpgsqlRawCopyTransferTests.MakeRows(1, 10));
    var source = ActiveOnly("active_records", sourceOptions);
    var target = Pg("promoted", targetOptions);

    var decision = (
      (Validated<PreFlightError, BulkTransferDecision>.Valid)
        BulkTransferNegotiation.Negotiate(source, target)
    ).Value;
    var result = await FlowBuilder
      .CreateFlow("promote", p => p.AddBulkTransfer(source, target))
      .RunAsync();

    Assert.That(decision.Rung, Is.EqualTo(BulkTransferRung.Streaming));
    Assert.That(decision.Reason, Does.Contain("declines bulk export"));
    Assert.That(result.IsSuccess, Is.True, () => result.ToString());
    Assert.That(await IdsAsync(targetOptions), Is.EqualTo(new[] { 2, 4, 6, 8, 10 }));
  }

  [Test]
  public async Task AReplaceIntoAGloballyFilteredTarget_OnTheNativeRung_KeepsTheRowsTheFilterHides()
  {
    var sourceOptions = await CreateDatabaseAsync();
    var targetOptions = await CreateDatabaseAsync();
    await SeedAsync(sourceOptions, NpgsqlRawCopyTransferTests.MakeRows(100, 4));
    await SeedAsync(targetOptions, NpgsqlRawCopyTransferTests.MakeRows(1, 4));
    var source = Pg("staging", sourceOptions);
    var target = ActiveOnly("active_records", targetOptions);

    var decision = (
      (Validated<PreFlightError, BulkTransferDecision>.Valid)
        BulkTransferNegotiation.Negotiate(source, target)
    ).Value;
    var result = await FlowBuilder
      .CreateFlow("promote", p => p.AddBulkTransfer(source, target))
      .RunAsync();

    Assert.That(decision.Rung, Is.EqualTo(BulkTransferRung.Native));
    Assert.That(result.IsSuccess, Is.True, () => result.ToString());
    Assert.That(
      await IdsAsync(targetOptions),
      Is.EqualTo(new[] { 1, 3, 100, 101, 102, 103 }),
      "Replace removes the rows the target shows (2, 4) and keeps the ones its filter hides."
    );
  }

  [Test]
  public async Task AReplaceIntoAGloballyFilteredTarget_OnTheStreamingRung_KeepsTheRowsTheFilterHides()
  {
    var sourceOptions = await CreateDatabaseAsync();
    var targetOptions = await CreateDatabaseAsync();
    await SeedAsync(sourceOptions, NpgsqlRawCopyTransferTests.MakeRows(100, 4));
    await SeedAsync(targetOptions, NpgsqlRawCopyTransferTests.MakeRows(1, 4));
    var source = ActiveOnly("active_staging", sourceOptions);
    var target = ActiveOnly("active_records", targetOptions);

    var result = await FlowBuilder
      .CreateFlow("promote", p => p.AddBulkTransfer(source, target))
      .RunAsync();

    Assert.That(result.IsSuccess, Is.True, () => result.ToString());
    Assert.That(await IdsAsync(targetOptions), Is.EqualTo(new[] { 1, 3, 100, 102 }));
  }

  [Test]
  public async Task SavingAGloballyFilteredItem_ReplacesOnlyTheRowsItShows()
  {
    var options = await CreateDatabaseAsync();
    await SeedAsync(options, NpgsqlRawCopyTransferTests.MakeRows(1, 4));
    var item = ActiveOnly("active_records", options);

    var saved = await item.Save(NpgsqlRawCopyTransferTests.MakeRows(10, 2)).Run();

    Assert.That(saved, Is.InstanceOf<EffResult<FlowUnit>.Success>());
    Assert.That(await IdsAsync(options), Is.EqualTo(new[] { 1, 3, 10, 11 }));
  }

  private static IItem<IEnumerable<TransferRecord>> ActiveOnly(
    string label,
    DbContextOptions<TransferDbContext> options
  )
  {
    var connectionString = options
      .Extensions.OfType<Microsoft.EntityFrameworkCore.Infrastructure.RelationalOptionsExtension>()
      .Single()
      .ConnectionString;
    var activeOnly = new DbContextOptionsBuilder<ActiveOnlyTransferDbContext>()
      .UseNpgsql(connectionString)
      .Options;
    return BoundNpgsqlItem.Of<TransferRecord, ActiveOnlyTransferDbContext>(
      label,
      () => new ActiveOnlyTransferDbContext(activeOnly)
    );
  }

  private static IItem<IEnumerable<TransferRecord>> Pg(
    string label,
    DbContextOptions<TransferDbContext> options,
    Func<IQueryable<TransferRecord>, IQueryable<TransferRecord>>? query = null
  ) =>
    BoundNpgsqlItem.Of<TransferRecord, TransferDbContext>(
      label,
      () => new TransferDbContext(options),
      t => query is null ? t : t.WithQuery(query)
    );

  private async Task<DbContextOptions<TransferDbContext>> CreateDatabaseAsync()
  {
    var dbName = $"withquery_{Guid.NewGuid():N}";
    await using (var admin = new NpgsqlConnection(_adminConnectionString))
    {
      await admin.OpenAsync();
      await using var create = new NpgsqlCommand($"CREATE DATABASE \"{dbName}\"", admin);
      await create.ExecuteNonQueryAsync();
    }
    var options = new DbContextOptionsBuilder<TransferDbContext>()
      .UseNpgsql(
        new NpgsqlConnectionStringBuilder(_adminConnectionString)
        {
          Database = dbName,
        }.ConnectionString
      )
      .Options;
    await using var context = new TransferDbContext(options);
    await context.Database.EnsureCreatedAsync();
    return options;
  }

  private static async Task SeedAsync(
    DbContextOptions<TransferDbContext> options,
    IReadOnlyList<TransferRecord> rows
  )
  {
    await using var context = new TransferDbContext(options);
    context.Records.AddRange(rows);
    await context.SaveChangesAsync();
  }

  private static async Task<int[]> IdsAsync(DbContextOptions<TransferDbContext> options)
  {
    await using var context = new TransferDbContext(options);
    return await context.Records.OrderBy(r => r.Id).Select(r => r.Id).ToArrayAsync();
  }
}
