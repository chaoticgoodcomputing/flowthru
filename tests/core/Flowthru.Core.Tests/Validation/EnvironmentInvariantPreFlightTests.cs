using Flowthru.Core.Tests.Catalog;
using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;
using Flowthru.Data.Storage;
using Flowthru.Flow;
using Flowthru.Hosting;
using Flowthru.Validation.PreFlight;
using Flowthru.Validation.Runtime;
using Microsoft.Extensions.DependencyInjection;
using static Flowthru.Core.Tests.Catalog.Stage;

namespace Flowthru.Core.Tests.Validation;

/// <summary>
/// Every environment's binding description of a declared item is kept, and
/// pre-flight compares the <see cref="EnvironmentInvariant"/>s the arms
/// report: arms that report one of a type must report equal ones. Evaluating
/// the arms builds no adapter and resolves no service.
/// </summary>
[TestFixture]
[Category("Validation")]
public class EnvironmentInvariantPreFlightTests
{
  /// <summary>The fact the test binding reports.</summary>
  public sealed record ModeInvariant(string? Mode) : EnvironmentInvariant
  {
    public override IExtensionPreFlightError Varies(
      string itemLabel,
      IReadOnlyList<EnvironmentInvariantArm> arms
    ) => new ModeVaries(itemLabel, arms.Select(a => a.Environment).ToList());
  }

  public sealed record ModeVaries(string ItemLabel, IReadOnlyList<string> Environments)
    : IExtensionPreFlightError
  {
    public string Message =>
      $"Item '{ItemLabel}' has a different mode in {string.Join(", ", Environments)}.";

    public string Category => "test";

    public string DiagnosticCode => "FTTEST3001";
  }

  /// <summary>A fixed value that reports a mode every environment must share.</summary>
  public sealed record ModeBinding<T>(T Value, string? Mode)
    : IBinding<T>,
      IEnvironmentInvariantBinding
    where T : notnull
  {
    public IReadOnlyList<ResourceCheck> ResourceChecks => [];
    public IReadOnlyList<ServiceDependency> ServiceDependencies => [];
    public StructuralChecks<T> StructuralChecks => StructuralChecks<T>.Standard;
    public BindingTraits Traits => BindingTraits.Default;
    public string Format => "mode";
    public IReadOnlyDictionary<string, string> Values { get; } = new Dictionary<string, string>();
    public IReadOnlyList<string> AcceptedKeys => [];

    public IReadOnlyList<EnvironmentInvariant> EnvironmentInvariants => [new ModeInvariant(Mode)];

    public IBinding<T> WithValues(IReadOnlyDictionary<string, string> values) => this;

    public IStorageAdapter<T> CreateAdapter(BindingContext context) =>
      new LiteralBinding<T>(Value).CreateAdapter(context);
  }

  public sealed class ModeCatalog : CatalogAbstract<Stage>
  {
    // The same mode in both environments, from a service only Staging reads.
    public IItem<int> Agreeing =>
      Declare(
        Item.Of<int>("Agreeing")
          .Bind(
            (env, b) =>
              env switch
              {
                Development => new ModeBinding<int>(1, "fast"),
                Staging => new ModeBinding<int>(2, "fast"),
              }
          )
      );

    public IItem<int> Disagreeing =>
      Declare(
        Item.Of<int>("Disagreeing")
          .Bind(
            (env, b) =>
              env switch
              {
                Development => new ModeBinding<int>(1, "fast"),
                Staging => new ModeBinding<int>(2, null),
              }
          )
      );

    // Staging's binding reports no mode, so it doesn't take part.
    public IItem<int> Mixed =>
      Declare(
        Item.Of<int>("Mixed")
          .Bind(
            (env, b) =>
              env switch
              {
                Development => new ModeBinding<int>(1, "fast"),
                Staging => b.Using<SeedService>().Read(s => s.Value),
              }
          )
      );

    public IItem<int> Shared =>
      Declare(Item.Of<int>("Shared").Bind(_ => new ModeBinding<int>(1, "fast")));

    public IItem<int> Unbound => Declare(Item.Of<int>("Unbound"));
  }

  /// <summary>Counts every service asked of it, and has none.</summary>
  private sealed class CountingServices : IServiceProvider
  {
    public int Calls { get; set; }

    public object? GetService(Type serviceType)
    {
      Calls++;
      return null;
    }
  }

  private static ModeCatalog Declared(IServiceProvider services)
  {
    var catalog = new ModeCatalog().WithBindingContext(new BindingContext(services: services));
    catalog.SelectEnvironment("Development");
    _ = catalog.Agreeing;
    _ = catalog.Disagreeing;
    _ = catalog.Mixed;
    _ = catalog.Shared;
    _ = catalog.Unbound;
    return catalog;
  }

