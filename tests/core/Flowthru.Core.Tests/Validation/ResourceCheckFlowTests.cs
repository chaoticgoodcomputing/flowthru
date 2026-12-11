using Flowthru.Core.Tests.Catalog;
using Flowthru.Core.Tests.Diagnostics;
using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;
using Flowthru.Data.Storage;
using Flowthru.Flow;
using Flowthru.Hosting;
using Flowthru.Prelude;
using Flowthru.Validation.PreFlight;
using Flowthru.Validation.Runtime;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Flowthru.Core.Tests.Validation;

/// <summary>
/// Bindings contribute resource checks keyed by the
/// <see cref="ServiceDependency"/> they use. Pre-flight runs each
/// (resource, label) once at the head of the prerequisite chain, and a failed
/// resource check skips the checks of every item whose binding names the
/// resource in <see cref="IBinding{T}.ServiceDependencies"/>.
/// </summary>
[TestFixture]
[Category("Validation")]
public class ResourceCheckFlowTests
{
  /// <summary>A stand-in for a shared database handle.</summary>
  public sealed class Warehouse
  {
    public bool Reachable { get; set; } = true;

    public int Probes { get; set; }
  }

  private static IReadOnlyList<ResourceCheck> WarehouseChecks(
    CheckSeverity severity,
    CheckAt at = CheckAt.Auto
  ) =>
    Resource
      .Of(ServiceDependency.Of<Warehouse>())
      .Using<Warehouse>()
      .Check(
        condition: (warehouse, _) =>
        {
          warehouse.Probes++;
          return Task.FromResult(warehouse.Reachable);
        },
        label: "warehouse should be reachable",
        at: at,
        severity: severity
      );

  public sealed class WarehouseCatalog(
    CheckSeverity severity = CheckSeverity.Error,
    CheckAt at = CheckAt.Auto
  ) : CatalogAbstract
  {
    public IItem<string> Orders =>
      Declare(
        Item.Of<string>("Orders")
          .CheckExists()
          .CheckConformsToSchema()
          .CheckEveryRowDeserializes()
          .Check(condition: o => o.Length > 0, label: "orders should not be blank")
          .Bind(_ => new WarehouseBinding<string>("O1", severity, At: at))
      );

    public IItem<string> Returns =>
      Declare(
        Item.Of<string>("Returns")
          .CheckExists()
          .CheckConformsToSchema()
          .CheckEveryRowDeserializes()
          .Bind(_ => new WarehouseBinding<string>("R1", severity, At: at))
      );

    /// <summary>Bound through the warehouse, but its binding contributes no checks.</summary>
    public IItem<string> Audit =>
      Declare(
        Item.Of<string>("Audit")
          .CheckExists()
          .CheckConformsToSchema()
          .CheckEveryRowDeserializes()
          .Bind(_ => new WarehouseBinding<string>("A1", severity, ContributesChecks: false))
      );

    public IItem<string> AuditCopy => Declare(Item.Of<string>("AuditCopy"));

    public IItem<string> OrdersCopy => Declare(Item.Of<string>("OrdersCopy"));

    public IItem<string> ReturnsCopy => Declare(Item.Of<string>("ReturnsCopy"));
  }

  private static ServiceProvider Host(
    Warehouse warehouse,
    CheckSeverity severity = CheckSeverity.Error,
    CapturingLoggerProvider? capture = null,
    CheckAt at = CheckAt.Auto
  )
  {
    var services = new ServiceCollection();
    services.AddSingleton(warehouse);
    if (capture is not null)
      services.AddLogging(b => b.AddProvider(capture));
    services.AddFlowthru(b =>
    {
      b.RegisterCatalog(_ => new WarehouseCatalog(severity, at));
      b.RegisterFlow<WarehouseCatalog>(
        "main",
        c =>
          FlowBuilder.CreateFlow(
            "main",
            p =>
              p.AddStep<string, string>("copy-orders", o => o, c.Orders, c.OrdersCopy)
                .AddStep<string, string>("copy-returns", r => r, c.Returns, c.ReturnsCopy)
                .AddStep<string, string>("copy-audit", a => a, c.Audit, c.AuditCopy)
          )
      );
    });
    return services.BuildServiceProvider();
  }

  private static readonly ExecutionOptions Deep = new() { ValidationDepth = ValidationDepth.Deep };

