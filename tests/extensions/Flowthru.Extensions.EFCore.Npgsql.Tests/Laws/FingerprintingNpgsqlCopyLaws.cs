using Flowthru.Data.Catalog;
using Flowthru.Data.Storage;
using Flowthru.Data.Storage.EFCore.Npgsql;
using Flowthru.Data.Storage.EFCore.Npgsql.Internal;
using Flowthru.Extensions.EFCore.Npgsql.Tests.Fixtures;
using Flowthru.Prelude;
using Flowthru.Tests.Kits;
using Flowthru.Tests.Kits.Catalog;
using Flowthru.Tests.Kits.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Flowthru.Extensions.EFCore.Npgsql.Tests.Laws;

/// <summary>
/// A PostgreSQL table with a fingerprint column
/// (<c>NpgsqlTable().WithFingerprintColumn(…)</c>), whose adapter is
/// <see cref="FingerprintingNpgsqlCopyStorageAdapter{T}"/>: fresh databases
/// with the <see cref="StampedDbContext"/> schema, one per store a law asks for.
/// </summary>
internal sealed class NpgsqlStampedStores : IAsyncDisposable
{
  private readonly List<ServiceProvider> _providers = [];
  private StagingServer? _server;

  public async Task StartAsync() => _server = await StagingServer.StartAsync();

  public async Task<IDbContextFactory<StampedDbContext>> FactoryAsync()
  {
    var connectionString = await _server!.CreateEmptyDatabaseAsync();
    var factory = new Factory<StampedDbContext>(
      new DbContextOptionsBuilder<StampedDbContext>().UseNpgsql(connectionString).Options,
      options => new StampedDbContext(options)
    );
    await using (var context = factory.CreateDbContext())
      await context.Database.EnsureCreatedAsync();
    return factory;
  }

  public async Task<BindingContext> ContextAsync()
  {
    var factory = await FactoryAsync();
    var services = new ServiceCollection().AddSingleton(factory).BuildServiceProvider();
    _providers.Add(services);
    return new BindingContext(services: services).ForItem("Records");
  }

  public async ValueTask DisposeAsync()
  {
    foreach (var provider in _providers)
      await provider.DisposeAsync();
    if (_server is not null)
      await _server.DisposeAsync();
  }

  public static NpgsqlTableBinding<StampedRecord, StampedDbContext> Table(
    Func<
      NpgsqlTableBinding<StampedRecord, StampedDbContext>,
      NpgsqlTableBinding<StampedRecord, StampedDbContext>
    >? configure = null
  ) =>
    (NpgsqlTableBinding<StampedRecord, StampedDbContext>)
      Item.Of<IEnumerable<StampedRecord>>("Records")
        .Bind(b =>
          (configure ?? (t => t))(
            b.Using<StampedDbContext>().NpgsqlTable().WithFingerprintColumn(r => r.UpdatedAt)
          )
        )
        .Binding!;

  /// <summary>The fingerprinting adapter the table builds in <paramref name="context"/>.</summary>
  public static FingerprintingNpgsqlCopyStorageAdapter<StampedRecord> Adapter(
    BindingContext context,
    Func<
      NpgsqlTableBinding<StampedRecord, StampedDbContext>,
      NpgsqlTableBinding<StampedRecord, StampedDbContext>
    >? configure = null
  ) =>
    (FingerprintingNpgsqlCopyStorageAdapter<StampedRecord>)Table(configure).CreateAdapter(context);

  public static IReadOnlyList<StampedRecord> Sample { get; } =
    [StampedRecord.At(1, "one", 1), StampedRecord.At(2, "two", 2), StampedRecord.At(3, "three", 3)];

  public static IReadOnlyList<StampedRecord> Other { get; } =
    [StampedRecord.At(9, "nine", 9), StampedRecord.At(8, "eight", 8)];
}

