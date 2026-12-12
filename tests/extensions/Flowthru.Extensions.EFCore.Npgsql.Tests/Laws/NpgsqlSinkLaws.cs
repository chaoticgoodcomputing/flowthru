using Flowthru.Data.Catalog;
using Flowthru.Data.Storage;
using Flowthru.Data.Storage.EFCore.Npgsql;
using Flowthru.Data.Storage.EFCore.Npgsql.Internal;
using Flowthru.Extensions.EFCore.Npgsql.Tests.Fixtures;
using Flowthru.Prelude;
using Flowthru.Tests.Kits;
using Flowthru.Tests.Kits.Prelude;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Testcontainers.PostgreSql;

namespace Flowthru.Extensions.EFCore.Npgsql.Tests.Laws;

/// <summary>
/// Runs <see cref="IFlowSinkLaws{T}"/> against the sink an
/// <c>NpgsqlTable()</c> binding streams into, three rows a batch, on a fresh
/// database per law. Needs PostgreSQL: Docker, or
/// <c>FLOWTHRU_PG_TEST_CONNSTRING</c> pointing at a server.
/// </summary>
[LawsSubject(typeof(NpgsqlStreamingSink<>))]
[TestFixture]
[Category("RequiresDocker")]
public class NpgsqlStreamingSinkLaws : IFlowSinkLaws<TransferRecord>
{
  private PostgreSqlContainer? _container;
  private string _adminConnectionString = null!;
  private DbContextOptions<TransferDbContext> _options = null!;
  private ISupportsStreamingSink<TransferRecord> _adapter = null!;

  [OneTimeSetUp]
  public async Task StartServer()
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
  public async Task StopServer()
  {
    if (_container is not null)
      await _container.DisposeAsync();
  }

  [SetUp]
  public async Task CreateDatabase()
  {
    var name = $"sink_laws_{Guid.NewGuid():N}";
    await using (var admin = new NpgsqlConnection(_adminConnectionString))
    {
      await admin.OpenAsync();
      await using var create = new NpgsqlCommand($"CREATE DATABASE \"{name}\"", admin);
      await create.ExecuteNonQueryAsync();
    }
    var connectionString = new NpgsqlConnectionStringBuilder(_adminConnectionString)
    {
      Database = name,
    }.ConnectionString;
    _options = new DbContextOptionsBuilder<TransferDbContext>().UseNpgsql(connectionString).Options;
    await using (var context = new TransferDbContext(_options))
      await context.Database.EnsureCreatedAsync();

    var services = new ServiceCollection()
      .AddDbContextFactory<TransferDbContext>(o => o.UseNpgsql(connectionString))
      .BuildServiceProvider();
    _adapter =
      (ISupportsStreamingSink<TransferRecord>)
        Item.Of<IEnumerable<TransferRecord>>("Records")
          .Bind(b => b.Using<TransferDbContext>().NpgsqlTable().WithStreamingBatchSize(3))
          .Binding!.CreateAdapter(new BindingContext(services: services));
  }

  protected override IFlowSink<TransferRecord> CreateSink() => _adapter.OpenStreamingSink();

  protected override IReadOnlyList<TransferRecord> SampleRows =>
    [
      .. Enumerable
        .Range(1, 7)
        .Select(i => new TransferRecord
        {
          Id = i,
          Name = $"row-{i}",
          Amount = i * 1.5,
          Active = i % 2 == 0,
        }),
    ];

  protected override async Task<IReadOnlyList<TransferRecord>> ReadPublishedAsync()
  {
    await using var context = new TransferDbContext(_options);
    return await context.Records.AsNoTracking().ToListAsync();
  }
}

/// <summary>
/// Runs <see cref="IFlowSinkLaws{T}"/> against the sink a binding whose
/// <c>WithQuery</c> filters the table hands out: it refuses every write, so
/// a load can't replace the rows the filter hides. It never connects.
/// </summary>
[LawsSubject(typeof(RefusingSink<>))]
[TestFixture]
public class NpgsqlRefusingSinkLaws : IFlowSinkLaws<TransferRecord>
{
  private const string OfflineConnectionString =
    "Host=localhost;Port=1;Database=flowthru_offline;Username=nobody;Password=nothing";

  protected override bool Refuses => true;

  protected override IFlowSink<TransferRecord> CreateSink()
  {
    var services = new ServiceCollection()
      .AddDbContextFactory<TransferDbContext>(o => o.UseNpgsql(OfflineConnectionString))
      .BuildServiceProvider();
    var adapter =
      (ISupportsStreamingSink<TransferRecord>)
        Item.Of<IEnumerable<TransferRecord>>("Records")
          .Bind(b =>
            b.Using<TransferDbContext>().NpgsqlTable().WithQuery(q => q.Where(r => r.Active))
          )
          .Binding!.CreateAdapter(new BindingContext(services: services));
    return adapter.OpenStreamingSink();
  }

  protected override IReadOnlyList<TransferRecord> SampleRows =>
    [
      .. Enumerable
        .Range(1, 3)
        .Select(i => new TransferRecord
        {
          Id = i,
          Name = $"row-{i}",
          Amount = i,
          Active = true,
        }),
    ];

  // A refusing sink publishes nowhere.
  protected override Task<IReadOnlyList<TransferRecord>> ReadPublishedAsync() =>
    Task.FromResult<IReadOnlyList<TransferRecord>>([]);
}
