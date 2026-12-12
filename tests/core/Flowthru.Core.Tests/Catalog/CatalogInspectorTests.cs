using Flowthru.Caching;
using Flowthru.Data.Catalog;
using Flowthru.Data.Schema;
using Flowthru.Data.Storage;
using Flowthru.Hosting;
using Flowthru.Validation.PreFlight;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Flowthru.Core.Tests.Catalog;

/// <summary>
/// <see cref="CatalogInspector"/>: every registered catalog, state catalogs
/// included, with each item's effective binding in the selected environment,
/// where each value came from, and no secret.
/// </summary>
[TestFixture]
[Category("Catalog")]
public class CatalogInspectorTests
{
  private string _root = null!;

  [SetUp]
  public void SetUp() =>
    _root = Path.Combine(Path.GetTempPath(), "flowthru-inspector-" + Guid.NewGuid());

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

  public sealed class Shop : CatalogAbstract<Deployment>
  {
    public IItem<IEnumerable<Order>> Orders =>
      Declare(
        Item.Of<IEnumerable<Order>>("Orders")
          .ReadOnly()
          .MaxReaders(2)
          .Persistent()
          .Bind(
            (env, b) =>
              env switch
              {
                Deployment.Development => b.Json().OnLocal(LocalRoot.Data).At("dev/orders.json"),
                Deployment.Production => b.Json().OnLocal(LocalRoot.Data).At("prod/orders.json"),
              }
          )
      );

    public IItem<IEnumerable<Order>> Totals =>
      Declare(
        Item.Of<IEnumerable<Order>>("Totals")
          .Staged()
          .Bind(b => b.Json().OnLocal(LocalRoot.Data).At("totals.json"))
      );

    public IItem<IEnumerable<Order>> Scratch =>
      Declare(
        Item.Of<IEnumerable<Order>>("Scratch")
          .Transient()
          .Bind(b => b.Json().OnLocal(LocalRoot.Data).At("s.json"))
      );

    public IItem<int> Counter => Declare(Item.Of<int>("Counter"));

    public IItem<int> Broken => Declare(Item.Of<int>("Broken").Bind(_ => new BrokenBinding()));

    public IItem<int> Remote => Declare(Item.Of<int>("Remote").Bind(_ => new SecretBinding()));
  }

  /// <summary>Flowthru's own state, kept per environment in a catalog.</summary>
  public sealed class StateCatalog : CatalogAbstract<Deployment>
  {
    public IItem<CacheManifest> Cache =>
      Declare(
        Item.Of<CacheManifest>("State.Cache")
          .Bind(
            (env, b) =>
              env switch
              {
                Deployment.Development => b.Json()
                  .OnLocal(LocalRoot.Data)
                  .At(".flowthru/cache.json"),
                Deployment.Production => b.Json().OnLocal(LocalRoot.Data).At("state/cache.json"),
              }
          )
      );
  }

  private IReadOnlyList<CatalogListing> List(
    string environment,
    IDictionary<string, string?>? configuration = null
  )
  {
    var services = new ServiceCollection();
    services.AddFlowthru(b =>
    {
      b.UseConfiguration(
        new ConfigurationBuilder()
          .AddInMemoryCollection(configuration ?? new Dictionary<string, string?>())
          .Build()
      );
      b.BindRoot(LocalRoot.Data, _root);
      b.RegisterCatalog<Shop>().SelectEnvironment(environment);
      b.RegisterCatalog<StateCatalog>().SelectEnvironment(environment);
      b.UseCacheStorage(sp => sp.GetRequiredService<StateCatalog>().Cache);
    });
    return services.BuildServiceProvider().GetRequiredService<CatalogInspector>().List();
  }

  private static ItemListing ItemOf(IReadOnlyList<CatalogListing> listings, string label) =>
    listings.SelectMany(c => c.Items).Single(i => i.Label == label);

  [Test]
  public void List_GivesEveryRegisteredCatalog_StateCatalogsIncluded_InItsEnvironment()
  {
    var listings = List("Production");

    Assert.That(listings.Select(c => c.Label), Is.EqualTo(new[] { "Shop", "StateCatalog" }));
    Assert.That(listings.Select(c => c.Environment), Is.All.EqualTo("Production"));
    Assert.That(
      listings[0].Items.Select(i => i.Label),
      Is.EqualTo(new[] { "Orders", "Totals", "Scratch", "Counter", "Broken", "Remote" })
    );
    Assert.That(ItemOf(listings, "State.Cache").HoldsState, Is.EqualTo("cache manifest"));
    Assert.That(ItemOf(listings, "Orders").HoldsState, Is.Null);
  }