/// <summary>
/// Runs <see cref="IStorageAdapterLaws{T}"/> against
/// <see cref="FingerprintingNpgsqlCopyStorageAdapter{T}"/>. An empty table is
/// its missing source.
/// </summary>
[LawsSubject(typeof(FingerprintingNpgsqlCopyStorageAdapter<>))]
[TestFixture]
[Category("RequiresDocker")]
public class FingerprintingNpgsqlCopyStorageAdapterLaws
  : IStorageAdapterLaws<IEnumerable<StampedRecord>>
{
  private readonly NpgsqlStampedStores _stores = new();

  [OneTimeSetUp]
  public Task Start() => _stores.StartAsync();

  [OneTimeTearDown]
  public async Task Stop() => await _stores.DisposeAsync();

  [TearDown]
  public void Release() => NpgsqlLawStores.Release();

  private IStorageAdapter<IEnumerable<StampedRecord>> Create() =>
    NpgsqlStampedStores.Adapter(_stores.ContextAsync().GetAwaiter().GetResult());

  protected override IStorageAdapter<IEnumerable<StampedRecord>> CreateWellFormed() => Create();

  protected override IStorageAdapter<IEnumerable<StampedRecord>> CreateMissingSource() => Create();

  protected override ValidationErrorType MissingSourceErrorType => ValidationErrorType.EmptyDataset;

  protected override IEnumerable<StampedRecord> SampleData => NpgsqlStampedStores.Sample;
}

/// <summary>
/// Runs <see cref="ISupportsFingerprintLaws"/> against
/// <see cref="FingerprintingNpgsqlCopyStorageAdapter{T}"/>: the mutation saves
/// a row with a later timestamp.
/// </summary>
[LawsSubject(typeof(FingerprintingNpgsqlCopyStorageAdapter<>))]
[TestFixture]
[Category("RequiresDocker")]
public class FingerprintingNpgsqlCopyFingerprintLaws : ISupportsFingerprintLaws
{
  private readonly NpgsqlStampedStores _stores = new();

  [OneTimeSetUp]
  public Task Start() => _stores.StartAsync();

  [OneTimeTearDown]
  public async Task Stop() => await _stores.DisposeAsync();

  [TearDown]
  public void Release() => NpgsqlLawStores.Release();

  protected override ISupportsFingerprint CreateProbe()
  {
    var adapter = NpgsqlStampedStores.Adapter(_stores.ContextAsync().GetAwaiter().GetResult());
    var saved = adapter.Save([StampedRecord.At(1, "one", 1)]).Run().GetAwaiter().GetResult();
    Assert.That(saved, Is.InstanceOf<EffResult<FlowUnit>.Success>());
    return adapter;
  }

  protected override async Task Mutate(ISupportsFingerprint probe)
  {
    var adapter = (FingerprintingNpgsqlCopyStorageAdapter<StampedRecord>)probe;
    var saved = await adapter
      .Save([StampedRecord.At(1, "one", 1), StampedRecord.At(2, "two", 5)])
      .Run();
    Assert.That(saved, Is.InstanceOf<EffResult<FlowUnit>.Success>());
  }
}

/// <summary>
/// Runs <see cref="IHasEfficientCountLaws{T}"/> against
/// <see cref="FingerprintingNpgsqlCopyStorageAdapter{T}"/>.
/// </summary>
[LawsSubject(typeof(FingerprintingNpgsqlCopyStorageAdapter<>))]
[TestFixture]
[Category("RequiresDocker")]
public class FingerprintingNpgsqlCopyEfficientCountLaws
  : IHasEfficientCountLaws<IEnumerable<StampedRecord>>
{
  private readonly NpgsqlStampedStores _stores = new();
  private BindingContext _context = null!;

  [OneTimeSetUp]
  public Task Start() => _stores.StartAsync();

  [OneTimeTearDown]
  public async Task Stop() => await _stores.DisposeAsync();

  [SetUp]
  public async Task FreshDatabase() => _context = await _stores.ContextAsync();

  [TearDown]
  public void Release() => NpgsqlLawStores.Release();

  protected override IStorageAdapter<IEnumerable<StampedRecord>> CreateAdapter() =>
    NpgsqlStampedStores.Adapter(_context, t => t.AllowEmpty());

  protected override IEnumerable<StampedRecord> SampleData => NpgsqlStampedStores.Sample;

  protected override int CountOf(IEnumerable<StampedRecord> value) => value.Count();
}