  private static IReadOnlyList<BindingArm> ArmsOf(CatalogAbstract catalog, string label) =>
    catalog.DeclaredArms.Single(d => d.Label == label).Arms();

  [Test]
  public void EveryEnvironmentsArm_IsKept_InCaseOrder()
  {
    var catalog = Declared(new CountingServices());

    var arms = ArmsOf(catalog, "Mixed");

    Assert.That(arms.Select(a => a.Environment), Is.EqualTo(new[] { "Development", "Staging" }));
    Assert.That(arms[0].Binding, Is.TypeOf<ModeBinding<int>>());
    Assert.That(((ModeBinding<int>)arms[0].Binding).Value, Is.EqualTo(1));
    Assert.That(arms[1].Binding, Is.InstanceOf<ServiceReadBinding<int, SeedService>>());
    Assert.That(arms[0].Invariants, Is.EqualTo(new[] { new ModeInvariant("fast") }));
    Assert.That(arms[1].Invariants, Is.Empty);
  }

  [Test]
  public void EvaluatingTheArms_ResolvesNoService()
  {
    var services = new CountingServices();
    var catalog = Declared(services);
    services.Calls = 0;

    foreach (var declared in catalog.DeclaredArms)
      _ = declared.Arms();

    Assert.That(services.Calls, Is.Zero);
  }

  [Test]
  public void ABindingEveryEnvironmentShares_IsOneArm()
  {
    var arms = ArmsOf(Declared(new CountingServices()), "Shared");

    Assert.That(arms, Has.Count.EqualTo(1));
    Assert.That(arms[0].Environment, Is.Null);
  }

  [Test]
  public void AnItemWithNoBind_HasNoArms()
  {
    Assert.That(ArmsOf(Declared(new CountingServices()), "Unbound"), Is.Empty);
  }

  [Test]
  public void ASingleEnvironmentItem_IsOneArm()
  {
    var catalog = new SingleCatalog();
    _ = catalog.Value;

    var arms = ArmsOf(catalog, "Value");

    Assert.That(arms, Has.Count.EqualTo(1));
    Assert.That(arms[0].Environment, Is.Null);
    Assert.That(arms[0].Binding, Is.TypeOf<ModeBinding<int>>());
  }

  public sealed class SingleCatalog : CatalogAbstract
  {
    public IItem<int> Value =>
      Declare(Item.Of<int>("Value").Bind(_ => new ModeBinding<int>(1, "fast")));
  }

  [TestCase("Agreeing", false)]
  [TestCase("Disagreeing", true)]
  [TestCase("Mixed", false)]
  [TestCase("Shared", false)]
  [TestCase("Unbound", false)]
  public void ArmsThatReportUnequalInvariants_Fail(string label, bool fails)
  {
    var catalog = Declared(new CountingServices());

    var errors = EnvironmentInvariantPreFlight.Judge(label, ArmsOf(catalog, label)).ToList();

    Assert.That(errors, Has.Count.EqualTo(fails ? 1 : 0));
  }

  [Test]
  public void ArmsThatDisagree_AreReportedWithTheInvariantsError_NamingEveryEnvironment()
  {
    var catalog = Declared(new CountingServices());

    var error = EnvironmentInvariantPreFlight
      .Judge("Disagreeing", ArmsOf(catalog, "Disagreeing"))
      .Single();

    var cause = (ModeVaries)((PreFlightError.External)error).Cause;
    Assert.That(cause.ItemLabel, Is.EqualTo("Disagreeing"));
    Assert.That(cause.Environments, Is.EqualTo(new[] { "Development", "Staging" }));
  }

  [Test]
  public void AHost_FailsPreFlight_WhenAnItemsArmsDisagree_InEveryEnvironment(
    [Values("Development", "Staging")] string environment
  )
  {
    var services = new ServiceCollection();
    services.AddSingleton(new SeedService(1));
    services.AddFlowthru(b =>
    {
      b.RegisterCatalog<ModeCatalog>().SelectEnvironment(environment);
      b.RegisterFlow<ModeCatalog>(
        "main",
        c =>
          FlowBuilder.CreateFlow(
            "main",
            p => p.AddStep<int, int>("copy", x => x, c.Agreeing, c.Unbound)
          )
      );
    });
    using var sp = services.BuildServiceProvider();

    var failed = Assert.Throws<PreFlightFailedException>(
      () => sp.GetRequiredService<IFlowthruService>().ResolveCheckTimings()
    );

    var cause = failed!.Errors.OfType<PreFlightError.External>().Single().Cause;
    Assert.That(cause, Is.InstanceOf<ModeVaries>());
    Assert.That(((ModeVaries)cause).ItemLabel, Is.EqualTo("Disagreeing"));
  }
}
