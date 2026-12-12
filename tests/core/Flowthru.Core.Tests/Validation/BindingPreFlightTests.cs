using Flowthru.Core.Tests.Catalog;
using Flowthru.Data.Catalog;
using Flowthru.Data.Storage;
using Flowthru.Flow;
using Flowthru.Hosting;
using Flowthru.Validation.PreFlight;
using Flowthru.Validation.Runtime;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Flowthru.Core.Tests.Validation;

/// <summary>
/// An item that can't be bound in the host it runs in (a service its binding
/// needs isn't registered, or a configured override is malformed) is a
/// hermetic pre-flight error: no I/O can find it earlier, and no step runs.
/// </summary>
[TestFixture]
[Category("Validation")]
public class BindingPreFlightTests
{
  private static readonly ExecutionOptions Hermetic =
    new() { ValidationDepth = ValidationDepth.Hermetic };

  public sealed class ClockCatalog : CatalogAbstract
  {
    public IItem<int> Seed => Declare(Item.Of<int>("Seed").Bind(b => b.Literal(1)));

    public IItem<int> Ticks => Declare(Item.Of<int>("Ticks").Bind(_ => new ClockBinding()));
  }

  private static async Task<(FlowResult Result, bool Ran)> Run(
    Action<IServiceCollection> services,
    Dictionary<string, string?> configuration
  )
  {
    var ran = false;
    var collection = new ServiceCollection();
    services(collection);
    collection.AddFlowthru(b =>
    {
      b.UseConfiguration(new ConfigurationBuilder().AddInMemoryCollection(configuration).Build());
      b.RegisterCatalog<ClockCatalog>();
      b.RegisterFlow<ClockCatalog>(
        "main",
        c =>
          FlowBuilder.CreateFlow(
            "main",
            p =>
              p.AddStep<int, int>(
                "tick",
                x =>
                {
                  ran = true;
                  return x;
                },
                c.Seed,
                c.Ticks
              )
          )
      );
    });
    var result = await collection
      .BuildServiceProvider()
      .GetRequiredService<IFlowthruService>()
      .RunAsync("main", Hermetic);
    return (result, ran);
  }

  private static PreFlightError.BindingFailed SingleBindingFailure(FlowResult result)
  {
    Assert.That(result.IsSuccess, Is.False);
    var failed = result.StepResults.OfType<StepResult.Failed>().Single();
    return (PreFlightError.BindingFailed)((RuntimeError.PreFlightFailed)failed.Error).Cause;
  }

  [Test]
  public async Task AMissingService_FailsHermeticPreFlight_NamingTheItemAndTheService()
  {
    var (result, ran) = await Run(_ => { }, []);

    var error = SingleBindingFailure(result);
    Assert.That(error.ItemId, Is.EqualTo("Ticks"));
    Assert.That(error.Message, Does.Contain("Ticks").And.Contain(nameof(Clock)));
    Assert.That(ran, Is.False);
  }

  [Test]
  public async Task AMalformedOverride_FailsHermeticPreFlight_NamingTheItemAndTheKey()
  {
    var (result, ran) = await Run(
      s => s.AddSingleton(new Clock()),
      new() { ["Flowthru:Catalog:Ticks:Strict"] = "sometimes" }
    );

    var error = SingleBindingFailure(result);
    Assert.That(error.ItemId, Is.EqualTo("Ticks"));
    Assert.That(error.Message, Does.Contain("Ticks").And.Contain("Strict"));
    Assert.That(ran, Is.False);
  }

  [Test]
  public async Task AWellBoundItem_Runs()
  {
    var (result, ran) = await Run(s => s.AddSingleton(new Clock()), []);

    Assert.That(result.IsSuccess, Is.True, () => result.ToString());
    Assert.That(ran, Is.True);
  }

  public sealed class TwoClocksCatalog : CatalogAbstract
  {
    public IItem<int> Ticks => Declare(Item.Of<int>("Ticks").Bind(_ => new ClockBinding()));

    public IItem<int> Tocks => Declare(Item.Of<int>("Tocks").Bind(_ => new ClockBinding()));
  }

  [Test]
  public async Task EveryUnbindableItemOfAFlow_IsReported_NotJustTheFirst()
  {
    var collection = new ServiceCollection();
    collection.AddFlowthru(b =>
    {
      b.RegisterCatalog<TwoClocksCatalog>();
      b.RegisterFlow<TwoClocksCatalog>(
        "main",
        c =>
          FlowBuilder.CreateFlow("main", p => p.AddStep<int, int>("tick", x => x, c.Ticks, c.Tocks))
      );
    });

    var result = await collection
      .BuildServiceProvider()
      .GetRequiredService<IFlowthruService>()
      .RunAsync("main", Hermetic);

    Assert.That(result.IsSuccess, Is.False);
    var causes = result
      .StepResults.OfType<StepResult.Failed>()
      .Select(f => ((RuntimeError.PreFlightFailed)f.Error).Cause)
      .OfType<PreFlightError.BindingFailed>()
      .Select(e => e.ItemId);
    Assert.That(causes, Is.EquivalentTo(new[] { "Ticks", "Tocks" }));
  }

