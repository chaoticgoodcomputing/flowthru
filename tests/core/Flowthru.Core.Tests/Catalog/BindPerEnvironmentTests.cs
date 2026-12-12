using Flowthru.Data.Catalog;
using Flowthru.Data.Storage;
using Flowthru.Flow;
using Flowthru.Hosting;
using Flowthru.Prelude;
using Flowthru.Validation.PreFlight;
using Flowthru.Validation.Runtime;
using Microsoft.Extensions.DependencyInjection;
using static Flowthru.Core.Tests.Catalog.Stage;

namespace Flowthru.Core.Tests.Catalog;

/// <summary>A closed environment type: two cases, no dependencies.</summary>
public abstract record Stage : IClosedEnvironment
{
  private Stage() { }

  public sealed record Development : Stage;

  public sealed record Staging : Stage;
}

/// <summary>
/// An environment type whose constructor is protected, so a type outside it
/// can derive from it too; only its nested records are cases.
/// </summary>
public abstract record Tier : IClosedEnvironment
{
  protected Tier() { }

  public sealed record Gold : Tier;

  public sealed record Silver : Tier;
}

/// <summary>Derives from <see cref="Tier"/> but isn't nested in it: not a case.</summary>
public sealed record OutsideTier : Tier;

/// <summary>A service a Staging binding reads its value from.</summary>
public sealed record SeedService(int Value);

/// <summary>
/// Multiple environments: a catalog derives from
/// <c>CatalogAbstract&lt;TEnv&gt;</c>, items that differ bind with
/// <c>.Bind((env, b) =&gt; env switch { … })</c>, and the host selects the
/// environment by its case name.
/// </summary>
[TestFixture]
[Category("Catalog")]
public class BindPerEnvironmentTests
{
  public sealed class StageCatalog : CatalogAbstract<Stage>
  {
    // Differs per environment: a literal in Development, a service in Staging.
    // No discard arm: FTS0001 removes CS8509 from the complete switch.
    public IItem<int> Seed => Declare(SeedAnchor);

    public ItemAnchor<int, Stage> SeedAnchor =>
      Item.Of<int>("Seed")
        .Bind(
          (env, b) =>
            env switch
            {
              Development => b.Literal(21),
              Staging => b.Using<SeedService>().Read(s => s.Value),
            }
        );

    // Same in every environment: the one-argument Bind.
    public IItem<int> Result => Declare(Item.Of<int>("Result").Bind(b => b.Memory()));
  }

  private static async Task<int> RunIn(string environment)
  {
    StageCatalog? captured = null;
    var services = new ServiceCollection();
    services.AddSingleton(new SeedService(100));
    services.AddFlowthru(b =>
    {
      b.RegisterCatalog<StageCatalog>().SelectEnvironment(environment);
      b.RegisterFlow<StageCatalog>(
        "main",
        catalog =>
        {
          captured = catalog;
          return FlowBuilder.CreateFlow(
            "main",
            p => p.AddStep<int, int>("double", x => x * 2, catalog.Seed, catalog.Result)
          );
        }
      );
    });

    await using var sp = services.BuildServiceProvider();
    var result = await sp.GetRequiredService<IFlowthruService>().RunAsync("main");
    Assert.That(result.IsSuccess, Is.True, () => result.ToString());
    var loaded = await captured!.Result.Load().Run();
    return ((EffResult<int>.Success)loaded).Value;
  }

  [Test]
  public async Task SelectedEnvironment_BindsEachItemThroughItsArm()
  {
    Assert.That(await RunIn("Development"), Is.EqualTo(42));
    Assert.That(await RunIn("Staging"), Is.EqualTo(200));
  }

  [Test]
  public async Task EnvironmentNames_MatchCaseNamesIgnoringCase()
  {
    Assert.That(await RunIn("staging"), Is.EqualTo(200));
  }

  [Test]
  public void ItemOf_InsideAnEnvironmentCatalog_CarriesTheEnvironment()
  {
    Assert.That(new StageCatalog().SeedAnchor, Is.TypeOf<ItemAnchor<int, Stage>>());
  }

