using Flowthru.Data.Catalog;
using Flowthru.Data.Storage;
using Flowthru.Extensions.EFCore.Npgsql.Tests.Fixtures;
using Flowthru.Prelude;
using Flowthru.Tests.Kits.Catalog;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Flowthru.Extensions.EFCore.Npgsql.Tests;

/// <summary>
/// Every EF Core item on PostgreSQL can be fingerprinted
/// (<c>.WithFingerprintColumn(…)</c>): table, query, entity and the
/// PostgreSQL table, which keeps its bulk and streaming capabilities.
/// </summary>
[TestFixture]
[Category("RequiresDocker")]
public class NpgsqlFingerprintTests
{
  private StagingServer _server = null!;
  private IDbContextFactory<StampedDbContext> _factory = null!;

  [OneTimeSetUp]
  public async Task StartServer() => _server = await StagingServer.StartAsync();

  [OneTimeTearDown]
  public async Task StopServer()
  {
    if (_server is not null)
      await _server.DisposeAsync();
  }

  [SetUp]
  public async Task CreateDatabase()
  {
    var connectionString = await _server.CreateEmptyDatabaseAsync();
    _factory = new Factory<StampedDbContext>(
      new DbContextOptionsBuilder<StampedDbContext>().UseNpgsql(connectionString).Options,
      options => new StampedDbContext(options)
    );
    await using var context = _factory.CreateDbContext();
    await context.Database.EnsureCreatedAsync();
  }

  private BindingContext Context =>
    new(services: new ServiceCollection().AddSingleton(_factory).BuildServiceProvider());

  private IItem<T> Bind<T>(ItemAnchor<T, SingleEnvironment> anchor)
    where T : notnull => TestItems.Bind(anchor, Context);

  private static IEnumerable<TestCaseData> Collections()
  {
    yield return new TestCaseData(
      (Func<BindingBuilder<IEnumerable<StampedRecord>>, IBinding<IEnumerable<StampedRecord>>>)(
        b => b.Using<StampedDbContext>().EFCoreTable().WithFingerprintColumn(r => r.UpdatedAt)
      )
    ).SetArgDisplayNames("EFCoreTable");
    yield return new TestCaseData(
      (Func<BindingBuilder<IEnumerable<StampedRecord>>, IBinding<IEnumerable<StampedRecord>>>)(
        b => b.Using<StampedDbContext>().EFCoreQuery().WithFingerprintColumn(r => r.UpdatedAt)
      )
    ).SetArgDisplayNames("EFCoreQuery");
    yield return new TestCaseData(
      (Func<BindingBuilder<IEnumerable<StampedRecord>>, IBinding<IEnumerable<StampedRecord>>>)(
        b => b.Using<StampedDbContext>().NpgsqlTable().WithFingerprintColumn(r => r.UpdatedAt)
      )
    ).SetArgDisplayNames("NpgsqlTable");
  }

  [TestCaseSource(nameof(Collections))]
  public async Task ATableItemWithAFingerprintColumn_TracksItsRowsAndLatestTimestamp(
    Func<BindingBuilder<IEnumerable<StampedRecord>>, IBinding<IEnumerable<StampedRecord>>> bind
  )
  {
    var item = Bind(Item.Of<IEnumerable<StampedRecord>>("Records").Bind(bind));
    var empty = await Fingerprint(item);

    await Ok(item.Save([StampedRecord.At(1, "a", 5)]));
    var one = await Fingerprint(item);
    await Ok(item.Save([StampedRecord.At(1, "a", 9)]));
    var later = await Fingerprint(item);

    Assert.That(one, Is.Not.EqualTo(empty));
    Assert.That(later, Is.Not.EqualTo(one));
    Assert.That(await Fingerprint(item), Is.EqualTo(later), "stable while unchanged");
  }

  [Test]
  public async Task AnEntityItemWithAFingerprintColumn_TracksItsTimestamp()
  {
    var item = Bind(
      Item.Of<StampedRecord>("Latest")
        .Bind(b =>
          b.Using<StampedDbContext>().EFCoreEntity().WithFingerprintColumn(r => r.UpdatedAt)
        )
    );
    await Ok(item.Save(StampedRecord.At(1, "a", 5)));
    var first = await Fingerprint(item);

    await Ok(item.Save(StampedRecord.At(1, "a", 9)));

    Assert.That(await Fingerprint(item), Is.Not.EqualTo(first));
  }

  [Test]
  public async Task AFingerprintedNpgsqlTable_KeepsItsBulkAndStreamingCapabilities()
  {
    var item = TestItems.Bind(
      Item.Of<IEnumerable<StampedRecord>>("Records")
        .Streamable()
        .StreamingSink()
        .BulkExportable()
        .BulkImportable()
        .Bind(b =>
          b.Using<StampedDbContext>().NpgsqlTable().WithFingerprintColumn(r => r.UpdatedAt)
        ),
      Context
    );
    await Ok(item.Save([StampedRecord.At(1, "a", 5), StampedRecord.At(2, "b", 6)]));

    Assert.That(item.TryGetFingerprint(), Is.Not.Null);
    Assert.That(item.HasEfficientCount(), Is.True);
    Assert.That(await Ok(item.GetCountAsync()), Is.EqualTo(2));
    FlowSource<StampedRecord> source = await Ok(item.AsStream<StampedRecord>().Load());
    var streamed = await Ok(source.Compile().ToList());
    Assert.That(streamed.Select(r => r.Id).Order(), Is.EqualTo(new[] { 1, 2 }));
  }

  [Test]
  public void ANpgsqlTableWithoutAFingerprintColumn_IsNotFingerprinted()
  {
    var item = Bind(
      Item.Of<IEnumerable<StampedRecord>>("Records")
        .Bind(b => b.Using<StampedDbContext>().NpgsqlTable())
    );

    Assert.That(item.TryGetFingerprint(), Is.Null);
  }

  private static async Task<string> Fingerprint(IItem item)
  {
    var probe = item.TryGetFingerprint();
    Assert.That(probe, Is.Not.Null, "the item should be fingerprinted");
    return await Ok(probe!);
  }

  private static async Task<T> Ok<T>(FlowIO<T> io) =>
    await io.Run() switch
    {
      EffResult<T>.Success ok => ok.Value,
      EffResult<T>.Failure failed => throw new AssertionException(failed.Error.Message),
    };
}