  [Test]
  public async Task TwoItemsBoundThroughOneService_RunItsResourceCheckOnce()
  {
    var warehouse = new Warehouse();
    await using var sp = Host(warehouse);

    var result = await sp.GetRequiredService<IFlowthruService>().RunAsync("main", Deep);

    Assert.That(result.IsSuccess, Is.True);
    Assert.That(warehouse.Probes, Is.EqualTo(1));
    var resource = result.ResourceReports.Single();
    Assert.That(resource.Resource, Is.EqualTo(ServiceDependency.Of<Warehouse>()));
    Assert.That(resource.AffectedItems, Is.EquivalentTo(new[] { "Orders", "Returns", "Audit" }));
    Assert.That(resource.Results.Single().Label, Is.EqualTo("warehouse should be reachable"));
    Assert.That(resource.Results.Single().Passed, Is.True);
  }

  [TestCase(ValidationDepth.Shallow, 0)]
  [TestCase(ValidationDepth.Deep, 1)]
  public async Task AResourceCheckPinnedToTheFullTier_RunsOnlyAtDeepPreFlight(
    ValidationDepth depth,
    int probes
  )
  {
    var warehouse = new Warehouse();
    await using var sp = Host(warehouse, at: CheckAt.PreFlightFull);

    await sp.GetRequiredService<IFlowthruService>()
      .RunAsync("main", new ExecutionOptions { ValidationDepth = depth });

    Assert.That(warehouse.Probes, Is.EqualTo(probes));
  }

  [Test]
  public async Task AnOnDemandResourceCheck_DoesNotRunAtPreFlight()
  {
    var warehouse = new Warehouse();
    await using var sp = Host(warehouse, at: CheckAt.OnDemand);

    await sp.GetRequiredService<IFlowthruService>().RunAsync("main", Deep);

    Assert.That(warehouse.Probes, Is.EqualTo(0));
  }

  [TestCase(CheckAt.BeforeWrite)]
  [TestCase(CheckAt.AfterWrite)]
  [TestCase(CheckAt.BeforeRead)]
  [TestCase(CheckAt.PreFlightSample | CheckAt.BeforeRead)]
  public void AResourceCheckAtANonPreFlightTiming_IsRejected(CheckAt at)
  {
    var error = Assert.Throws<ArgumentException>(() => WarehouseChecks(CheckSeverity.Error, at));
    Assert.That(error!.Message, Does.Contain("warehouse should be reachable"));
  }

  [Test]
  public void ResourceCheckOnAServiceTheBindingDoesNotDeclare_IsRejectedAtBind()
  {
    var catalog = new UndeclaredResourceCatalog();

    var ex = Assert.Throws<ItemBindingException>(() => _ = catalog.Orders);
    Assert.That(ex!.Message, Does.Contain("Orders").And.Contain("Warehouse"));
  }

  public sealed class UndeclaredResourceCatalog : CatalogAbstract
  {
    public IItem<string> Orders =>
      Declare(Item.Of<string>("Orders").Bind(_ => new UndeclaredBinding()));

    public IItem<string> OrdersCopy => Declare(Item.Of<string>("OrdersCopy"));
  }

  [Test]
  public async Task ResourceCheckOnAServiceTheBindingDoesNotDeclare_IsABindingFailure_InAHost()
  {
    var services = new ServiceCollection();
    services.AddSingleton(new Warehouse());
    services.AddFlowthru(b =>
    {
      b.RegisterCatalog(_ => new UndeclaredResourceCatalog());
      b.RegisterFlow<UndeclaredResourceCatalog>(
        "main",
        c =>
          FlowBuilder.CreateFlow(
            "main",
            p => p.AddStep<string, string>("copy", o => o, c.Orders, c.OrdersCopy)
          )
      );
    });
    await using var sp = services.BuildServiceProvider();

    var result = await sp.GetRequiredService<IFlowthruService>().RunAsync("main", Deep);

    Assert.That(result.IsSuccess, Is.False);
    var cause = (
      (RuntimeError.PreFlightFailed)result.StepResults.OfType<StepResult.Failed>().Single().Error
    ).Cause;
    Assert.That(cause, Is.InstanceOf<PreFlightError.BindingFailed>());
    Assert.That(((PreFlightError.BindingFailed)cause).ItemId, Is.EqualTo("Orders"));
  }

