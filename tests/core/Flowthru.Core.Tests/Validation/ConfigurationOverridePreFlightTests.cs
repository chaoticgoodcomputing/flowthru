using Flowthru.Core.Tests.Catalog;
using Flowthru.Data.Catalog;
using Flowthru.Data.Schema;
using Flowthru.Diagnostics;
using Flowthru.Flow;
using Flowthru.Hosting;
using Flowthru.Validation.PreFlight;
using Flowthru.Validation.Runtime;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using static Flowthru.Core.Tests.Catalog.Stage;

namespace Flowthru.Core.Tests.Validation;

/// <summary>
/// A configuration override that reaches nothing fails pre-flight (FT3017):
/// a <c>Flowthru:Catalog:&lt;Label&gt;</c> section whose label names no item,
/// or a key the item's binding in the selected environment doesn't read.
/// </summary>
[TestFixture]
[Category("Validation")]
public class ConfigurationOverridePreFlightTests
{
  public sealed record Order : IStructuredSerializable
  {
    public int Id { get; init; }
  }

  public sealed class Shop : CatalogAbstract<Stage>
  {
    // A file in Development, a fixed value (which reads no key) in Staging.
    public IItem<IEnumerable<Order>> Orders =>
      Declare(
        Item.Of<IEnumerable<Order>>("Orders")
          .Bind(
            (env, b) =>
              env switch
              {
                Development => b.Json().OnLocal(LocalRoot.Data).At("orders.json"),
                Staging => b.Literal<IEnumerable<Order>>([]),
              }
          )
      );

    public IItem<IEnumerable<Order>> Totals =>
      Declare(
        Item.Of<IEnumerable<Order>>("Totals")
          .Staged()
          .Bind(b => b.Json().OnLocal(LocalRoot.Data).At("totals.json"))
      );

    // No flow below uses it; it still counts.
    public IItem<IEnumerable<Order>> Archive =>
      Declare(
        Item.Of<IEnumerable<Order>>("Archive")
          .Bind(b => b.Json().OnLocal(LocalRoot.Data).At("archive.json"))
      );

    public IItem<int> Broken => Declare(Item.Of<int>("Broken").Bind(_ => new BrokenBinding()));

    public IItem<int> Result => Declare(Item.Of<int>("Result"));
  }

  private string _root = null!;

  [SetUp]
  public void SetUp() =>
    _root = Path.Combine(Path.GetTempPath(), "flowthru-overrides-" + Guid.NewGuid());

  private ServiceProvider Host(
    IDictionary<string, string?> configuration,
    string environment = "Development",
    Action<IFlowthruBuilder>? more = null
  )
  {
    var services = new ServiceCollection();
    services.AddFlowthru(b =>
    {
      b.UseConfiguration(new ConfigurationBuilder().AddInMemoryCollection(configuration).Build());
      b.BindRoot(LocalRoot.Data, _root);
      b.RegisterCatalog<Shop>().SelectEnvironment(environment);
      more?.Invoke(b);
    });
    return services.BuildServiceProvider();
  }

  private IReadOnlyList<PreFlightError.OverrideReachesNothing> Check(
    IDictionary<string, string?> configuration,
    string environment = "Development"
  )
  {
    using var sp = Host(configuration, environment);
    return ConfigurationOverridePreFlight
      .Check(sp, [typeof(Shop)])
      .Cast<PreFlightError.OverrideReachesNothing>()
      .ToList();
  }

  [Test]
  public void KeysTheBindingsRead_Pass_IgnoringCase()
  {
    var errors = Check(
      new Dictionary<string, string?>
      {
        ["Flowthru:Catalog:Orders:Path"] = "srv/orders.json",
        ["Flowthru:Catalog:totals:path"] = "srv/totals.json",
        ["Flowthru:Catalog:Archive:Path"] = "srv/archive.json",
      }
    );

    Assert.That(errors, Is.Empty);
  }

  [Test]
  public void AKeyTheBindingDoesntRead_Fails_NamingTheKeyAndTheKeysItReads()
  {
    var error = Check(
        new Dictionary<string, string?> { ["Flowthru:Catalog:Orders:Bucket"] = "lake" }
      )
      .Single();

    Assert.That(error.Key, Is.EqualTo("Flowthru:Catalog:Orders:Bucket"));
    Assert.That(error.ItemId, Is.EqualTo("Orders"));
    Assert.That(error.Binding, Is.EqualTo("json on local"));
    Assert.That(error.AcceptedKeys, Is.EqualTo(new[] { "Root", "Path" }));
    Assert.That(
      error.Message,
      Is.EqualTo(
        "Flowthru:Catalog:Orders:Bucket reaches nothing: item 'Orders' is bound to json on "
          + "local, which reads Root, Path."
      )
    );
    Assert.That(
      PreFlightErrorClassifier.Classify(error).DiagnosticCode,
      Is.EqualTo(FlowthruDiagnosticCodes.PreFlightOverrideReachesNothing)
    );
  }