/// <summary>
/// Runs <see cref="ISupportsStagedWriteLaws{T}"/> against
/// <see cref="FingerprintingNpgsqlCopyStorageAdapter{T}"/>.
/// </summary>
[LawsSubject(typeof(FingerprintingNpgsqlCopyStorageAdapter<>))]
[TestFixture]
[Category("RequiresDocker")]
public class FingerprintingNpgsqlCopyStagedWriteLaws
  : ISupportsStagedWriteLaws<IEnumerable<StampedRecord>>
{
  private readonly NpgsqlStampedStores _stores = new();
  private BindingContext _context = null!;

  [OneTimeSetUp]
  public Task Start() => _stores.StartAsync();

  [OneTimeTearDown]
  public async Task Stop() => await _stores.DisposeAsync();

  [SetUp]
  public async Task FreshDatabase() => _context = await _stores.ContextAsync();

  [TearDown]
  public void Release() => NpgsqlLawStores.Release();

  protected override IStorageAdapter<IEnumerable<StampedRecord>> CreateAdapter() =>
    NpgsqlStampedStores.Adapter(_context);

  protected override IEnumerable<StampedRecord> Stored { get; } =
    [StampedRecord.At(1, "stored", 1)];

  protected override IEnumerable<StampedRecord> Staged { get; } =
    [StampedRecord.At(2, "staged", 2), StampedRecord.At(3, "also staged", 3)];
}

/// <summary>
/// Runs <see cref="IHasServiceDependenciesLaws{T}"/> against
/// <see cref="FingerprintingNpgsqlCopyStorageAdapter{T}"/>, over a host whose
/// server is never reached: reading the dependencies is zero-I/O.
/// </summary>
[LawsSubject(typeof(FingerprintingNpgsqlCopyStorageAdapter<>))]
[TestFixture]
public class FingerprintingNpgsqlCopyServiceDependencyLaws
  : IHasServiceDependenciesLaws<IEnumerable<StampedRecord>>
{
  private const string OfflineConnectionString =
    "Host=localhost;Port=1;Database=flowthru_offline;Username=nobody;Password=nothing";

  protected override IStorageAdapter<IEnumerable<StampedRecord>> CreateAdapter() =>
    NpgsqlStampedStores.Adapter(
      new BindingContext(
        services: new ServiceCollection()
          .AddDbContextFactory<StampedDbContext>(o => o.UseNpgsql(OfflineConnectionString))
          .BuildServiceProvider()
      ).ForItem("Records")
    );
}

/// <summary>
/// Runs <see cref="ISupportsProvisioningLaws"/> against
/// <see cref="FingerprintingNpgsqlCopyStorageAdapter{T}"/>: each subject over
/// a fresh, empty database.
/// </summary>
[LawsSubject(typeof(FingerprintingNpgsqlCopyStorageAdapter<>))]
[TestFixture]
[Category("RequiresDocker")]
public class FingerprintingNpgsqlCopyProvisioningLaws : ISupportsProvisioningLaws
{
  private StagingServer _server = null!;
  private readonly List<ServiceProvider> _providers = [];

  [OneTimeSetUp]
  public async Task StartServer() => _server = await StagingServer.StartAsync();

  [OneTimeTearDown]
  public async Task StopServer()
  {
    foreach (var provider in _providers)
      await provider.DisposeAsync();
    if (_server is not null)
      await _server.DisposeAsync();
  }

  [TearDown]
  public void Release() => NpgsqlLawStores.Release();

  protected override async Task<ISupportsProvisioning> CreateUnprovisioned()
  {
    var connectionString = await _server.CreateEmptyDatabaseAsync();
    var services = new ServiceCollection()
      .AddDbContextFactory<StampedDbContext>(o => o.UseNpgsql(connectionString))
      .BuildServiceProvider();
    _providers.Add(services);
    return NpgsqlStampedStores.Adapter(new BindingContext(services: services).ForItem("Records"));
  }
}

