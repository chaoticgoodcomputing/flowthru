using Flowthru.Data.Catalog;
using Flowthru.Data.Storage;
using Flowthru.Data.Storage.EFCore.Npgsql;
using Flowthru.Data.Storage.EFCore.Npgsql.Internal;
using Flowthru.Extensions.EFCore.Npgsql.Tests.Fixtures;
using Flowthru.Tests.Kits;
using Flowthru.Tests.Kits.Catalog;
using Flowthru.Tests.Kits.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Flowthru.Extensions.EFCore.Npgsql.Tests.Laws;

/// <summary>
/// Fresh PostgreSQL databases with the transfer schema, one per store a law
/// asks for: a context resolved for the <c>Records</c> item over each.
/// </summary>
internal sealed class NpgsqlLawStores : IAsyncDisposable
{
  private readonly List<ServiceProvider> _providers = [];

  public StagingServer Server { get; private set; } = null!;

  public async Task StartAsync() => Server = await StagingServer.StartAsync();

  public async Task<IDbContextFactory<TransferDbContext>> FactoryAsync() =>
    await Server.CreateDatabaseAsync();

  public async Task<BindingContext> ContextAsync()
  {
    var factory = await FactoryAsync();
    var services = new ServiceCollection().AddSingleton(factory).BuildServiceProvider();
    _providers.Add(services);
    return new BindingContext(services: services).ForItem("Records");
  }

  /// <summary>
  /// Close the idle pooled connections a law's databases left behind: each
  /// fresh database gets its own pool, and the server's connection limit is
  /// shared with every other test in the run.
  /// </summary>
  public static void Release() => NpgsqlConnection.ClearAllPools();

  public async ValueTask DisposeAsync()
  {
    foreach (var provider in _providers)
      await provider.DisposeAsync();
    if (Server is not null)
      await Server.DisposeAsync();
  }

  public static IReadOnlyList<TransferRecord> Sample { get; } =
    [
      new()
      {
        Id = 1,
        Name = "one",
        Amount = 1.5,
        Active = true,
      },
      new()
      {
        Id = 2,
        Name = "two",
        Amount = -2.25,
        Active = false,
      },
      new()
      {
        Id = 3,
        Name = "three",
        Amount = 3,
        Active = true,
      },
    ];

  public static IReadOnlyList<TransferRecord> Other { get; } =
    [
      new()
      {
        Id = 9,
        Name = "nine",
        Amount = 9.5,
        Active = true,
      },
      new()
      {
        Id = 8,
        Name = "eight",
        Amount = 8,
        Active = true,
      },
    ];

  public static NpgsqlTableBinding<TransferRecord, TransferDbContext> Table(
    Func<
      NpgsqlTableBinding<TransferRecord, TransferDbContext>,
      NpgsqlTableBinding<TransferRecord, TransferDbContext>
    >? configure = null
  ) =>
    (NpgsqlTableBinding<TransferRecord, TransferDbContext>)
      Item.Of<IEnumerable<TransferRecord>>("Records")
        .Bind(b => (configure ?? (t => t))(b.Using<TransferDbContext>().NpgsqlTable()))
        .Binding!;
}

/// <summary>
/// Runs <see cref="IStreamableBindingLaws{TRow}"/> against
/// <see cref="NpgsqlTableBinding{TRow, TContext}"/>, whose streaming view is
/// the table's <see cref="NpgsqlCopyStorageAdapter{TRow}"/>.
/// </summary>
[LawsSubject(typeof(NpgsqlTableBinding<,>))]
[LawsSubject(typeof(NpgsqlCopyStorageAdapter<>))]
[TestFixture]
[Category("RequiresDocker")]
public class NpgsqlTableStreamableBindingLaws : IStreamableBindingLaws<TransferRecord>
{
  private readonly NpgsqlLawStores _stores = new();
  private BindingContext _context = null!;

  [OneTimeSetUp]
  public Task Start() => _stores.StartAsync();

  [OneTimeTearDown]
  public async Task Stop() => await _stores.DisposeAsync();

  [TearDown]
  public void Release() => NpgsqlLawStores.Release();

  [SetUp]
  public async Task FreshDatabase() => _context = await _stores.ContextAsync();

  protected override IItem<IEnumerable<TransferRecord>> CreateItem() =>
    TestItems.Bind(
      Item.Of<IEnumerable<TransferRecord>>("Records")
        .Streamable()
        .Bind(b => b.Using<TransferDbContext>().NpgsqlTable()),
      _context
    );

  protected override IReadOnlyList<TransferRecord> SampleRows => NpgsqlLawStores.Sample;

  protected override IReadOnlyList<TransferRecord> OtherRows => NpgsqlLawStores.Other;

