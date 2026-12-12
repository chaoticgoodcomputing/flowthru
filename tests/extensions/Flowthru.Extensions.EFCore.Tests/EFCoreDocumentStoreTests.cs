using Flowthru.Caching;
using Flowthru.Data.Catalog;
using Flowthru.Data.Schema;
using Flowthru.Data.Storage;
using Flowthru.Data.Storage.EFCore;
using Flowthru.Extensions.EFCore.Tests.Fixtures;
using Flowthru.Extensions.EFCore.Tests.Laws;
using Flowthru.Flow;
using Flowthru.Hosting;
using Flowthru.Prelude;
using Flowthru.State;
using Flowthru.Tests.Kits.Storage;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Flowthru.Extensions.EFCore.Tests;

/// <summary>
/// Flowthru's state in an EF Core database: <c>modelBuilder.AddFlowthruState()</c>
/// maps one table, and <c>b.Json().Using&lt;TContext&gt;().EFCoreDocument(key)</c>
/// keeps a document in a row of it, with its lock record in a sibling row.
/// A context that doesn't map the table, or keeps nothing, is refused before
/// the run; a context whose migrations create the table owns it.
/// </summary>
[TestFixture]
[NonParallelizable]
public class EFCoreDocumentStoreTests
{
  public sealed record Row(int Id) : IStructuredSerializable;

  private SqliteFile _file = null!;
  private string _dir = null!;

  [SetUp]
  public void SetUp()
  {
    _file = new SqliteFile();
    _dir = Path.Combine(Path.GetTempPath(), $"flowthru-efcore-state-{Guid.NewGuid():N}");
    Directory.CreateDirectory(_dir);
    File.WriteAllText(Path.Combine(_dir, "input.json"), "[{\"Id\":1}]");
  }

  [TearDown]
  public void TearDown()
  {
    _file.Dispose();
    try
    {
      Directory.Delete(_dir, recursive: true);
    }
    catch (IOException) { }
  }

  public sealed class DataCatalog(string dir) : CatalogAbstract
  {
    public IItem<IEnumerable<Row>> Input =>
      Declare(
        Item.Of<IEnumerable<Row>>("Input")
          .Bind(b => b.Json().AtPath(Path.Combine(dir, "input.json")))
      );

    public IItem<IEnumerable<Row>> Output =>
      Declare(
        Item.Of<IEnumerable<Row>>("Output")
          .Bind(b => b.Json().AtPath(Path.Combine(dir, "output.json")))
      );
  }

  private ServiceProvider Host<TContext>(
    Func<DbContextOptions<TContext>, TContext> create,
    Action<IFlowthruBuilder> state
  )
    where TContext : DbContext
  {
    var services = new ServiceCollection();
    services.AddSingleton(_file.Factory(create));
    services.AddFlowthru(b =>
    {
      b.RegisterCatalog(_ => new DataCatalog(_dir));
      b.RegisterFlow<DataCatalog>(
        "main",
        c =>
          FlowBuilder.CreateFlow(
            "main",
            p => p.AddStep("copy", (IEnumerable<Row> r) => r, c.Input, c.Output, codeVersion: "1")
          )
      );
      state(b);
    });
    return services.BuildServiceProvider();
  }

  private ServiceProvider StateInDatabase() =>
    Host<StateDbContext>(
      o => new StateDbContext(o),
      b =>
        b.UseCacheStorage(c => c.Json().Using<StateDbContext>().EFCoreDocument("cache"))
          .UseRecordedMetadataStorage(m =>
            m.Json().Using<StateDbContext>().EFCoreDocument("metadata")
          )
    );

  private long Rows(string key) =>
    _file.Count($"SELECT count(*) FROM flowthru_state WHERE \"Key\" = '{key}'");

  [Test]
  public async Task ARun_KeepsItsStateInTheDatabase_TheJsonFormatOverARow()
  {
    using var host = StateInDatabase();

    var result = await host.GetRequiredService<IFlowthruService>().RunAsync("main");

    Assert.That(result.IsSuccess, Is.True, () => result.ToString());
    Assert.That(Rows("metadata.lock"), Is.EqualTo(1), "the run took the lock in a sibling row");
    Assert.That(Rows("cache"), Is.EqualTo(1), "the cache manifest is a document too");
    var manifest = await host.GetRequiredService<IItem<CacheManifest>>().Load().Run();
    Assert.That(
      ((EffResult<CacheManifest>.Success)manifest).Value.Steps.Keys,
      Does.Contain("copy")
    );
  }

  [Test]
  public async Task TheSecondRun_IsCached_FromTheStateInTheDatabase()
  {
    using (var first = StateInDatabase())
      Assert.That(
        (await first.GetRequiredService<IFlowthruService>().RunAsync("main")).IsSuccess,
        Is.True
      );
    File.Delete(Path.Combine(_dir, "output.json"));
    File.WriteAllText(Path.Combine(_dir, "output.json"), "[{\"Id\":1}]");

    using var second = StateInDatabase();
    var result = await second.GetRequiredService<IFlowthruService>().RunAsync("main");

    Assert.That(result.IsSuccess, Is.True, () => result.ToString());
  }