  [Test]
  public void BindingFor_EvaluatesEveryArmWithoutServices()
  {
    var anchor = new StageCatalog().SeedAnchor;

    Assert.That(anchor.BindingFor(new Development())!.Format, Is.EqualTo("literal"));
    var staging = anchor.BindingFor(new Staging())!;
    Assert.That(staging.Format, Is.EqualTo("service-read"));
    Assert.That(
      staging.ServiceDependencies,
      Is.EqualTo(new[] { ServiceDependency.Of<SeedService>() })
    );
  }

  [Test]
  public void UnknownEnvironmentName_FailsListingTheCases()
  {
    var services = new ServiceCollection();
    services.AddFlowthru(b => b.RegisterCatalog<StageCatalog>().SelectEnvironment("Prod"));
    using var sp = services.BuildServiceProvider();

    var error = Assert.Throws<InvalidOperationException>(
      () => sp.GetRequiredService<StageCatalog>()
    );
    Assert.That(
      error!.Message,
      Does.Contain("'Prod'").And.Contain("Development").And.Contain("Staging")
    );
  }

  [TestCase(ValidationDepth.None)]
  [TestCase(ValidationDepth.Hermetic)]
  [TestCase(ValidationDepth.Shallow)]
  public async Task UnknownEnvironmentName_FailsPreFlight_ListingTheCases_AndRunsNoStep(
    ValidationDepth depth
  )
  {
    var flowBuilt = false;
    var ran = false;
    var services = new ServiceCollection();
    services.AddFlowthru(b =>
    {
      b.RegisterCatalog<StageCatalog>().SelectEnvironment("Prod");
      b.RegisterFlow<StageCatalog>(
        "main",
        catalog =>
        {
          flowBuilt = true;
          return FlowBuilder.CreateFlow(
            "main",
            p =>
              p.AddStep<int, int>(
                "double",
                x =>
                {
                  ran = true;
                  return x * 2;
                },
                catalog.Seed,
                catalog.Result
              )
          );
        }
      );
    });
    await using var sp = services.BuildServiceProvider();

    var result = await sp.GetRequiredService<IFlowthruService>()
      .RunAsync("main", new ExecutionOptions { ValidationDepth = depth });

    Assert.That(result.IsSuccess, Is.False);
    var failed = result.StepResults.OfType<StepResult.Failed>().Single();
    var error = (PreFlightError.UnknownEnvironment)
      ((RuntimeError.PreFlightFailed)failed.Error).Cause;
    Assert.That(error.Name, Is.EqualTo("Prod"));
    Assert.That(error.ValidNames, Is.EqualTo(new[] { "Development", "Staging" }));
    Assert.That(
      error.Message,
      Does.Contain("'Prod'").And.Contain("Development").And.Contain("Staging")
    );
    Assert.That(flowBuilt, Is.False, "the environment is validated before flows are built");
    Assert.That(ran, Is.False);
  }

  [Test]
  public void UnknownEnvironmentName_FailsResolveCheckTimings_NamingTheCases()
  {
    var services = new ServiceCollection();
    services.AddFlowthru(b =>
    {
      b.RegisterCatalog<StageCatalog>().SelectEnvironment("Prod");
      b.RegisterFlow<StageCatalog>(
        "main",
        catalog =>
          FlowBuilder.CreateFlow(
            "main",
            p => p.AddStep<int, int>("double", x => x * 2, catalog.Seed, catalog.Result)
          )
      );
    });
    using var sp = services.BuildServiceProvider();

    var error = Assert.Throws<PreFlightFailedException>(
      () => sp.GetRequiredService<IFlowthruService>().ResolveCheckTimings()
    );
    Assert.That(error!.Message, Does.Contain("'Prod'").And.Contain("Development"));
    // The errors stay values, so a caller prints them with their FT3012 code.
    Assert.That(error.Errors.Single(), Is.InstanceOf<PreFlightError.UnknownEnvironment>());
  }