  [Test]
  public void OutsideAHost_AnUnbindableItem_StillThrowsWhenRead()
  {
    var catalog = new TwoClocksCatalog();

    Assert.Throws<ItemBindingException>(() => _ = catalog.Ticks);
  }

  public sealed class RefusingCatalog : CatalogAbstract
  {
    public IItem<int> Seed => Declare(Item.Of<int>("Seed").Bind(b => b.Literal(1)));

    public IItem<int> Ticks => Declare(Item.Of<int>("Ticks").Bind(_ => new RefusingBinding()));
  }

  [Test]
  public async Task ARefusedBinding_FailsHermeticPreFlight_WithTheExtensionsOwnError()
  {
    var ran = false;
    var collection = new ServiceCollection();
    collection.AddFlowthru(b =>
    {
      b.RegisterCatalog<RefusingCatalog>();
      b.RegisterFlow<RefusingCatalog>(
        "main",
        c =>
          FlowBuilder.CreateFlow(
            "main",
            p =>
              p.AddStep<int, int>(
                "tick",
                x =>
                {
                  ran = true;
                  return x;
                },
                c.Seed,
                c.Ticks
              )
          )
      );
    });

    var result = await collection
      .BuildServiceProvider()
      .GetRequiredService<IFlowthruService>()
      .RunAsync("main", Hermetic);

    Assert.That(result.IsSuccess, Is.False);
    var failed = result.StepResults.OfType<StepResult.Failed>().Single();
    var cause = ((RuntimeError.PreFlightFailed)failed.Error).Cause;
    Assert.That(cause, Is.InstanceOf<PreFlightError.External>());
    var external = ((PreFlightError.External)cause).Cause;
    Assert.That(external, Is.EqualTo(new ClockRefusal("Ticks")));
    Assert.That(external.DiagnosticCode, Is.EqualTo("FTTEST3001"));
    Assert.That(ran, Is.False);
  }

  [Test]
  public void BindingRefusedException_CarriesTheErrorAndItsMessage()
  {
    var refused = new BindingRefusedException(new ClockRefusal("Ticks"));

    Assert.That(refused.Error, Is.EqualTo(new ClockRefusal("Ticks")));
    Assert.That(refused.Message, Is.EqualTo(new ClockRefusal("Ticks").Message));
    Assert.That(refused, Is.InstanceOf<InvalidOperationException>());
  }

  private sealed record ClockRefusal(string ItemLabel) : IExtensionPreFlightError
  {
    public string Message => $"Item '{ItemLabel}' can't tell the time here.";
    public string Category => "clock";
    public string DiagnosticCode => "FTTEST3001";
  }

  /// <summary>A binding its extension refuses in every host, with its own pre-flight error.</summary>
  private sealed record RefusingBinding : IBinding<int>
  {
    public IReadOnlyList<global::Flowthru.Data.Quality.ResourceCheck> ResourceChecks => [];
    public IReadOnlyList<global::Flowthru.Validation.Runtime.ServiceDependency> ServiceDependencies =>
      [];
    public global::Flowthru.Data.Quality.StructuralChecks<int> StructuralChecks =>
      global::Flowthru.Data.Quality.StructuralChecks<int>.Standard;
    public global::Flowthru.Data.Catalog.BindingTraits Traits =>
      global::Flowthru.Data.Catalog.BindingTraits.Default;

    public string Format => "refusing-clock";

    public IReadOnlyDictionary<string, string> Values => new Dictionary<string, string>();

    public IReadOnlyList<string> AcceptedKeys => [];

    public IBinding<int> WithValues(IReadOnlyDictionary<string, string> values) => this;

    public IStorageAdapter<int> CreateAdapter(BindingContext context) =>
      throw new BindingRefusedException(new ClockRefusal(context.ItemLabel ?? "?"));
  }

  public sealed class Clock;

  /// <summary>A binding that needs a <see cref="Clock"/> and has one option, <c>Strict</c>.</summary>
  private sealed record ClockBinding(bool Strict = false) : IBinding<int>
  {
    public IReadOnlyList<global::Flowthru.Data.Quality.ResourceCheck> ResourceChecks => [];
    public IReadOnlyList<global::Flowthru.Validation.Runtime.ServiceDependency> ServiceDependencies =>
      [];
    public global::Flowthru.Data.Quality.StructuralChecks<int> StructuralChecks =>
      global::Flowthru.Data.Quality.StructuralChecks<int>.Standard;
    public global::Flowthru.Data.Catalog.BindingTraits Traits =>
      global::Flowthru.Data.Catalog.BindingTraits.Default;

    public string Format => "clock";

    public IReadOnlyDictionary<string, string> Values =>
      new Dictionary<string, string> { ["Strict"] = Strict ? "true" : "false" };

    public IReadOnlyList<string> AcceptedKeys => ["Strict"];

    public IBinding<int> WithValues(IReadOnlyDictionary<string, string> values) =>
      values.TryGetValue("Strict", out var strict)
        ? this with
        {
          Strict = BindingValues.ParseBool("Strict", strict),
        }
        : this;

    public IStorageAdapter<int> CreateAdapter(BindingContext context)
    {
      context.RequireService<Clock>("Register it with services.AddSingleton(new Clock()).");
      return new MemoryStorageAdapter<int>();
    }
  }
}