  [Test]
  public async Task RecordedMetadata_RoundTripsThroughTheRow()
  {
    var stored = RecordedMetadata.Empty with
    {
      OwnedNamespaces = new Dictionary<string, OwnershipRecord>
      {
        ["k"] = new(
          "schema",
          "42",
          "Catalog",
          "Item",
          "Store",
          null,
          OwnershipOrigin.Adopted,
          DateTimeOffset.UnixEpoch
        ),
      },
    };
    using (var first = StateInDatabase())
    {
      await first.GetRequiredService<IFlowthruService>().RunAsync("main");
      var saved = await first.GetRequiredService<IItem<RecordedMetadata>>().Save(stored).Run();
      Assert.That(saved, Is.InstanceOf<EffResult<FlowUnit>.Success>(), $"{saved}");
    }

    using var second = StateInDatabase();
    var loaded = await second.GetRequiredService<IItem<RecordedMetadata>>().Load().Run();

    Assert.That(loaded, Is.InstanceOf<EffResult<RecordedMetadata>.Success>(), $"{loaded}");
    Assert.That(
      ((EffResult<RecordedMetadata>.Success)loaded).Value.OwnedNamespaces["k"].ObjectId,
      Is.EqualTo("42")
    );
    Assert.That(Rows("metadata"), Is.EqualTo(1));
  }

  [Test]
  public async Task AContextThatDoesntMapTheStateTable_IsRefusedBeforeTheRun_WithTheOneLineFix()
  {
    using var host = Host<StatelessDbContext>(
      o => new StatelessDbContext(o),
      b =>
        b.UseCacheStorage(c => c.Json().AtPath(Path.Combine(_dir, "cache.json")))
          .UseRecordedMetadataStorage(m =>
            m.Json().Using<StatelessDbContext>().EFCoreDocument("metadata")
          )
    );

    var result = await host.GetRequiredService<IFlowthruService>().RunAsync("main");

    Assert.That(result.IsSuccess, Is.False);
    Assert.That(result.ToString(), Does.Contain("modelBuilder.AddFlowthruState()"));
    Assert.That(File.Exists(Path.Combine(_dir, "output.json")), Is.False);
    Assert.That(
      _file.Count("SELECT count(*) FROM sqlite_master WHERE type = 'table'"),
      Is.Zero,
      "nothing was created"
    );
  }

  [Test]
  public void TheInMemoryProvider_IsRefused_BecauseItKeepsNothing()
  {
    var factory = new OptionsFactory<StateDbContext>(
      new DbContextOptionsBuilder<StateDbContext>()
        .UseInMemoryDatabase($"state-{Guid.NewGuid():N}")
        .Options,
      o => new StateDbContext(o)
    );

    var store = (ISupportsStateStoreCheck)DocumentStores.Over(factory);

    Assert.That(store.CheckStateStore().Single(), Does.Contain("InMemory"));
    Assert.That(store, Is.Not.InstanceOf<ISupportsProvisioning>());
  }

  [Test]
  public void AContextWithoutMigrations_HasItsStateTableProvisionedByFlowthru()
  {
    var store = DocumentStores.Over(_file.Factory<StateDbContext>(o => new StateDbContext(o)));

    Assert.That(store, Is.InstanceOf<ISupportsProvisioning>());
    Assert.That(((ISupportsProvisioning)store).Namespace, Is.Null, "SQLite has none to own");
    Assert.That(((ISupportsStateStoreCheck)store).CheckStateStore(), Is.Empty);
  }

  [Test]
  public void AContextWhoseMigrationsCreateTheStateTable_OwnsIt()
  {
    var store = DocumentStores.Over(
      _file.Factory<MigratedStateDbContext>(o => new MigratedStateDbContext(o))
    );

    Assert.That(store, Is.Not.InstanceOf<ISupportsProvisioning>());
    Assert.That(((ISupportsStateStoreCheck)store).CheckStateStore(), Is.Empty);
  }

  [Test]
  public void AContextWhoseMigrationsDontCreateTheStateTable_IsRefused_AskingForAMigration()
  {
    var store = DocumentStores.Over(
      _file.Factory<UnmigratedStateDbContext>(o => new UnmigratedStateDbContext(o))
    );

    Assert.That(store, Is.Not.InstanceOf<ISupportsProvisioning>());
    Assert.That(
      ((ISupportsStateStoreCheck)store).CheckStateStore().Single(),
      Does.Contain("dotnet ef migrations add")
    );
  }

  [Test]
  public async Task AFreshDatabase_HoldsNoDocument_AndNoLock()
  {
    var store = DocumentStores.Over(_file.Factory<StateDbContext>(o => new StateDbContext(o)));

    var exists = await store.Exists().Run();
    Assert.That(((EffResult<bool>.Success)exists).Value, Is.False);
    var read = await ((ISupportsStateLock)store).ReadLock().Run();
    Assert.That(((EffResult<StateLockRecord?>.Success)read).Value, Is.Null);
  }