  protected override bool PreservesOrder => false;
}

/// <summary>
/// Runs <see cref="IStreamingSinkBindingLaws{TRow}"/> against
/// <see cref="NpgsqlTableBinding{TRow, TContext}"/>'s streaming sink.
/// </summary>
[LawsSubject(typeof(NpgsqlTableBinding<,>))]
[LawsSubject(typeof(NpgsqlCopyStorageAdapter<>))]
[TestFixture]
[Category("RequiresDocker")]
public class NpgsqlTableStreamingSinkBindingLaws : IStreamingSinkBindingLaws<TransferRecord>
{
  private readonly NpgsqlLawStores _stores = new();

  [OneTimeSetUp]
  public Task Start() => _stores.StartAsync();

  [OneTimeTearDown]
  public async Task Stop() => await _stores.DisposeAsync();

  [TearDown]
  public void Release() => NpgsqlLawStores.Release();

  protected override IBinding<IEnumerable<TransferRecord>> CreateBinding() =>
    NpgsqlLawStores.Table();

  protected override Task<BindingContext> CreateStoreAsync() => _stores.ContextAsync();

  protected override IReadOnlyList<TransferRecord> SampleRows => NpgsqlLawStores.Sample;

  protected override IReadOnlyList<TransferRecord> StoredRows => NpgsqlLawStores.Other;
}

/// <summary>
/// Runs <see cref="IStagedBulkImportBindingLaws{TRow}"/> (and with it the
/// bulk export and import laws) against
/// <see cref="NpgsqlTableBinding{TRow, TContext}"/>'s binary <c>COPY</c>.
/// </summary>
[LawsSubject(typeof(NpgsqlTableBinding<,>))]
[LawsSubject(typeof(NpgsqlCopyStorageAdapter<>))]
[LawsSubject(typeof(NpgsqlRawCopyStagedImportChannel<>))]
[TestFixture]
[Category("RequiresDocker")]
public class NpgsqlTableBulkTransferBindingLaws : IStagedBulkImportBindingLaws<TransferRecord>
{
  private readonly NpgsqlLawStores _stores = new();

  [OneTimeSetUp]
  public Task Start() => _stores.StartAsync();

  [OneTimeTearDown]
  public async Task Stop() => await _stores.DisposeAsync();

  [TearDown]
  public void Release() => NpgsqlLawStores.Release();

  protected override IBinding<IEnumerable<TransferRecord>> CreateBinding() =>
    NpgsqlLawStores.Table();

  protected override IBinding<IEnumerable<TransferRecord>>? CreatePartialBinding() =>
    NpgsqlLawStores.Table(t => t.WithQuery(q => q.Where(r => r.Active)));

  protected override Task<BindingContext> CreateStoreAsync() => _stores.ContextAsync();

  protected override IReadOnlyList<TransferRecord> SampleRows => NpgsqlLawStores.Sample;

  protected override IReadOnlyList<TransferRecord> StoredRows => NpgsqlLawStores.Other;
}

/// <summary>
/// Runs <see cref="IHasEfficientCountLaws{T}"/> against
/// <see cref="NpgsqlCopyStorageAdapter{TRow}"/>, over the whole table and
/// over a filtered view of it.
/// </summary>
[LawsSubject(typeof(NpgsqlCopyStorageAdapter<>))]
[TestFixture(false)]
[TestFixture(true)]
[Category("RequiresDocker")]
public class NpgsqlCopyEfficientCountLaws(bool filtered)
  : IHasEfficientCountLaws<IEnumerable<TransferRecord>>
{
  private readonly NpgsqlLawStores _stores = new();
  private BindingContext _context = null!;

  [OneTimeSetUp]
  public Task Start() => _stores.StartAsync();

  [OneTimeTearDown]
  public async Task Stop() => await _stores.DisposeAsync();

  [TearDown]
  public void Release() => NpgsqlLawStores.Release();

  [SetUp]
  public async Task FreshDatabase() => _context = await _stores.ContextAsync();

  protected override IStorageAdapter<IEnumerable<TransferRecord>> CreateAdapter() =>
    NpgsqlLawStores
      .Table(t => filtered ? t.WithQuery(q => q.Where(r => r.Active)).AllowEmpty() : t.AllowEmpty())
      .CreateAdapter(_context);

  protected override IStorageAdapter<IEnumerable<TransferRecord>>? CreateWriter() =>
    filtered ? NpgsqlLawStores.Table().CreateAdapter(_context) : null;

  // The filtered view hides the inactive row: the count follows the view.
  protected override IEnumerable<TransferRecord> SampleData => NpgsqlLawStores.Sample;

  protected override int CountOf(IEnumerable<TransferRecord> value) => value.Count();
}
