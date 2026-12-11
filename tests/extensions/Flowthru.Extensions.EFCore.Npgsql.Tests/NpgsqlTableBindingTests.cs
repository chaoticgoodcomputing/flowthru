using Flowthru.Data.Catalog;
using Flowthru.Data.Storage;
using Flowthru.Data.Storage.EFCore.Npgsql;
using Flowthru.Extensions.EFCore.Npgsql.Tests.Fixtures;
using Flowthru.Hosting;
using Flowthru.Prelude;
using Flowthru.Tests.Kits.Prelude;
using Flowthru.Validation.Runtime;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Testcontainers.PostgreSql;

namespace Flowthru.Extensions.EFCore.Npgsql.Tests;

/// <summary>
/// <c>.Bind(b =&gt; b.Using&lt;TContext&gt;().NpgsqlTable())</c>
/// describes a PostgreSQL table item without services. Everything here is
/// zero-I/O: the connection string is never opened.
/// </summary>
[TestFixture]
public class NpgsqlTableBindingTests
{
  private const string OfflineConnectionString =
    "Host=localhost;Port=1;Database=flowthru_offline;Username=nobody;Password=nothing";

  private static IBinding<IEnumerable<TransferRecord>> Describe(
    Func<
      NpgsqlTableBinding<TransferRecord, TransferDbContext>,
      NpgsqlTableBinding<TransferRecord, TransferDbContext>
    >? configure = null
  ) =>
    Item.Of<IEnumerable<TransferRecord>>("Records")
      .Bind(b => (configure ?? (t => t))(b.Using<TransferDbContext>().NpgsqlTable()))
      .Binding!;

  private static ServiceProvider Services(Action<DbContextOptionsBuilder> configure)
  {
    var services = new ServiceCollection();
    services.AddDbContextFactory<TransferDbContext>(configure);
    return services.BuildServiceProvider();
  }

  [Test]
  public void ATable_StagesStreamsAndMovesInBulk()
  {
    var binding = typeof(NpgsqlTableBinding<TransferRecord, TransferDbContext>);

    Assert.That(typeof(IStagedWriteBinding<IEnumerable<TransferRecord>>).IsAssignableFrom(binding));
    Assert.That(typeof(IStagingMedium).IsAssignableFrom(binding));
    Assert.That(typeof(IStreamableBinding<TransferRecord>).IsAssignableFrom(binding));
    Assert.That(typeof(IStreamingSinkBinding<TransferRecord>).IsAssignableFrom(binding));
    Assert.That(typeof(IBulkExportBinding).IsAssignableFrom(binding));
    Assert.That(typeof(IBulkImportBinding).IsAssignableFrom(binding));
  }

  [Test]
  public void EveryCapability_IsTheTablesAdapter()
  {
    using var services = Services(o => o.UseNpgsql(OfflineConnectionString));
    var context = new BindingContext(services: services).ForItem("Records");
    var binding = (NpgsqlTableBinding<TransferRecord, TransferDbContext>)Describe();

    Assert.That(
      binding.CreateStreamingView(context),
      Is.InstanceOf<NpgsqlCopyStorageAdapter<TransferRecord>>()
    );
    Assert.That(
      binding.CreateStreamingSink(context),
      Is.InstanceOf<NpgsqlCopyStorageAdapter<TransferRecord>>()
    );
    Assert.That(
      binding.CreateBulkExport(context),
      Is.InstanceOf<NpgsqlCopyStorageAdapter<TransferRecord>>()
    );
    Assert.That(
      binding.CreateBulkImport(context),
      Is.InstanceOf<NpgsqlCopyStorageAdapter<TransferRecord>>()
    );
    Assert.That(
      binding.CreateStagedWrite(context),
      Is.InstanceOf<NpgsqlCopyStorageAdapter<TransferRecord>>()
    );
  }

  [Test]
  public void Description_ReportsItsOptionsAndTheContextFactory()
  {
    var binding = Describe(t =>
      t.WithImportMode(NpgsqlBulkImportMode.Append).WithStreamingBatchSize(500).AllowEmpty()
    );

    Assert.That(binding.Format, Is.EqualTo("npgsql-table"));
    Assert.That(binding.Values["ImportMode"], Is.EqualTo("Append"));
    Assert.That(binding.Values["StreamingBatchSize"], Is.EqualTo("500"));
    Assert.That(binding.Values["AllowEmpty"], Is.EqualTo("true"));
    Assert.That(
      binding.ServiceDependencies,
      Is.EqualTo(new[] { ServiceDependency.Of<IDbContextFactory<TransferDbContext>>() })
    );
  }

  [Test]
  public void TheImportMode_IsTheWriteMode_AndEitherStages()
  {
    Assert.That(
      Describe(t => t).Traits,
      Is.EqualTo(new BindingTraits { WriteMode = WriteMode.Overwrite })
    );
    Assert.That(
      Describe(t => t.WithImportMode(NpgsqlBulkImportMode.Append)).Traits,
      Is.EqualTo(new BindingTraits { WriteMode = WriteMode.Append })
    );
    Assert.That(
      Describe(t => t),
      Is.InstanceOf<IStagedWriteBinding<IEnumerable<TransferRecord>>>()
    );
    Assert.That(Describe(t => t), Is.InstanceOf<IStagingMedium>());
  }

