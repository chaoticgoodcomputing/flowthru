using Flowthru.Cli;
using Flowthru.Data.Catalog;
using Flowthru.Data.Storage;
using Flowthru.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Flowthru.Cli.Tests;

/// <summary>
/// <c>flowthru catalog list --env &lt;name&gt;</c> prints every registered
/// catalog's items: type, description, effective binding (naming the
/// configuration key behind each override), constraints, opt-ins and custom
/// metadata, with secrets redacted. It builds no flow and runs nothing.
/// </summary>
[TestFixture]
[NonParallelizable]
public class CatalogListTests
{
  public sealed record Order : Flowthru.Data.Schema.IStructuredSerializable
  {
    public int Id { get; init; }
  }

  public sealed class ShopCatalog : CatalogAbstract<Stage>
  {
    public IItem<IEnumerable<Order>> Orders =>
      Declare(
        Item.Of<IEnumerable<Order>>("Orders")
          .ReadOnly()
          .Bind(
            (env, b) =>
              env switch
              {
                Stage.Development => b.Json().OnLocal(LocalRoot.Data).At("dev/orders.json"),
                Stage.Staging => b.Json().OnLocal(LocalRoot.Data).At("staging/orders.json"),
              }
          )
      );

    public IItem<IEnumerable<Order>> Totals =>
      Declare(
        Item.Of<IEnumerable<Order>>("Totals")
          .Staged()
          .Bind(b => b.Json().OnLocal(LocalRoot.Data).At("totals.json"))
      );

    public IItem<int> Remote => Declare(Item.Of<int>("Remote").Bind(_ => new RemoteBinding()));
  }

  public sealed class BrokenCatalog : CatalogAbstract
  {
    public IItem<int> Fine => Declare(Item.Of<int>("Fine").Bind(b => b.Memory()));

    public IItem<int> Broken => Declare(Item.Of<int>("Broken").Bind(_ => new BrokenBinding()));
  }

  private StringWriter _out = null!;
  private StringWriter _err = null!;
  private string _root = null!;

  [OneTimeSetUp]
  public void Document() =>
    // What the catalog generator registers from the property's doc comment.
    CatalogItemMetadata.Register(
      typeof(ShopCatalog),
      nameof(ShopCatalog.Orders),
      "Orders placed in the shop.",
      new Dictionary<string, string> { ["grain"] = "one row per order" }
    );

  [SetUp]
  public void Capture()
  {
    _out = new StringWriter();
    _err = new StringWriter();
    Console.SetOut(_out);
    Console.SetError(_err);
    _root = Path.Combine(Path.GetTempPath(), "flowthru-catalog-list-" + Guid.NewGuid());
  }