  /// <summary>
  /// An item built without a catalog binding, whose resource checks name a
  /// service its binding dependencies leave out: nothing validated it at bind.
  /// </summary>
  public sealed class UnlistedResourceCatalog : CatalogAbstract
  {
    public IItem<string> Orders { get; } =
      new Item<string>(
        "Orders",
        Saved("O1"),
        ItemChecks<string>.Empty,
        logger: null,
        resourceChecks: WarehouseChecks(CheckSeverity.Error),
        bindingDependencies: []
      );

    public IItem<string> OrdersCopy => Declare(Item.Of<string>("OrdersCopy"));

    private static MemoryStorageAdapter<string> Saved(string value)
    {
      var adapter = new MemoryStorageAdapter<string>();
      adapter.Save(value).Run().GetAwaiter().GetResult();
      return adapter;
    }
  }

  [Test]
  public async Task AResourceCheckOnAnUnlistedResource_AffectsTheItemThatContributedIt()
  {
    var services = new ServiceCollection();
    services.AddSingleton(new Warehouse { Reachable = false });
    services.AddFlowthru(b =>
    {
      b.RegisterCatalog(_ => new UnlistedResourceCatalog());
      b.RegisterFlow<UnlistedResourceCatalog>(
        "main",
        c =>
          FlowBuilder.CreateFlow(
            "main",
            p => p.AddStep<string, string>("copy", o => o, c.Orders, c.OrdersCopy)
          )
      );
    });
    await using var sp = services.BuildServiceProvider();

    var result = await sp.GetRequiredService<IFlowthruService>().RunAsync("main", Deep);

    Assert.That(result.IsSuccess, Is.False);
    var failure = (PreFlightError.CheckFailed)
      (
        (RuntimeError.PreFlightFailed)result.StepResults.OfType<StepResult.Failed>().Single().Error
      ).Cause;
    Assert.That(failure.CheckLabel, Is.EqualTo("warehouse should be reachable"));
    Assert.That(failure.Message, Does.Contain("Orders"));
  }

  /// <summary>Contributes warehouse checks without naming the warehouse as a dependency.</summary>
  private sealed record UndeclaredBinding : IBinding<string>
  {
    public IReadOnlyList<global::Flowthru.Validation.Runtime.ServiceDependency> ServiceDependencies =>
      [];
    public global::Flowthru.Data.Quality.StructuralChecks<string> StructuralChecks =>
      global::Flowthru.Data.Quality.StructuralChecks<string>.Standard;
    public global::Flowthru.Data.Catalog.BindingTraits Traits =>
      global::Flowthru.Data.Catalog.BindingTraits.Default;

    public string Format => "undeclared";

    public IReadOnlyDictionary<string, string> Values { get; } = new Dictionary<string, string>();

    public IBinding<string> WithValues(IReadOnlyDictionary<string, string> values) => this;

    public IReadOnlyList<ResourceCheck> ResourceChecks => WarehouseChecks(CheckSeverity.Error);

    public IStorageAdapter<string> CreateAdapter(BindingContext context) =>
      new MemoryStorageAdapter<string>();
  }

  [Test]
  public async Task FailedWarnResourceCheck_IsLogged_AndSkipsNothing()
  {
    var capture = new CapturingLoggerProvider();
    await using var sp = Host(new Warehouse { Reachable = false }, CheckSeverity.Warn, capture);

    var result = await sp.GetRequiredService<IFlowthruService>().RunAsync("main", Deep);

    Assert.That(result.IsSuccess, Is.True);
    Assert.That(
      result.CheckReports.SelectMany(r => r.Results).Select(r => r.Outcome),
      Is.All.EqualTo(CheckOutcome.Passed)
    );
    Assert.That(
      capture.Entries.Where(e => e.Level == LogLevel.Warning).Select(e => e.Message),
      Has.Some.Contains("Warehouse: warehouse should be reachable")
    );
  }