  [Test]
  public void AMistypedKey_SuggestsTheKeyMeant()
  {
    var error = Check(
        new Dictionary<string, string?> { ["Flowthru:Catalog:Orders:Pth"] = "srv/orders.json" }
      )
      .Single();

    Assert.That(error.Suggestion, Is.EqualTo("Path"));
    Assert.That(error.Message, Does.EndWith("Did you mean 'Path'?"));
  }

  [Test]
  public void AListKeyTheBindingDoesntRead_FailsOnce_ByItsBareKey()
  {
    var error = Check(
        new Dictionary<string, string?>
        {
          ["Flowthru:Catalog:Orders:NullValues:0"] = "",
          ["Flowthru:Catalog:Orders:NullValues:1"] = "NA",
        }
      )
      .Single();

    Assert.That(error.Key, Is.EqualTo("Flowthru:Catalog:Orders:NullValues"));
  }

  [Test]
  public void ALabelForNoItem_Fails_WithTheLabelMeant()
  {
    var error = Check(
        new Dictionary<string, string?> { ["Flowthru:Catalog:Ordres:Path"] = "srv/orders.json" }
      )
      .Single();

    Assert.That(error.Key, Is.EqualTo("Flowthru:Catalog:Ordres"));
    Assert.That(error.ItemId, Is.Null);
    Assert.That(error.AcceptedKeys, Is.Empty);
    Assert.That(error.Suggestion, Is.EqualTo("Orders"));
    Assert.That(
      error.Message,
      Is.EqualTo(
        "Flowthru:Catalog:Ordres reaches nothing: no item of a registered catalog is labelled "
          + "'Ordres'. Did you mean 'Orders'?"
      )
    );
  }

  [TestCase("Development", 0)]
  [TestCase("Staging", 1)]
  public void OnlyTheSelectedEnvironmentsBinding_Counts(string environment, int errors)
  {
    var found = Check(
      new Dictionary<string, string?> { ["Flowthru:Catalog:Orders:Path"] = "srv/orders.json" },
      environment
    );

    Assert.That(found, Has.Count.EqualTo(errors));
    if (errors == 1)
      Assert.That(found[0].Message, Does.Contain("literal, which reads no configuration keys."));
  }

  [Test]
  public void StagingItems_AndFlowthrusStateItems_AreLabelsToo()
  {
    var errors = Check(
      new Dictionary<string, string?>
      {
        ["Flowthru:Catalog:Totals.Staging:Path"] = "staging/totals.json",
        ["Flowthru:Catalog:flowthru.cache:Path"] = "state/cache.json",
        ["Flowthru:Catalog:flowthru.metadata:Path"] = "state/metadata.json",
        ["Flowthru:Catalog:flowthru.cache:Bucket"] = "lake",
      }
    );

    Assert.That(
      errors.Select(e => e.Key),
      Is.EqualTo(new[] { "Flowthru:Catalog:flowthru.cache:Bucket" })
    );
  }

  [Test]
  public void AnItemWhoseBindingFailed_KeepsItsLabel_AndItsKeysArentJudged()
  {
    var errors = Check(new Dictionary<string, string?> { ["Flowthru:Catalog:Broken:Shelf"] = "3" });

    Assert.That(errors, Is.Empty);
  }

  [Test]
  public async Task ARun_FailsPreFlight_AtEveryDepth()
  {
    await using var sp = Host(
      new Dictionary<string, string?> { ["Flowthru:Catalog:Orders:Bucket"] = "lake" },
      more: b =>
        b.RegisterFlow<Shop>(
          "main",
          c =>
            FlowBuilder.CreateFlow(
              "main",
              p => p.AddStep<IEnumerable<Order>, int>("count", o => o.Count(), c.Totals, c.Result)
            )
        )
    );

    var result = await sp.GetRequiredService<IFlowthruService>()
      .RunAsync("main", new ExecutionOptions { ValidationDepth = ValidationDepth.None });

    Assert.That(result.IsSuccess, Is.False);
    var cause = ((RuntimeError.PreFlightFailed)result.FirstFailure!.Error).Cause;
    Assert.That(cause, Is.InstanceOf<PreFlightError.OverrideReachesNothing>());
  }

  private sealed record BrokenBinding : IBinding<int>
  {
    public string Format => "warehouse";

    public IReadOnlyDictionary<string, string> Values { get; } = new Dictionary<string, string>();

    public IReadOnlyList<string> AcceptedKeys => [];

    public IBinding<int> WithValues(IReadOnlyDictionary<string, string> values) => this;

    public IReadOnlyList<ServiceDependency> ServiceDependencies => [];

    public IReadOnlyList<Flowthru.Data.Quality.ResourceCheck> ResourceChecks => [];

    public Flowthru.Data.Quality.StructuralChecks<int> StructuralChecks =>
      Flowthru.Data.Quality.StructuralChecks<int>.Standard;

    public BindingTraits Traits => BindingTraits.Default;

    public Flowthru.Data.Storage.IStorageAdapter<int> CreateAdapter(BindingContext context) =>
      throw new InvalidOperationException("no warehouse here");
  }
}
