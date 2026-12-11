using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;
using Flowthru.Data.Storage.EFCore;
using Flowthru.Extensions.EFCore.Tests.Fixtures;
using Flowthru.Hosting;
using Flowthru.Prelude;
using Flowthru.Validation.Runtime;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Flowthru.Extensions.EFCore.Tests;

/// <summary>
/// <c>.Bind(b =&gt; b.Using&lt;TContext&gt;().EFCoreTable())</c> (and
/// <c>EFCoreQuery()</c>, <c>EFCoreEntity()</c>) describe an EF Core item
/// without services; the context factory comes from DI when the catalog binds.
/// </summary>
[TestFixture]
[Category("EFCore")]
public class EFCoreBindingTests
{
  private IDbContextFactory<TestDbContext> _factory = null!;
  private string _dbPath = null!;

  [SetUp]
  public void SetUp()
  {
    (_factory, _dbPath) = TestDbContextFactoryBuilder.Build();
  }

  [TearDown]
  public void TearDown()
  {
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

  public sealed class EFCoreCatalog : CatalogAbstract
  {
    public IItem<IEnumerable<TestEntity>> Items =>
      Declare(
        Item.Of<IEnumerable<TestEntity>>("Items").Bind(b => b.Using<TestDbContext>().EFCoreTable())
      );

    public IItem<IEnumerable<TestEntity>> OrderedItems =>
      Declare(
        Item.Of<IEnumerable<TestEntity>>("OrderedItems")
          .Bind(b =>
            b.Using<TestDbContext>()
              .EFCoreTable()
              .WithQuery(q => q.Where(e => e.Value > 1.0).OrderByDescending(e => e.Id))
          )
      );

    public IItem<IEnumerable<TestEntity>> DeferredItems =>
      Declare(
        Item.Of<IEnumerable<TestEntity>>("DeferredItems")
          .Bind(b => b.Using<TestDbContext>().EFCoreQuery())
      );

    public IItem<IEnumerable<TestEntity>> StagedItems =>
      Declare(
        // A table stages its writes internally; no opt-in asks for it.
        Item.Of<IEnumerable<TestEntity>>("StagedItems")
          .Bind(b => b.Using<TestDbContext>().EFCoreTable())
      );

    public IItem<TestSingletonEntity> Singleton =>
      Declare(
        Item.Of<TestSingletonEntity>("Singleton").Bind(b => b.Using<TestDbContext>().EFCoreEntity())
      );
  }

  private ServiceProvider Host(IConfiguration? configuration = null)
  {
    var services = new ServiceCollection();
    services.AddSingleton(_factory);
    if (configuration is not null)
      services.AddSingleton(configuration);
    services.AddFlowthru(b => b.RegisterCatalog<EFCoreCatalog>());
    return services.BuildServiceProvider();
  }

  private static T Value<T>(EffResult<T> result) => ((EffResult<T>.Success)result).Value;

  // ── Description: inspectable, no services ─────────────────────────────

  [Test]
  public void Description_NamesTheContextFactory_WithoutResolvingIt()
  {
    var binding = Item.Of<IEnumerable<TestEntity>>("Items")
      .Bind(b => b.Using<TestDbContext>().EFCoreTable().AllowEmpty())
      .Binding!;

    Assert.That(binding.Format, Is.EqualTo("efcore-table"));
    Assert.That(binding.Values["AllowEmpty"], Is.EqualTo("true"));
    Assert.That(
      binding.ServiceDependencies,
      Is.EqualTo(new[] { ServiceDependency.Of<IDbContextFactory<TestDbContext>>() })
    );
  }

  [Test]
  public void Descriptions_OfOneContext_ReportEqualDependencies()
  {
    var table = Item.Of<IEnumerable<TestEntity>>("A")
      .Bind(b => b.Using<TestDbContext>().EFCoreTable())
      .Binding!;
    var query = Item.Of<IEnumerable<TestEntity>>("B")
      .Bind(b => b.Using<TestDbContext>().EFCoreQuery())
      .Binding!;
    var entity = Item.Of<TestSingletonEntity>("C")
      .Bind(b => b.Using<TestDbContext>().EFCoreEntity())
      .Binding!;

    Assert.That(query.Format, Is.EqualTo("efcore-query"));
    Assert.That(entity.Format, Is.EqualTo("efcore-entity"));
    Assert.That(query.ServiceDependencies, Is.EqualTo(table.ServiceDependencies));
    Assert.That(entity.ServiceDependencies, Is.EqualTo(table.ServiceDependencies));
  }

  // ── Round trip through a hosted catalog ───────────────────────────────

  [Test]
  public async Task BoundItemsOfOneContext_ShareTheResourceCheckKey()
  {
    // Resource checks are deduplicated on the bindings'
    // ServiceDependencies, so every item bound through one context is
    // affected by one set of resource checks.
    await using var sp = Host();
    var catalog = sp.GetRequiredService<EFCoreCatalog>();

    var table = (Item<IEnumerable<TestEntity>>)catalog.Items;
    var query = (Item<IEnumerable<TestEntity>>)catalog.DeferredItems;

    Assert.That(
      table.BindingDependencies,
      Is.EqualTo(new[] { ServiceDependency.Of<IDbContextFactory<TestDbContext>>() })
    );
    Assert.That(query.BindingDependencies, Is.EqualTo(table.BindingDependencies));
  }

  [Test]
  public async Task Table_RoundTripsThroughTheFactoryFromDI()
  {
    await using var sp = Host();
    var catalog = sp.GetRequiredService<EFCoreCatalog>();

    await catalog
      .Items.Save(
        [
          new TestEntity
          {
            Id = 1,
            Name = "Alice",
            Value = 1.5,
          },
        ]
      )
      .Run();
    var rows = Value(await catalog.Items.Load().Run()).ToList();

    Assert.That(rows.Select(r => r.Name), Is.EqualTo(new[] { "Alice" }));
  }

  [Test]
  public async Task Table_WithQuery_ShapesTheRead()
  {
    await using var sp = Host();
    var catalog = sp.GetRequiredService<EFCoreCatalog>();

    await catalog
      .Items.Save(
        [
          new TestEntity
          {
            Id = 1,
            Name = "low",
            Value = 0.5,
          },
          new TestEntity
          {
            Id = 2,
            Name = "two",
            Value = 2.0,
          },
          new TestEntity
          {
            Id = 3,
            Name = "three",
            Value = 3.0,
          },
        ]
      )
      .Run();
    var rows = Value(await catalog.OrderedItems.Load().Run()).ToList();

    Assert.That(rows.Select(r => r.Name), Is.EqualTo(new[] { "three", "two" }));
  }

  [Test]
  public async Task Query_LoadsADeferredHandle()
  {
    await using var sp = Host();
    var catalog = sp.GetRequiredService<EFCoreCatalog>();

    await catalog
      .Items.Save(
        [
          new TestEntity
          {
            Id = 7,
            Name = "seven",
            Value = 7.0,
          },
        ]
      )
      .Run();
    var loaded = Value(await catalog.DeferredItems.Load().Run());

    Assert.That(loaded, Is.InstanceOf<DbQuery<TestEntity>>());
    Assert.That(loaded.Single().Name, Is.EqualTo("seven"));
  }

  // ── Capabilities ───────────────────────────────────────────────────────

  [TestCase(typeof(EFCoreTableBinding<TestEntity, TestDbContext>))]
  [TestCase(typeof(EFCoreQueryBinding<TestEntity, TestDbContext>))]
  public void EveryTableBinding_StagesItsWrites_ButDoesntStream(Type binding)
  {
    Assert.That(typeof(IStagedWriteBinding<IEnumerable<TestEntity>>).IsAssignableFrom(binding));
    Assert.That(typeof(IStagingMedium).IsAssignableFrom(binding));
    Assert.That(typeof(IStreamableBinding<TestEntity>).IsAssignableFrom(binding), Is.False);
    Assert.That(typeof(IByteAddressableBinding).IsAssignableFrom(binding), Is.False);
  }

  [Test]
  public void TheEntityBinding_StagesItsWrites()
  {
    Assert.That(
      typeof(IStagedWriteBinding<TestSingletonEntity>).IsAssignableFrom(
        typeof(EFCoreEntityBinding<TestSingletonEntity, TestDbContext>)
      )
    );
  }

  [Test]
  public async Task AStagedItem_RoundTripsThroughItsStagedWrite()
  {
    await using var sp = Host();
    var catalog = sp.GetRequiredService<EFCoreCatalog>();

    await catalog
      .StagedItems.Save(
        new[]
        {
          new TestEntity
          {
            Id = 3,
            Name = "three",
            Value = 3.0,
          },
        }
      )
      .Run();

    Assert.That(Value(await catalog.StagedItems.Load().Run()).Single().Name, Is.EqualTo("three"));
  }

  [Test]
  public void TheStagedWrite_IsTheTablesAdapter()
  {
    using var sp = Host();
    var binding =
      (EFCoreTableBinding<TestEntity, TestDbContext>)
        Item.Of<IEnumerable<TestEntity>>("Items")
          .Bind(b => b.Using<TestDbContext>().EFCoreTable())
          .Binding!;

    var staged = binding.CreateStagedWrite(new BindingContext(services: sp).ForItem("Items"));

    Assert.That(staged, Is.InstanceOf<EFCoreStorageAdapter<TestEntity>>());
  }

  [Test]
  public async Task Entity_RoundTripsASingleRow()
  {
    await using var sp = Host();
    var catalog = sp.GetRequiredService<EFCoreCatalog>();

    await catalog.Singleton.Save(new TestSingletonEntity { Id = 1, Description = "model" }).Run();
    var loaded = Value(await catalog.Singleton.Load().Run());

    Assert.That(loaded.Description, Is.EqualTo("model"));
  }

  [Test]
  public async Task WithSave_ReplacesTheDefaultWrite()
  {
    var saved = new List<int>();
    var binding = Item.Of<IEnumerable<TestEntity>>("Items")
      .Bind(b =>
        b.Using<TestDbContext>()
          .EFCoreTable()
          .WithSave(
            (db, rows, ct) =>
            {
              saved.AddRange(rows.Select(r => r.Id));
              return Task.CompletedTask;
            }
          )
      )
      .Binding!;
    var services = new ServiceCollection().AddSingleton(_factory).BuildServiceProvider();

    var adapter = binding.CreateAdapter(new BindingContext(services: services));
    await adapter
      .Save(
        [
          new TestEntity
          {
            Id = 4,
            Name = "x",
            Value = 0,
          },
        ]
      )
      .Run();

    Assert.That(saved, Is.EqualTo(new[] { 4 }));
  }

  [Test]
  public void WithSave_DeclaresItsWriteMode_SoAutoChecksRunAfterAMergingWrite()
  {
    static Task Upsert(TestDbContext db, IEnumerable<TestEntity> rows, CancellationToken ct) =>
      Task.CompletedTask;
    var replacing = Item.Of<IEnumerable<TestEntity>>("Items")
      .Bind(b => b.Using<TestDbContext>().EFCoreTable().WithSave(Upsert))
      .Binding!;
    var merging = Item.Of<IEnumerable<TestEntity>>("Items")
      .Bind(b => b.Using<TestDbContext>().EFCoreQuery().WithSave(Upsert, WriteMode.Merge))
      .Binding!;
    var appending = Item.Of<TestSingletonEntity>("Singleton")
      .Bind(b =>
        b.Using<TestDbContext>()
          .EFCoreEntity()
          .WithSave((db, row, ct) => Task.CompletedTask, WriteMode.Append)
      )
      .Binding!;

    Assert.That(replacing.Traits.WriteMode, Is.EqualTo(WriteMode.Overwrite));
    Assert.That(merging.Traits.WriteMode, Is.EqualTo(WriteMode.Merge));
    Assert.That(appending.Traits.WriteMode, Is.EqualTo(WriteMode.Append));
    Assert.That(
      CheckTimings.Resolve(CheckKind.Row, CheckAt.Auto, new ItemRole.Written(), merging.Traits).At,
      Is.EqualTo(CheckAt.BeforeWrite | CheckAt.AfterWrite)
    );
  }

  [Test]
  public async Task WithSave_TakesASaveThatCarriesItsWriteMode()
  {
    var written = new List<int>();
    var merge = new EFCoreSave<TestDbContext, IEnumerable<TestEntity>>(
      (db, rows, ct) =>
      {
        written.AddRange(rows.Select(r => r.Id));
        return Task.CompletedTask;
      },
      WriteMode.Merge
    );
    var binding = Item.Of<IEnumerable<TestEntity>>("Items")
      .Bind(b => b.Using<TestDbContext>().EFCoreTable().WithSave(merge))
      .Binding!;

    Assert.That(binding.Traits.WriteMode, Is.EqualTo(WriteMode.Merge));

    var (factory, dbPath) = TestDbContextFactoryBuilder.Build();
    try
    {
      var item = BoundEFCoreItem.Table<TestEntity, TestDbContext>(
        "Items",
        factory,
        t => t.WithSave(merge)
      );
      await item.Save(
          [
            new TestEntity
            {
              Id = 7,
              Name = "x",
              Value = 0,
            },
          ]
        )
        .Run();
      Assert.That(written, Is.EqualTo(new[] { 7 }));
    }
    finally
    {
      Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
      File.Delete(dbPath);
    }
  }

  // ── Configuration and failure modes ───────────────────────────────────

  [Test]
  public void ConfiguredAllowEmpty_OverridesTheCode()
  {
    var configuration = new ConfigurationBuilder()
      .AddInMemoryCollection(
        new Dictionary<string, string?> { ["Flowthru:Catalog:Items:AllowEmpty"] = "true" }
      )
      .Build();
    var binding = Item.Of<IEnumerable<TestEntity>>("Items")
      .Bind(b => b.Using<TestDbContext>().EFCoreTable())
      .Binding!;

    var resolved = new BindingContext(configuration: configuration).Resolve("Items", binding);

    Assert.That(((EFCoreTableBinding<TestEntity, TestDbContext>)resolved).AllowEmptyData, Is.True);
  }

  [Test]
  public void ConfiguredAllowEmpty_Malformed_NamesTheKey()
  {
    var binding = Item.Of<IEnumerable<TestEntity>>("Items")
      .Bind(b => b.Using<TestDbContext>().EFCoreTable())
      .Binding!;

    Assert.That(
      () => binding.WithValues(new Dictionary<string, string> { ["AllowEmpty"] = "maybe" }),
      Throws.InvalidOperationException.With.Message.Contain("AllowEmpty")
    );
  }

  [Test]
  public void CreateAdapter_WithoutARegisteredFactory_SaysHowToRegisterIt()
  {
    var binding = Item.Of<IEnumerable<TestEntity>>("Items")
      .Bind(b => b.Using<TestDbContext>().EFCoreTable())
      .Binding!;
    var services = new ServiceCollection().BuildServiceProvider();

    Assert.That(
      () => binding.CreateAdapter(new BindingContext(services: services).ForItem("Items")),
      Throws
        .InvalidOperationException.With.Message.Contain("AddDbContextFactory")
        .And.Message.Contain("Items")
    );
  }

  [Test]
  public void CreateAdapter_WithoutHostServices_Fails()
  {
    var binding = Item.Of<TestSingletonEntity>("Singleton")
      .Bind(b => b.Using<TestDbContext>().EFCoreEntity())
      .Binding!;

    Assert.That(
      () => binding.CreateAdapter(BindingContext.Empty),
      Throws.InvalidOperationException.With.Message.Contain("TestDbContext")
    );
  }
}
