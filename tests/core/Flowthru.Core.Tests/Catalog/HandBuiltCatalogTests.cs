using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;
using Flowthru.Data.Storage;
using Flowthru.Flow;
using Flowthru.Hosting;
using Flowthru.Prelude;
using Flowthru.Tests.Kits.Catalog;
using Flowthru.Validation.PreFlight;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Flowthru.Core.Tests.Catalog;

/// <summary>
/// Catalogs built outside a host: <c>catalog.WithBindingContext(…)</c> gives a
/// hand-built catalog the roots, services and configuration a registered
/// one gets. <c>TestItems.Bind(…)</c>, which declares an anchor in a one-item
/// catalog, binds the same way.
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
      Declare(
        Item.Of<string>("Notes")
          .Bind(b => b.Text().OnLocal(LocalRoot.Data).At("_03_Primary/notes.txt"))
      );

    public IItem<int> Seed =>
      Declare(Item.Of<int>("Seed").Bind(b => b.Using<SeedService>().Read(s => s.Value)));
  }

  // ── catalog.WithBindingContext ────────────────────────────────────────

  [Test]
  public async Task WithBindingContext_ResolvesPathsUnderTheRootsItBinds()
  {
    var catalog = new ShardCatalog().WithBindingContext(
      new BindingContext().WithRoot(LocalRoot.Data, _root)
    );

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
        new ShardCatalog().WithBindingContext(new BindingContext().WithRoot(LocalRoot.Data, _root))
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
      new BindingContext(configuration: configuration).WithRoot(LocalRoot.Data, _root)
    );

    await catalog.Notes.Save("moved").Run();

    Assert.That(File.ReadAllText(Path.Combine(_root, "elsewhere.txt")), Is.EqualTo("moved"));
  }

  [Test]
  public void WithBindingContext_AfterAnItemIsDeclared_Throws()
  {
    var catalog = new ShardCatalog().WithBindingContext(
      new BindingContext().WithRoot(LocalRoot.Data, _root)
    );
    _ = catalog.Notes;

    var ex = Assert.Throws<InvalidOperationException>(
      () => catalog.WithBindingContext(new BindingContext().WithRoot(LocalRoot.Data, _root))
    );
    Assert.That(ex!.Message, Does.Contain("already declared"));
  }

  // ── TestItems.Bind ──────────────────────────────────────────────────

  [Test]
  public async Task TestItemsBind_BindsAStandaloneAnchorAgainstTheContext()
  {
    var item = TestItems.Bind(
      Item.Of<string>("Notes").Bind(b => b.Text().OnLocal(LocalRoot.Data).At("notes.txt")),
      new BindingContext().WithRoot(LocalRoot.Data, _root)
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
  public async Task TestItemsBind_WithoutABinding_IsInMemory()
  {
    var item = TestItems.Bind(Item.Of<int>("Answer"));

    await item.Save(42).Run();
    var loaded = await item.Load().Run();

    Assert.That(((EffResult<int>.Success)loaded).Value, Is.EqualTo(42));
  }

  // ── Built-ins on a standalone item ──────────────────────────────────────

  [Test]
  public async Task AStandaloneItemDeclaringNoChecks_StillChecksItExists_AtPreFlight()
  {
    var input = TestItems.Bind(Item.Of<int>("input").Bind(b => b.Memory()));
    var output = TestItems.Memory<int>("output");
    var flow = FlowBuilder.CreateFlow(
      "missing",
      b => b.AddStep<int, int>("noop", x => x, input, output)
    );

    var inner = await PreFlight(flow);

    Assert.That(
      inner.IsValid,
      Is.False,
      "The default should-exist check should catch the missing input."
    );
  }

  [Test]
  public async Task AStandaloneItemOptedOutOfCheckExists_RunsNoBuiltins()
  {
    var input = TestItems.Bind(Item.Of<int>("input").WithoutCheckExists().Bind(b => b.Memory()));
    var output = TestItems.Memory<int>("output");
    var flow = FlowBuilder.CreateFlow(
      "missing",
      b => b.AddStep<int, int>("noop", x => x, input, output)
    );

    var inner = await PreFlight(flow);

    Assert.That(inner.IsValid, Is.True);
  }

  private static async Task<Validated<PreFlightError, FlowUnit>> PreFlight(BuiltFlow flow)
  {
    var result = await PreFlightPipeline.Run(flow).Run();
    return ((EffResult<Validated<PreFlightError, FlowUnit>>.Success)result).Value;
  }
}