  [Test]
  public void List_GivesTheSelectedEnvironmentsBinding_WithItsRootAndDirectory()
  {
    var orders = ItemOf(List("Production"), "Orders");

    Assert.That(orders.TypeName, Is.EqualTo("IEnumerable<Order>"));
    Assert.That(orders.Binding!.Format, Is.EqualTo("json"));
    Assert.That(orders.Binding.Medium, Is.EqualTo("local"));
    Assert.That(orders.Binding.Implicit, Is.False);
    var path = orders.Binding.Values.Single(v => v.Key == "Path");
    Assert.That(path.Value, Is.EqualTo("prod/orders.json"));
    Assert.That(path.ConfigurationKey, Is.Null);
    Assert.That(path.Redacted, Is.False);
    Assert.That(orders.Binding.Values.Single(v => v.Key == "Root").Value, Is.EqualTo("Data"));
    Assert.That(orders.Binding.Root, Is.EqualTo(new RootListing("Data", _root, null)));
  }

  [Test]
  public void List_NamesTheConfigurationKeyThatMovedARoot()
  {
    var moved = Path.Combine(_root, "moved");
    var orders = ItemOf(
      List("Production", new Dictionary<string, string?> { ["Flowthru:Roots:Data"] = moved }),
      "Orders"
    );

    Assert.That(
      orders.Binding!.Root,
      Is.EqualTo(new RootListing("Data", moved, "Flowthru:Roots:Data"))
    );
  }

  [Test]
  public void List_NamesTheConfigurationKeyBehindAnOverride_AndKeysThatMatchNothing()
  {
    var orders = ItemOf(
      List(
        "Development",
        new Dictionary<string, string?>
        {
          ["Flowthru:Catalog:Orders:Path"] = "srv/orders.json",
          ["Flowthru:Catalog:Orders:Pth"] = "srv/typo.json",
        }
      ),
      "Orders"
    );

    var path = orders.Binding!.Values.Single(v => v.Key == "Path");
    Assert.That(path.Value, Is.EqualTo("srv/orders.json"));
    Assert.That(path.ConfigurationKey, Is.EqualTo("Flowthru:Catalog:Orders:Path"));
    Assert.That(orders.Binding.AcceptedKeys, Is.EqualTo(new[] { "Root", "Path" }));
    Assert.That(
      orders.Binding.IgnoredConfigurationKeys,
      Is.EqualTo(new[] { "Flowthru:Catalog:Orders:Pth" })
    );
  }

  [Test]
  public void List_JudgesAConfiguredKey_ByTheKeysTheBindingReads()
  {
    // The listing judges a configured key by the binding's AcceptedKeys, as
    // pre-flight does, so the two agree on what reaches nothing.
    var remote = ItemOf(
      List(
        "Development",
        new Dictionary<string, string?> { ["Flowthru:Catalog:Remote:Table"] = "x" }
      ),
      "Remote"
    );

    Assert.That(remote.Binding!.IgnoredConfigurationKeys, Is.Empty);
    Assert.That(remote.Binding.AcceptedKeys, Does.Contain("Table"));
  }

  [Test]
  public void UnknownLabels_GivesTheConfiguredSectionsThatNameNoItem()
  {
    var services = new ServiceCollection();
    services.AddFlowthru(b =>
    {
      b.UseConfiguration(
        new ConfigurationBuilder()
          .AddInMemoryCollection(
            new Dictionary<string, string?>
            {
              ["Flowthru:Catalog:Orders:Pth"] = "/srv/typo.json",
              ["Flowthru:Catalog:Ordrs:Path"] = "/srv/orders.json",
            }
          )
          .Build()
      );
      b.BindRoot(LocalRoot.Data, _root);
      b.RegisterCatalog<Shop>().SelectEnvironment("Development");
    });

    var unknown = services
      .BuildServiceProvider()
      .GetRequiredService<CatalogInspector>()
      .UnknownLabels()
      .Cast<PreFlightError.OverrideReachesNothing>()
      .Single();

    Assert.That(unknown.Key, Is.EqualTo("Flowthru:Catalog:Ordrs"));
    Assert.That(unknown.Suggestion, Is.EqualTo("Orders"));
  }

  [Test]
  public void List_GivesConstraints_OptIns_Staging_AndTransience()
  {
    var listings = List("Development");

    var orders = ItemOf(listings, "Orders");
    Assert.That(orders.Constraints.ReadOnly, Is.True);
    Assert.That(orders.Constraints.MaxReaders, Is.EqualTo(2));
    Assert.That(orders.Capabilities, Does.Contain(ItemCapability.Persistent));

    var totals = ItemOf(listings, "Totals");
    Assert.That(totals.Staging, Is.Not.Null);
    Assert.That(totals.Staging!.Label, Is.EqualTo("Totals.Staging"));
    Assert.That(
      totals.Staging.Binding!.Values.Single(v => v.Key == "Path").Value,
      Does.Contain(".staging")
    );

    Assert.That(ItemOf(listings, "Scratch").Transient, Is.True);
    Assert.That(ItemOf(listings, "Counter").Binding!.Implicit, Is.True);
    Assert.That(ItemOf(listings, "Counter").Binding!.Format, Is.EqualTo("memory"));
  }