  [Test]
  public void ABulkImport_Stages_SoTheTargetsChecksJudgeItBeforeItCommits() =>
    Assert.That(
      Describe(t => t),
      Is.InstanceOf<IStagedBulkImportBinding<IEnumerable<TransferRecord>>>()
    );

  [Test]
  public void AMergingSave_IsTheWriteMode_WhateverTheImportMode()
  {
    Assert.That(
      Describe(t =>
        t.WithImportMode(NpgsqlBulkImportMode.Append)
          .WithSave((db, rows, ct) => Task.CompletedTask, WriteMode.Merge)
      ).Traits.WriteMode,
      Is.EqualTo(WriteMode.Merge)
    );
  }

  [Test]
  public void ConfiguredOptions_OverrideTheCode()
  {
    var configuration = new ConfigurationBuilder()
      .AddInMemoryCollection(
        new Dictionary<string, string?>
        {
          ["Flowthru:Catalog:Records:ImportMode"] = "append",
          ["Flowthru:Catalog:Records:StreamingBatchSize"] = "64",
        }
      )
      .Build();

    var resolved =
      (NpgsqlTableBinding<TransferRecord, TransferDbContext>)
        new BindingContext(configuration: configuration).Resolve("Records", Describe());

    Assert.That(resolved.ImportMode, Is.EqualTo(NpgsqlBulkImportMode.Append));
    Assert.That(resolved.StreamingBatchSize, Is.EqualTo(64));
  }

  [TestCase("ImportMode", "Upsert")]
  [TestCase("StreamingBatchSize", "lots")]
  [TestCase("StreamingBatchSize", "0")]
  public void ConfiguredOption_Malformed_NamesTheKey(string key, string value)
  {
    Assert.That(
      () => Describe().WithValues(new Dictionary<string, string> { [key] = value }),
      Throws.InvalidOperationException.With.Message.Contain(key)
    );
  }

  [Test]
  public void WithStreamingBatchSize_BelowOne_Throws()
  {
    Assert.That(
      () => Describe(t => t.WithStreamingBatchSize(0)),
      Throws.InstanceOf<ArgumentOutOfRangeException>()
    );
  }

  [Test]
  public void CreateAdapter_OverAnNpgsqlFactoryFromDI_BuildsTheCopyAdapter()
  {
    using var services = Services(o => o.UseNpgsql(OfflineConnectionString));

    var adapter = Describe().CreateAdapter(new BindingContext(services: services));

    Assert.That(adapter, Is.InstanceOf<NpgsqlCopyStorageAdapter<TransferRecord>>());
    Assert.That(adapter, Is.InstanceOf<ISupportsBulkImport>());
  }

  [Test]
  public void CreateAdapter_OverANonNpgsqlFactory_FailsNamingTheProvider()
  {
    using var services = Services(o => o.UseSqlite("Data Source=:memory:"));

    Assert.That(
      () => Describe().CreateAdapter(new BindingContext(services: services)),
      Throws.InvalidOperationException.With.Message.Contain("Npgsql")
    );
  }
}

/// <summary>
/// Postgres-backed round trip of a bound <c>NpgsqlTable()</c> item through a
/// hosted catalog. Gated like <see cref="NpgsqlRawCopyTransferTests"/>: point
/// <c>FLOWTHRU_PG_TEST_CONNSTRING</c> at a server, or have Docker.
/// </summary>
[TestFixture]
[Category("RequiresDocker")]
public class NpgsqlTableBindingRoundTripTests
{
  private PostgreSqlContainer? _container;
  private string _adminConnectionString = null!;

  public sealed class PgCatalog : CatalogAbstract
  {
    public IItem<IEnumerable<TransferRecord>> Records =>
      Declare(
        Item.Of<IEnumerable<TransferRecord>>("Records")
          .Bind(b =>
            b.Using<TransferDbContext>().NpgsqlTable().WithQuery(q => q.OrderBy(r => r.Id))
          )
      );
  }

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
  public async Task Bind_RoundTripsThroughTheFactoryFromDI()
  {
    var connectionString = await CreateDatabaseAsync();
    var services = new ServiceCollection();
    services.AddDbContextFactory<TransferDbContext>(o => o.UseNpgsql(connectionString));
    services.AddFlowthru(b => b.RegisterCatalog<PgCatalog>());
    await using var sp = services.BuildServiceProvider();
    var catalog = sp.GetRequiredService<PgCatalog>();

    var save = await catalog
      .Records.Save(
        [
          new TransferRecord
          {
            Id = 2,
            Name = "b",
            Amount = 2.5,
            Active = false,
          },
          new TransferRecord
          {
            Id = 1,
            Name = "a",
            Amount = 1.5,
            Active = true,
          },
        ]
      )
      .Run();
    var load = await catalog.Records.Load().Run();

    Assert.That(save, Is.InstanceOf<EffResult<FlowUnit>.Success>(), () => save.ToString());
    var rows = ((EffResult<IEnumerable<TransferRecord>>.Success)load).Value.ToList();
    Assert.That(rows.Select(r => r.Name), Is.EqualTo(new[] { "a", "b" }));
  }

  private async Task<string> CreateDatabaseAsync()
  {
    var dbName = $"binding_{Guid.NewGuid():N}";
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
    await using var context = new TransferDbContext(
      new DbContextOptionsBuilder<TransferDbContext>().UseNpgsql(connectionString).Options
    );
    await context.Database.EnsureCreatedAsync();
    return connectionString;
  }
}
