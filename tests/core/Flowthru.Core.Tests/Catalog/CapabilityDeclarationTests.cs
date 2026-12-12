using Flowthru.Data.Catalog;
using Flowthru.Data.Schema;
using Flowthru.Prelude;
using Flowthru.Tests.Kits.Catalog;
using Microsoft.Extensions.Configuration;

namespace Flowthru.Core.Tests.Catalog;

/// <summary>
/// Capability opt-ins at run time: <c>Declare</c> keeps the views the opt-ins
/// build for the selected environment's binding, after configuration
/// overrides, and <c>.AsStream()</c> reads through them.
/// </summary>
[TestFixture]
public class CapabilityDeclarationTests
{
  private string _root = null!;

  [SetUp]
  public void SetUp()
  {
    _root = Path.Combine(Path.GetTempPath(), "flowthru-capabilities-" + Guid.NewGuid());
    Directory.CreateDirectory(_root);
  }

  [TearDown]
  public void TearDown()
  {
    if (Directory.Exists(_root))
      Directory.Delete(_root, recursive: true);
  }

  public sealed record Order : IStructuredSerializable
  {
    public int Id { get; init; }
  }

  public abstract record Deployment : IClosedEnvironment
  {
    private Deployment() { }

    public sealed record Development : Deployment;

    public sealed record Production : Deployment;
  }

  private sealed class Shop : CatalogAbstract<Deployment>
  {
    public IItem<IEnumerable<Order>> Orders =>
      Declare(
        Item.Of<IEnumerable<Order>>("Orders")
          .Streamable()
          .Staged()
          .Bind(
            (env, b) =>
              env switch
              {
                Deployment.Development => b.Json().OnLocal(LocalRoot.Data).At("dev-orders.json"),
                Deployment.Production => b.Json().OnLocal(LocalRoot.Data).At("prod-orders.json"),
              }
          )
      );

    public IItem<IEnumerable<Order>> Plain =>
      Declare(
        Item.Of<IEnumerable<Order>>("Plain")
          .Bind(b => b.Json().OnLocal(LocalRoot.Data).At("plain.json"))
      );
  }

  private Shop Catalog(Deployment environment, IConfiguration? configuration = null)
  {
    var catalog = new Shop().WithBindingContext(
      new BindingContext(configuration: configuration).WithRoot(LocalRoot.Data, _root)
    );
    catalog.SelectEnvironment(environment);
    return catalog;
  }

  private async Task Write(string file, params int[] ids) =>
    await TestItems
      .Bind(
        Item.Of<IEnumerable<Order>>("seed").Bind(b => b.Json().AtPath(Path.Combine(_root, file)))
      )
      .Save(ids.Select(id => new Order { Id = id }))
      .Run();

  private static async Task<List<int>> Stream(IItem<IEnumerable<Order>> item)
  {
    var loaded = await item.AsStream().Load().Run();
    var source = ((EffResult<FlowSource<Order>>.Success)loaded).Value;
    var rows = await source.Compile().Fold(new List<int>(), (acc, o) => [.. acc, o.Id]).Run();
    return ((EffResult<List<int>>.Success)rows).Value;
  }

  [Test]
  public async Task AStreamableItem_StreamsTheSelectedEnvironmentsBinding()
  {
    await Write("dev-orders.json", 1, 2);
    await Write("prod-orders.json", 3);

    Assert.That(
      await Stream(Catalog(new Deployment.Development()).Orders),
      Is.EqualTo(new[] { 1, 2 })
    );
    Assert.That(await Stream(Catalog(new Deployment.Production()).Orders), Is.EqualTo(new[] { 3 }));
  }

  [Test]
  public async Task AStreamableItem_StreamsTheConfiguredLocation()
  {
    await Write("elsewhere.json", 9);
    var configuration = new ConfigurationBuilder()
      .AddInMemoryCollection(
        new Dictionary<string, string?> { ["Flowthru:Catalog:Orders:Path"] = "elsewhere.json" }
      )
      .Build();

    Assert.That(
      await Stream(Catalog(new Deployment.Development(), configuration).Orders),
      Is.EqualTo(new[] { 9 })
    );
  }

  [Test]
  public async Task AStandaloneItem_KeepsItsOptIns()
  {
    await Write("standalone.json", 4, 5);

    var orders = TestItems.Bind(
      Item.Of<IEnumerable<Order>>("Orders")
        .Streamable()
        .Bind(b => b.Json().OnLocal(LocalRoot.Data).At("standalone.json")),
      new BindingContext().WithRoot(LocalRoot.Data, _root)
    );

    Assert.That(await Stream(orders), Is.EqualTo(new[] { 4, 5 }));
  }

  [Test]
  public void AnItemNotDeclaredStreamable_HasNoStreamView()
  {
    var plain = Catalog(new Deployment.Development()).Plain;

    Assert.That(
      () => plain.AsStream(),
      Throws.InvalidOperationException.With.Message.Contain(".Streamable()")
    );
  }

  [Test]
  public void TheAnchor_ListsItsOptInsInOrder()
  {
    var anchor = Item.Of<IEnumerable<Order>>("Orders").Staged().Streamable();

    Assert.That(anchor.Capabilities, Is.EqualTo(new[] { "Staged", "Streamable" }));
  }

  [Test]
  public void AnOptInAfterBind_Throws()
  {
    var bound = Item.Of<IEnumerable<Order>>("Orders")
      .Bind(b => b.Json().OnLocal(LocalRoot.Data).At("o.json"));

    Assert.That(
      () => bound.Streamable(),
      Throws.InvalidOperationException.With.Message.Contain("before .Bind")
    );
  }

  // FT1426 reports these at build time; the runtime guard still has to hold.
#pragma warning disable FT1426
  private sealed class TwiceBound : CatalogAbstract<Deployment>
  {
    public ItemAnchor<IEnumerable<Order>, Deployment> Plain =>
      Item.Of<IEnumerable<Order>>("Plain")
        .Bind(b => b.Json().OnLocal(LocalRoot.Data).At("a.json"))
        .Bind(b => b.Json().OnLocal(LocalRoot.Data).At("b.json"));

    public ItemAnchor<IEnumerable<Order>, Deployment> PerEnvironmentThenPlain =>
      Item.Of<IEnumerable<Order>>("PerEnvironment")
        .Bind((env, b) => b.Json().OnLocal(LocalRoot.Data).At("a.json"))
        .Bind(b => b.Json().OnLocal(LocalRoot.Data).At("b.json"));

    public object Capable =>
      Item.Of<IEnumerable<Order>>("Capable")
        .Streamable()
        .Bind(b => b.Json().OnLocal(LocalRoot.Data).At("a.json"))
        .Bind((env, b) => b.Json().OnLocal(LocalRoot.Data).At("b.json"));
  }
#pragma warning restore FT1426

  [Test]
  public void BindingTwice_Throws_AsStagingTwiceDoes()
  {
    var catalog = new TwiceBound();

    Assert.Multiple(() =>
    {
      Assert.That(
        () => catalog.Plain,
        Throws.InvalidOperationException.With.Message.Contain("'Plain': .Bind(…) is declared twice")
      );
      Assert.That(
        () => catalog.PerEnvironmentThenPlain,
        Throws.InvalidOperationException.With.Message.Contain(".Bind(…) is declared twice")
      );
      Assert.That(
        () => catalog.Capable,
        Throws.InvalidOperationException.With.Message.Contain(".Bind(…) is declared twice")
      );
    });
  }
}