  [Test]
  public void List_KeepsGoingPastAnItemThatCantBeBound_AndSaysWhy()
  {
    var listings = List("Development");

    var broken = ItemOf(listings, "Broken");
    Assert.That(broken.Binding, Is.Null);
    Assert.That(broken.TypeName, Is.EqualTo("Int32"));
    Assert.That(broken.Problem, Does.Contain("no warehouse here"));
    Assert.That(ItemOf(listings, "Remote").Binding, Is.Not.Null);
  }

  [Test]
  public void List_NeverCarriesASecret()
  {
    var remote = ItemOf(
      List(
        "Development",
        new Dictionary<string, string?>
        {
          ["Flowthru:Catalog:Remote:Endpoint"] = "https://u:hunter2@api.example/v1?sig=abc",
        }
      ),
      "Remote"
    );

    var values = remote.Binding!.Values.ToDictionary(v => v.Key);
    Assert.That(values["Password"].Value, Is.EqualTo("[redacted]"));
    Assert.That(values["Password"].Redacted, Is.True);
    Assert.That(values["Connection"].Value, Is.EqualTo("[redacted]"));
    Assert.That(
      values["Endpoint"].Value,
      Is.EqualTo("https://[redacted]@api.example/v1?[redacted]")
    );
    Assert.That(
      values["Endpoint"].ConfigurationKey,
      Is.EqualTo("Flowthru:Catalog:Remote:Endpoint")
    );
    Assert.That(values["Table"].Value, Is.EqualTo("orders"));
    Assert.That(values["Table"].Redacted, Is.False);
    Assert.That(
      remote.ToString(),
      Does.Not.Contain("hunter2").And.Not.Contain("s3cr3t").And.Not.Contain("abc")
    );
  }

  [Test]
  public void List_RefusesAnEnvironmentNoCaseMatches_WithFT3012()
  {
    var thrown = Assert.Throws<PreFlightFailedException>(() => List("Prod"));

    Assert.That(
      thrown!.Errors,
      Has.Count.EqualTo(2).And.All.InstanceOf<PreFlightError.UnknownEnvironment>()
    );
  }

  // ── Redaction rule ──────────────────────────────────────────────────────

  [TestCase("Password", "p")]
  [TestCase("ApiKey", "k")]
  [TestCase("SecretAccessKey", "k")]
  [TestCase("SessionToken", "t")]
  [TestCase("ConnectionString", "anything")]
  [TestCase("Credentials:0", "c")]
  [TestCase("Endpoint", "Server=db;User Id=sa;Password=x")]
  [TestCase("Source", "Host=db;Username=u")]
  [TestCase("Source", "Data Source=state.db")]
  [TestCase("Account", "DefaultEndpointsProtocol=https;AccountName=a;AccountKey=k")]
  [TestCase("Opaque", "alpha=1;beta=2")]
  public void Redact_WithholdsTheWholeValue(string key, string value)
  {
    Assert.That(SecretRedaction.Redact(key, value), Is.EqualTo("[redacted]"));
  }

  [TestCase("BaseUri", "https://user:pw@host.example/a", "https://[redacted]@host.example/a")]
  [TestCase(
    "BaseUri",
    "https://host.example/a?X-Amz-Signature=s#top",
    "https://host.example/a?[redacted]#top"
  )]
  public void Redact_WithholdsAUrisCredentials_AndQuery(string key, string value, string shown)
  {
    Assert.That(SecretRedaction.Redact(key, value), Is.EqualTo(shown));
  }

  [TestCase("Path", "/data/orders.json")]
  [TestCase("Key", "raw/orders.csv")]
  [TestCase("Bucket", "landing")]
  [TestCase("BaseUri", "https://host.example/rates/")]
  [TestCase("Delimiter", ";")]
  [TestCase("FilePattern", "*.csv")]
  [TestCase("Section", "Flowthru:Flows:Options")]
  public void Redact_ShowsAnOrdinaryValueAsItIs(string key, string value)
  {
    Assert.That(SecretRedaction.Redact(key, value), Is.Null);
  }

  // ── Bindings for the cases above ────────────────────────────────────────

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

  private sealed record SecretBinding : IBinding<int>
  {
    public string Format => "remote";

    public IReadOnlyDictionary<string, string> Values { get; init; } =
      new Dictionary<string, string>
      {
        ["Password"] = "s3cr3t",
        ["Connection"] = "Server=db;Password=s3cr3t",
        ["Endpoint"] = "https://api.example/v1",
        ["Table"] = "orders",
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
}