  [TearDown]
  public void Release()
  {
    Console.SetOut(new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true });
    Console.SetError(new StreamWriter(Console.OpenStandardError()) { AutoFlush = true });
    _out.Dispose();
    _err.Dispose();
  }

  private Task<int> Run(string[] args, Dictionary<string, string?>? configuration = null) =>
    FlowthruCli.RunStandaloneAsync(
      args,
      (services, environment) =>
        services.AddFlowthru(b =>
        {
          b.UseConfiguration(
            new ConfigurationBuilder()
              .AddInMemoryCollection(configuration ?? new Dictionary<string, string?>())
              .Build()
          );
          b.BindRoot(LocalRoot.Data, _root);
          b.RegisterCatalog<ShopCatalog>().SelectEnvironment(environment);
        })
    );

  [Test]
  public void CatalogList_ParsesAsItsOwnCommand()
  {
    var parsed = ArgumentParser.Parse(["catalog", "list", "--env", "Staging"]);

    Assert.That(parsed.ListCatalog, Is.True);
    Assert.That(parsed.ListCatalogChecks, Is.False);
  }

  [TestCase("catalog")]
  [TestCase("catalog", "lsit")]
  public async Task Catalog_WithoutListOrChecks_IsAUsageError(params string[] args)
  {
    var exit = await Run(args);

    Assert.That(exit, Is.EqualTo(2));
    Assert.That(_err.ToString(), Does.Contain("`catalog list`").And.Contain("`catalog checks`"));
  }

  [Test]
  public async Task CatalogList_PrintsEachItemsBindingInTheEnvironment_AndNoMatrix()
  {
    var exit = await Run(["catalog", "list", "--env", "Staging"]);

    Assert.That(exit, Is.EqualTo(0), () => _err.ToString());
    var text = _out.ToString();
    Assert.That(text, Does.Contain("Catalog 'ShopCatalog', environment Staging (3 items)"));
    Assert.That(text, Does.Contain("  Orders: IEnumerable<Order>"));
    Assert.That(text, Does.Contain("    Orders placed in the shop."));
    Assert.That(text, Does.Contain("    binding      json on local"));
    Assert.That(text, Does.Contain($"Root  Data = {_root}{Environment.NewLine}"));
    Assert.That(text, Does.Contain("Path  staging/orders.json"));
    Assert.That(text, Does.Contain("    constraints  read-only"));
    Assert.That(text, Does.Contain("    metadata     grain = one row per order"));
    Assert.That(text, Does.Contain("    declared     staged"));
    Assert.That(text, Does.Contain("    staging      Totals.Staging, json on local"));
    Assert.That(text, Does.Not.Contain("Check timings"));
  }

  [Test]
  public async Task CatalogList_NamesTheConfigurationKeyBehindAnOverride_AndOnesThatReachNothing()
  {
    var exit = await Run(
      ["catalog", "list"],
      new()
      {
        ["Flowthru:Catalog:Orders:Path"] = "srv/orders.json",
        ["Flowthru:Catalog:Orders:Pth"] = "srv/typo.json",
        ["Flowthru:Catalog:Ordres:Path"] = "srv/label-typo.json",
      }
    );

    Assert.That(exit, Is.EqualTo(0), () => _err.ToString());
    var text = _out.ToString();
    Assert.That(text, Does.Contain("Path  srv/orders.json  ← Flowthru:Catalog:Orders:Path"));
    Assert.That(
      text,
      Does.Contain("⚠ Flowthru:Catalog:Orders:Pth reaches nothing: the binding reads Root, Path")
    );
    Assert.That(
      text,
      Does.Contain(
        "⚠ Flowthru:Catalog:Ordres reaches nothing: no item of a registered catalog is "
          + "labelled 'Ordres'. Did you mean 'Orders'?"
      )
    );
    Assert.That(text, Does.Not.Contain("typo.json"), "an ignored key's value isn't printed");
  }

  [Test]
  public async Task CatalogList_ShowsTheDirectoryConfigurationMovedARootTo()
  {
    var moved = Path.Combine(_root, "moved");
    var exit = await Run(["catalog", "list"], new() { ["Flowthru:Roots:Data"] = moved });

    Assert.That(exit, Is.EqualTo(0), () => _err.ToString());
    Assert.That(_out.ToString(), Does.Contain($"Root  Data = {moved}  (← Flowthru:Roots:Data)"));
  }

  [Test]
  public async Task CatalogList_NeverPrintsASecret()
  {
    var exit = await Run(
      ["catalog", "list"],
      new() { ["Flowthru:Catalog:Remote:Endpoint"] = "https://svc:hunter2@api.example/v1?sig=zz9" }
    );

    Assert.That(exit, Is.EqualTo(0), () => _err.ToString());
    var text = _out.ToString();
    Assert.That(text, Does.Contain("Password    [redacted]"));
    Assert.That(text, Does.Contain("Connection  [redacted]"));
    Assert.That(
      text,
      Does.Contain(
        "Endpoint    https://[redacted]@api.example/v1?[redacted]  ← Flowthru:Catalog:Remote:Endpoint"
      )
    );
    Assert.That(
      text + _err,
      Does.Not.Contain("s3cr3t").And.Not.Contain("hunter2").And.Not.Contain("zz9")
    );
  }

  [Test]
  public async Task CatalogList_ListsTheRest_WhenAnItemCantBeBound_AndExitsOne()
  {
    var exit = await FlowthruCli.RunStandaloneAsync(
      ["catalog", "list"],
      services => services.AddFlowthru(b => b.RegisterCatalog(_ => new BrokenCatalog()))
    );

    Assert.That(exit, Is.EqualTo(1));
    var text = _out.ToString();
    Assert.That(text, Does.Contain("  Fine: Int32"));
    Assert.That(text, Does.Contain("  Broken: Int32"));
    Assert.That(text, Does.Contain("✗ couldn't be bound: no warehouse here"));
    Assert.That(_err.ToString(), Does.Contain("1 catalog or item couldn't be bound"));
  }

  // ── Bindings ───────────────────────────────────────────────────────────

  private sealed record RemoteBinding : IBinding<int>
  {
    public string Format => "remote";

    public IReadOnlyDictionary<string, string> Values { get; init; } =
      new Dictionary<string, string>
      {
        ["Password"] = "s3cr3t",
        ["Connection"] = "Host=db;Password=s3cr3t",
        ["Endpoint"] = "https://api.example/v1",
      };

    public IReadOnlyList<string> AcceptedKeys => [.. Values.Keys];

    public IBinding<int> WithValues(IReadOnlyDictionary<string, string> values) =>
      this with
      {
        Values = Values.ToDictionary(v => v.Key, v => values.GetValueOrDefault(v.Key, v.Value)),
      };

    public IReadOnlyList<Flowthru.Validation.Runtime.ServiceDependency> ServiceDependencies => [];

    public IReadOnlyList<Flowthru.Data.Quality.ResourceCheck> ResourceChecks => [];

    public Flowthru.Data.Quality.StructuralChecks<int> StructuralChecks =>
      Flowthru.Data.Quality.StructuralChecks<int>.Standard;

    public BindingTraits Traits => BindingTraits.Default;

    public IStorageAdapter<int> CreateAdapter(BindingContext context) =>
      new MemoryStorageAdapter<int>();
  }

  private sealed record BrokenBinding : IBinding<int>
  {
    public string Format => "warehouse";

    public IReadOnlyDictionary<string, string> Values { get; } = new Dictionary<string, string>();

    public IReadOnlyList<string> AcceptedKeys => [];

    public IBinding<int> WithValues(IReadOnlyDictionary<string, string> values) => this;

    public IReadOnlyList<Flowthru.Validation.Runtime.ServiceDependency> ServiceDependencies => [];

    public IReadOnlyList<Flowthru.Data.Quality.ResourceCheck> ResourceChecks => [];

    public Flowthru.Data.Quality.StructuralChecks<int> StructuralChecks =>
      Flowthru.Data.Quality.StructuralChecks<int>.Standard;

    public BindingTraits Traits => BindingTraits.Default;

    public IStorageAdapter<int> CreateAdapter(BindingContext context) =>
      throw new InvalidOperationException("no warehouse here");
  }
}