  [Test]
  public async Task FailedResourceCheck_IsReportedOnce_AndSkipsEveryDependentItemsChecks()
  {
    var warehouse = new Warehouse { Reachable = false };
    await using var sp = Host(warehouse);

    var result = await sp.GetRequiredService<IFlowthruService>().RunAsync("main", Deep);

    Assert.That(result.IsSuccess, Is.False);
    var failure = (PreFlightError.CheckFailed)
      (
        (RuntimeError.PreFlightFailed)result.StepResults.OfType<StepResult.Failed>().Single().Error
      ).Cause;
    Assert.That(failure.CheckLabel, Is.EqualTo("warehouse should be reachable"));
    Assert.That(
      failure.Message,
      Does.Contain("Orders").And.Contain("Returns").And.Contain("Audit")
    );
    var audit = result.CheckReports.Single(r => r.ItemLabel == "Audit");
    Assert.That(audit.Results.Select(r => r.Outcome), Is.All.EqualTo(CheckOutcome.Skipped));

    var orders = result.CheckReports.Single(r => r.ItemLabel == "Orders");
    Assert.That(orders.Results.Select(r => r.Outcome), Is.All.EqualTo(CheckOutcome.Skipped));
    Assert.That(
      orders.Results.Select(r => r.Label),
      Is.EqualTo(
        new[]
        {
          BuiltinChecks.ShouldExist,
          BuiltinChecks.ShouldConformToSchema,
          BuiltinChecks.EveryRowShouldDeserialize,
          "orders should not be blank",
        }
      )
    );
    Assert.That(
      orders["orders should not be blank"].Detail,
      Is.EqualTo("skipped: \"warehouse should be reachable\" failed")
    );
  }

  /// <summary>Writes <c>Archive</c>, a store reached through the warehouse.</summary>
  public sealed class ArchiveCatalog : CatalogAbstract
  {
    public IItem<string> Seed => Declare(Item.Of<string>("Seed").Bind(b => b.Literal("s")));

    public IItem<string> Archive =>
      Declare(
        Item.Of<string>("Archive")
          .CheckWriteTarget()
          .Bind(_ => new WarehouseBinding<string>("A", CheckSeverity.Error))
      );
  }

  [Test]
  public async Task FailedResourceCheck_SkipsTheWriteTargetCheckOfAnItemTheFlowWrites()
  {
    var services = new ServiceCollection();
    services.AddSingleton(new Warehouse { Reachable = false });
    services.AddFlowthru(b =>
    {
      b.RegisterCatalog(_ => new ArchiveCatalog());
      b.RegisterFlow<ArchiveCatalog>(
        "main",
        c =>
          FlowBuilder.CreateFlow(
            "main",
            p => p.AddStep<string, string>("archive", s => s, c.Seed, c.Archive)
          )
      );
    });
    await using var sp = services.BuildServiceProvider();

    var result = await sp.GetRequiredService<IFlowthruService>().RunAsync("main", Deep);

    Assert.That(result.IsSuccess, Is.False);
    var archive = result.CheckReports.Single(r => r.ItemLabel == "Archive");
    var reachable = archive[BuiltinChecks.WriteTargetShouldBeReachable];
    Assert.That(reachable.Outcome, Is.EqualTo(CheckOutcome.Skipped));
    Assert.That(reachable.Detail, Is.EqualTo("skipped: \"warehouse should be reachable\" failed"));
  }

  /// <summary>An in-memory binding that declares it reads through <see cref="Warehouse"/>.</summary>
  private sealed record WarehouseBinding<T>(
    T Value,
    CheckSeverity Severity,
    bool ContributesChecks = true,
    CheckAt At = CheckAt.Auto
  ) : IBinding<T>
    where T : notnull
  {
    public global::Flowthru.Data.Quality.StructuralChecks<T> StructuralChecks =>
      global::Flowthru.Data.Quality.StructuralChecks<T>.Standard;
    public global::Flowthru.Data.Catalog.BindingTraits Traits =>
      global::Flowthru.Data.Catalog.BindingTraits.Default;

    public string Format => "warehouse";

    public IReadOnlyDictionary<string, string> Values { get; } = new Dictionary<string, string>();

    public IBinding<T> WithValues(IReadOnlyDictionary<string, string> values) => this;

    public IReadOnlyList<ServiceDependency> ServiceDependencies =>
      [ServiceDependency.Of<Warehouse>()];

    public IReadOnlyList<ResourceCheck> ResourceChecks =>
      ContributesChecks ? WarehouseChecks(Severity, At) : [];

    public IStorageAdapter<T> CreateAdapter(BindingContext context)
    {
      var adapter = new MemoryStorageAdapter<T>();
      adapter.Save(Value).Run().GetAwaiter().GetResult();
      return adapter;
    }
  }
}
