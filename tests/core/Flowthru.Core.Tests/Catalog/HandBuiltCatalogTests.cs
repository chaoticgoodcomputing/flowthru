using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;
using Flowthru.Data.Storage;
using Flowthru.Flow;
using Flowthru.Hosting;
using Flowthru.Prelude;
using Flowthru.Validation.PreFlight;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Flowthru.Core.Tests.Catalog;

/// <summary>
/// Catalogs and items built outside a host: <c>catalog.WithBindingContext(…)</c>
/// gives a hand-built catalog the data root, services and configuration a
/// registered one gets; <c>ItemFactory.Bind(…)</c> binds a standalone anchor;
/// <c>item.WithChecks(…)</c> declares built-ins on a catalog-free item.
/// </summary>
[TestFixture]
[Category("Catalog")]
public class HandBuiltCatalogTests
{
  private string _root = null!;

  [SetUp]
  public void SetUp()
  {
    _root = Path.Combine(Path.GetTempPath(), "flowthru-handbuilt-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(_root);
  }

  [TearDown]
  public void TearDown()
  {
    if (Directory.Exists(_root))
      Directory.Delete(_root, recursive: true);
  }

  public sealed class ShardCatalog : CatalogAbstract
  {
    public IItem<string> Notes =>
      Declare(Item.Of<string>("Notes").Bind(b => b.Text().AtPath("_03_Primary/notes.txt")));

    public IItem<int> Seed =>
      Declare(Item.Of<int>("Seed").Bind(b => b.Using<SeedService>().Read(s => s.Value)));
  }

  // ── catalog.WithBindingContext ────────────────────────────────────────

  [Test]
  public async Task WithBindingContext_ResolvesRelativePathsAgainstTheDataRoot()
  {
    var catalog = new ShardCatalog().WithBindingContext(new BindingContext(dataRoot: _root));

    await catalog.Notes.Save("hello").Run();

    Assert.That(
      File.ReadAllText(Path.Combine(_root, "_03_Primary", "notes.txt")),
      Is.EqualTo("hello")
    );
  }

  [Test]
  public void TheHost_RefusesACatalogWithAHandGivenContext()
  {
    var services = new ServiceCollection();
    services.AddFlowthru(b =>
      b.RegisterCatalog(_ =>
        new ShardCatalog().WithBindingContext(new BindingContext(dataRoot: _root))
      )
    );
    using var sp = services.BuildServiceProvider();

    var thrown = Assert.Throws<InvalidOperationException>(
      () => sp.GetRequiredService<ShardCatalog>()
    );
    Assert.That(thrown!.Message, Does.Contain("WithBindingContext"));
  }

  [Test]
  public async Task WithBindingContext_BindsServiceBackedItemsFromTheGivenServices()
  {
    using var services = new ServiceCollection()
      .AddSingleton(new SeedService(7))
      .BuildServiceProvider();
    var catalog = new ShardCatalog().WithBindingContext(new BindingContext(services: services));

    var loaded = await catalog.Seed.Load().Run();

    Assert.That(((EffResult<int>.Success)loaded).Value, Is.EqualTo(7));
  }

  [Test]
  public async Task WithBindingContext_AppliesConfigurationOverrides()
  {
    var configuration = new ConfigurationBuilder()
      .AddInMemoryCollection(
        new Dictionary<string, string?> { ["Flowthru:Catalog:Notes:Path"] = "elsewhere.txt" }
      )
      .Build();
    var catalog = new ShardCatalog().WithBindingContext(
      new BindingContext(configuration: configuration, dataRoot: _root)
    );

    await catalog.Notes.Save("moved").Run();

    Assert.That(File.ReadAllText(Path.Combine(_root, "elsewhere.txt")), Is.EqualTo("moved"));
  }

  [Test]
  public void WithBindingContext_AfterAnItemIsDeclared_Throws()
  {
    var catalog = new ShardCatalog();
    _ = catalog.Notes;

    var ex = Assert.Throws<InvalidOperationException>(
      () => catalog.WithBindingContext(new BindingContext(dataRoot: _root))
    );
    Assert.That(ex!.Message, Does.Contain("already declared"));
  }

  // ── ItemFactory.Bind ──────────────────────────────────────────────────

  [Test]
  public async Task ItemFactoryBind_BindsAStandaloneAnchorAgainstTheContext()
  {
    var item = ItemFactory.Bind(
      Item.Of<string>("Notes").CheckExists().Bind(b => b.Text().AtPath("notes.txt")),
      new BindingContext(dataRoot: _root)
    );

    await item.Save("standalone").Run();

    Assert.That(File.ReadAllText(Path.Combine(_root, "notes.txt")), Is.EqualTo("standalone"));
    Assert.That(item.Label, Is.EqualTo("Notes"));
    Assert.That(
      ((IHasBuiltinChecks)item).Builtins.Select(b => b.Label),
      Is.EqualTo(new[] { BuiltinChecks.ShouldExist })
    );
  }

  [Test]
  public async Task ItemFactoryBind_WithoutABinding_IsInMemory()
  {
    var item = ItemFactory.Bind(Item.Of<int>("Answer"));

    await item.Save(42).Run();
    var loaded = await item.Load().Run();

    Assert.That(((EffResult<int>.Success)loaded).Value, Is.EqualTo(42));
  }

  // ── item.WithChecks on catalog-free items ─────────────────────────────

  [Test]
  public async Task WithChecks_OnAFactoryItem_RunsTheDeclaredBuiltinAtPreFlight()
  {
    var input = ItemFactory.Singleton.Memory<int>("input").WithChecks(c => c.CheckExists());
    var output = ItemFactory.Singleton.Memory<int>("output");
    var flow = FlowBuilder.CreateFlow(
      "missing",
      b => b.AddStep<int, int>("noop", x => x, input, output)
    );

    var inner = await PreFlight(flow);

    Assert.That(
      inner.IsValid,
      Is.False,
      "The declared CheckExists should catch the missing input."
    );
  }

  [Test]
  public async Task WithoutChecks_AFactoryItemRunsNoBuiltins()
  {
    var input = ItemFactory.Singleton.Memory<int>("input");
    var output = ItemFactory.Singleton.Memory<int>("output");
    var flow = FlowBuilder.CreateFlow(
      "missing",
      b => b.AddStep<int, int>("noop", x => x, input, output)
    );

    var inner = await PreFlight(flow);

    Assert.That(inner.IsValid, Is.True);
  }

  [Test]
  public async Task WithChecks_OnAConstructedItem_RunsTheDeclaredBuiltinAtPreFlight()
  {
    var input = new Item<int>("input", new MemoryStorageAdapter<int>()).WithChecks(c =>
      c.CheckExists()
    );
    var output = ItemFactory.Singleton.Memory<int>("output");
    var flow = FlowBuilder.CreateFlow(
      "missing",
      b => b.AddStep<int, int>("noop", x => x, input, output)
    );

    var inner = await PreFlight(flow);

    Assert.That(inner.IsValid, Is.False);
  }

  [Test]
  public void WithChecks_KeepsTheAdapterAndAddsChecks()
  {
    var source = (Item<int>)ItemFactory.Singleton.Memory<int>("input");

    var checkedItem =
      (Item<int>)
        source.WithChecks(c =>
          c.CheckExists()
            .CheckConformsToSchema()
            .Check(condition: v => v > 0, label: "should be positive")
        );

    Assert.That(checkedItem.Storage, Is.SameAs(source.Storage));
    Assert.That(
      checkedItem.Builtins.Select(b => b.Label),
      Is.EqualTo(new[] { BuiltinChecks.ShouldExist, BuiltinChecks.ShouldConformToSchema })
    );
    Assert.That(checkedItem.Checks.Count, Is.EqualTo(1));
    Assert.That(source.Builtins, Is.Empty, "The source item is unchanged.");
  }

  [Test]
  public void WithChecks_DeclaringABinding_Throws()
  {
    var source = ItemFactory.Singleton.Memory<int>("input");

    Assert.Throws<InvalidOperationException>(
      () => source.WithChecks(c => c.CheckExists().Bind(b => b.Memory()))
    );
  }

  private static async Task<Validated<PreFlightError, FlowUnit>> PreFlight(BuiltFlow flow)
  {
    var result = await PreFlightPipeline.Run(flow).Run();
    return ((EffResult<Validated<PreFlightError, FlowUnit>>.Success)result).Value;
  }
}