  [Test]
  public void EnvironmentCases_AreTheNestedCases_NotEverySubtypeInTheAssembly()
  {
    Assert.That(CatalogAbstract<Tier>.EnvironmentNames, Is.EqualTo(new[] { "Gold", "Silver" }));
  }

  [Test]
  public void PerEnvironmentItem_WithNoEnvironmentSelected_Fails()
  {
    var catalog = new StageCatalog();

    var error = Assert.Throws<InvalidOperationException>(() => _ = catalog.Seed);
    Assert.That(error!.Message, Does.Contain("Seed").And.Contain("SelectEnvironment"));
  }

  [Test]
  public void SelectEnvironment_AfterAnItemIsDeclared_Fails()
  {
    var catalog = new StageCatalog();
    _ = catalog.Result;

    Assert.Throws<InvalidOperationException>(() => catalog.SelectEnvironment("Staging"));
  }
}

/// <summary>Test binding descriptions standing in for format extensions.</summary>
public static class StubBindings
{
  /// <summary>A fixed value, as a file-format extension would read one.</summary>
  public static LiteralBinding<T> Literal<T>(this BindingBuilder<T> builder, T value)
    where T : notnull => new(value);

  /// <summary>
  /// A value read from a DI service, chained after <c>Using&lt;TService&gt;()</c>
  /// with no explicit type arguments.
  /// </summary>
  public static ServiceReadBinding<T, TService> Read<T, TService>(
    this ServiceBinding<T, TService> service,
    Func<TService, T> read
  )
    where T : notnull
    where TService : class => new(read);
}

public sealed record LiteralBinding<T>(T Value) : IBinding<T>
  where T : notnull
{
  public IReadOnlyList<global::Flowthru.Data.Quality.ResourceCheck> ResourceChecks => [];
  public IReadOnlyList<global::Flowthru.Validation.Runtime.ServiceDependency> ServiceDependencies =>
    [];
  public global::Flowthru.Data.Quality.StructuralChecks<T> StructuralChecks =>
    global::Flowthru.Data.Quality.StructuralChecks<T>.Standard;
  public global::Flowthru.Data.Catalog.BindingTraits Traits =>
    global::Flowthru.Data.Catalog.BindingTraits.Default;

  public string Format => "literal";

  public IReadOnlyDictionary<string, string> Values { get; } = new Dictionary<string, string>();

  public IReadOnlyList<string> AcceptedKeys => [];

  public IBinding<T> WithValues(IReadOnlyDictionary<string, string> values) => this;

  public IStorageAdapter<T> CreateAdapter(BindingContext context) => Seeded(Value);

  internal static IStorageAdapter<T> Seeded(T value)
  {
    var adapter = new MemoryStorageAdapter<T>();
    adapter.Save(value).Run().GetAwaiter().GetResult();
    return adapter;
  }
}

public sealed record ServiceReadBinding<T, TService>(Func<TService, T> Read) : IBinding<T>
  where T : notnull
  where TService : class
{
  public IReadOnlyList<global::Flowthru.Data.Quality.ResourceCheck> ResourceChecks => [];
  public global::Flowthru.Data.Quality.StructuralChecks<T> StructuralChecks =>
    global::Flowthru.Data.Quality.StructuralChecks<T>.Standard;
  public global::Flowthru.Data.Catalog.BindingTraits Traits =>
    global::Flowthru.Data.Catalog.BindingTraits.Default;

  public string Format => "service-read";

  public IReadOnlyDictionary<string, string> Values { get; } = new Dictionary<string, string>();

  public IReadOnlyList<ServiceDependency> ServiceDependencies { get; } =
    [ServiceDependency.Of<TService>()];

  public IReadOnlyList<string> AcceptedKeys => [];

  public IBinding<T> WithValues(IReadOnlyDictionary<string, string> values) => this;

  public IStorageAdapter<T> CreateAdapter(BindingContext context) =>
    LiteralBinding<T>.Seeded(Read(context.Services!.GetRequiredService<TService>()));
}