  /// <summary>
  /// SQLite reports a writer it gave up waiting for as busy, which it doesn't
  /// mark transient. The store runs the operation again, so a save that meets
  /// another connection's write lock lands once that lock is released.
  /// </summary>
  [Test]
  public async Task AWriteThatFindsSqliteBusy_RunsAgain_AndLandsOnceTheLockIsReleased()
  {
    DocumentStores.Provisioned(_file);
    var impatient = new DbContextOptionsBuilder<StateDbContext>()
      .UseSqlite($"{_file.ConnectionString};Default Timeout=1")
      .Options;
    var store = DocumentStores.Over(
      new OptionsFactory<StateDbContext>(impatient, o => new StateDbContext(o))
    );
    await using var other = new SqliteConnection(_file.ConnectionString);
    await other.OpenAsync();
    await using (var begin = other.CreateCommand())
    {
      begin.CommandText = "BEGIN EXCLUSIVE";
      await begin.ExecuteNonQueryAsync();
    }

    var write = store.WriteStream(new MemoryStream("{}"u8.ToArray())).Run();
    await Task.Delay(TimeSpan.FromSeconds(2.5));
    Assert.That(write.IsCompleted, Is.False, "the write waits out the other writer");
    await using (var commit = other.CreateCommand())
    {
      commit.CommandText = "COMMIT";
      await commit.ExecuteNonQueryAsync();
    }

    var saved = await write;
    Assert.That(saved, Is.InstanceOf<EffResult<FlowUnit>.Success>(), $"{saved}");
    Assert.That(Rows("metadata"), Is.EqualTo(1));
  }

  [TestCase(new byte[] { 0x7b, 0xff, 0xfe, 0x7d }, "aren't valid UTF-8", TestName = "{m}(NotUtf8)")]
  [TestCase(new byte[] { 0x7b, 0x00, 0x7d }, "contain a NUL", TestName = "{m}(ContainsNul)")]
  public async Task AWriteOfBytesTheRowCantKeep_FailsNamingTheDocument_AndKeepsWhatItHeld(
    byte[] payload,
    string problem
  )
  {
    var store = DocumentStores.Provisioned(_file);
    var held = await store.WriteStream(new MemoryStream("{}"u8.ToArray())).Run();
    Assert.That(held, Is.InstanceOf<EffResult<FlowUnit>.Success>(), $"{held}");

    var refused = await store.WriteStream(new MemoryStream(payload)).Run();

    Assert.That(refused, Is.InstanceOf<EffResult<FlowUnit>.Failure>());
    var message = ((EffResult<FlowUnit>.Failure)refused).Error.Message;
    Assert.That(message, Does.Contain("/metadata"));
    Assert.That(message, Does.Contain(problem));
    Assert.That(await ReadText(store), Is.EqualTo("{}"));
  }

  [Test]
  public async Task UnicodeText_AndAByteOrderMark_ReadBackAsWritten()
  {
    var store = DocumentStores.Provisioned(_file);
    byte[] payload = [0xef, 0xbb, 0xbf, .. "{\"name\":\"Ünïcödé ✓ 𝄞\"}"u8];

    var written = await store.WriteStream(new MemoryStream(payload)).Run();

    Assert.That(written, Is.InstanceOf<EffResult<FlowUnit>.Success>(), $"{written}");
    var read = await store.ReadStream().Run();
    using var stream = ((EffResult<Stream>.Success)read).Value;
    using var bytes = new MemoryStream();
    await stream.CopyToAsync(bytes);
    Assert.That(bytes.ToArray(), Is.EqualTo(payload));
  }

  private static async Task<string> ReadText(IStorageMedium store)
  {
    var read = await store.ReadStream().Run();
    Assert.That(read, Is.InstanceOf<EffResult<Stream>.Success>(), $"{read}");
    using var reader = new StreamReader(((EffResult<Stream>.Success)read).Value);
    return await reader.ReadToEndAsync();
  }

  [Test]
  public async Task ADryRun_CreatesNoStateTable()
  {
    using var host = StateInDatabase();

    await host.GetRequiredService<IFlowthruService>()
      .RunAsync("main", new ExecutionOptions { DryRun = DryRunOption.On });

    Assert.That(
      _file.Count("SELECT count(*) FROM sqlite_master WHERE name = 'flowthru_state'"),
      Is.Zero
    );
  }

  [Test]
  public void TheKey_IsConfigurable_AndBoundedSoItsLockKeyFits()
  {
    var medium = new EFCoreDocumentMedium<StateDbContext>("metadata").WithValues(
      new Dictionary<string, string> { ["Key"] = "prod/metadata" }
    );

    Assert.That(medium.Key, Is.EqualTo("prod/metadata"));
    Assert.Throws<ArgumentException>(
      () =>
        _ = new EFCoreDocumentMedium<StateDbContext>(
          new string('k', FlowthruStateDocument.MaxKeyLength)
        )
    );
  }
}