/// <summary>
/// Runs <see cref="IStreamableBindingLaws{TRow}"/> against a fingerprinted
/// table, whose streaming view is <see cref="FingerprintingNpgsqlCopyStorageAdapter{T}"/>.
/// </summary>
[LawsSubject(typeof(FingerprintingNpgsqlCopyStorageAdapter<>))]
[TestFixture]
[Category("RequiresDocker")]
public class FingerprintingNpgsqlStreamableBindingLaws : IStreamableBindingLaws<StampedRecord>
{
  private readonly NpgsqlStampedStores _stores = new();
  private BindingContext _context = null!;

  [OneTimeSetUp]
  public Task Start() => _stores.StartAsync();

  [OneTimeTearDown]
  public async Task Stop() => await _stores.DisposeAsync();

  [SetUp]
  public async Task FreshDatabase() => _context = await _stores.ContextAsync();

  [TearDown]
  public void Release() => NpgsqlLawStores.Release();

  protected override IItem<IEnumerable<StampedRecord>> CreateItem() =>
    TestItems.Bind(
      Item.Of<IEnumerable<StampedRecord>>("Records")
        .Streamable()
        .Bind(b =>
          b.Using<StampedDbContext>().NpgsqlTable().WithFingerprintColumn(r => r.UpdatedAt)
        ),
      _context
    );

  protected override IReadOnlyList<StampedRecord> SampleRows => NpgsqlStampedStores.Sample;

  protected override IReadOnlyList<StampedRecord> OtherRows => NpgsqlStampedStores.Other;

  protected override bool PreservesOrder => false;
}

/// <summary>
/// Runs <see cref="IStreamingSinkBindingLaws{TRow}"/> against a fingerprinted
/// table's streaming sink, <see cref="FingerprintingNpgsqlCopyStorageAdapter{T}"/>.
/// </summary>
[LawsSubject(typeof(FingerprintingNpgsqlCopyStorageAdapter<>))]
[TestFixture]
[Category("RequiresDocker")]
public class FingerprintingNpgsqlStreamingSinkBindingLaws : IStreamingSinkBindingLaws<StampedRecord>
{
  private readonly NpgsqlStampedStores _stores = new();

  [OneTimeSetUp]
  public Task Start() => _stores.StartAsync();

  [OneTimeTearDown]
  public async Task Stop() => await _stores.DisposeAsync();

  [TearDown]
  public void Release() => NpgsqlLawStores.Release();

  protected override IBinding<IEnumerable<StampedRecord>> CreateBinding() =>
    NpgsqlStampedStores.Table();

  protected override Task<BindingContext> CreateStoreAsync() => _stores.ContextAsync();

  protected override IReadOnlyList<StampedRecord> SampleRows => NpgsqlStampedStores.Sample;

  protected override IReadOnlyList<StampedRecord> StoredRows => NpgsqlStampedStores.Other;
}

/// <summary>
/// Runs <see cref="IStagedBulkImportBindingLaws{TRow}"/> (and with it the bulk
/// export and import laws) against a fingerprinted table, whose binary
/// <c>COPY</c> is <see cref="FingerprintingNpgsqlCopyStorageAdapter{T}"/>'s.
/// </summary>
[LawsSubject(typeof(FingerprintingNpgsqlCopyStorageAdapter<>))]
[TestFixture]
[Category("RequiresDocker")]
public class FingerprintingNpgsqlBulkTransferBindingLaws
  : IStagedBulkImportBindingLaws<StampedRecord>
{
  private readonly NpgsqlStampedStores _stores = new();

  [OneTimeSetUp]
  public Task Start() => _stores.StartAsync();

  [OneTimeTearDown]
  public async Task Stop() => await _stores.DisposeAsync();

  [TearDown]
  public void Release() => NpgsqlLawStores.Release();

  protected override IBinding<IEnumerable<StampedRecord>> CreateBinding() =>
    NpgsqlStampedStores.Table();

  protected override IBinding<IEnumerable<StampedRecord>>? CreatePartialBinding() =>
    NpgsqlStampedStores.Table(t => t.WithQuery(q => q.Where(r => r.Id < 3)));

  protected override Task<BindingContext> CreateStoreAsync() => _stores.ContextAsync();

  protected override IReadOnlyList<StampedRecord> SampleRows => NpgsqlStampedStores.Sample;

  protected override IReadOnlyList<StampedRecord> StoredRows => NpgsqlStampedStores.Other;
}
