using Flowthru.Core.Tests.Catalog;
using Flowthru.Data.Catalog;
using Flowthru.Diagnostics;
using Flowthru.Flow;
using Flowthru.Hosting;
using Flowthru.Validation.PreFlight;
using Flowthru.Validation.Runtime;
using Microsoft.Extensions.DependencyInjection;

namespace Flowthru.Core.Tests.Validation;

/// <summary>
/// Two catalog items that share a label fail pre-flight: labels key the
/// dependency graph, configuration overrides and recorded state.
/// </summary>
[TestFixture]
[Category("Validation")]
public class DuplicateItemLabelPreFlightTests
{
  public sealed class RawCatalog : CatalogAbstract
  {
    public IItem<int> Companies => Declare(Item.Of<int>("Companies").Bind(b => b.Literal(1)));

    public IItem<int> Result => Declare(Item.Of<int>("Result"));
  }

  public sealed class ReportingCatalog : CatalogAbstract
  {
    public IItem<int> Companies => Declare(Item.Of<int>("Companies").Bind(b => b.Literal(2)));
  }

  /// <summary>Two properties of one catalog share a label; a third aliases one.</summary>
  public sealed class SelfCollidingCatalog : CatalogAbstract
  {
    public IItem<int> First => Declare(Item.Of<int>("Shared").Bind(b => b.Literal(1)));

    public IItem<int> Second => Declare(Item.Of<int>("Shared").Bind(b => b.Literal(2)));

    public IItem<int> Alias => First;
  }

  /// <summary>An alias is one declaration, not a duplicate.</summary>
  public sealed class AliasingCatalog : CatalogAbstract
  {
    public IItem<int> Companies => Declare(Item.Of<int>("Companies").Bind(b => b.Literal(1)));

    public IItem<int> AlsoCompanies => Companies;
  }

  /// <summary>Names its item per environment: only the selected one counts.</summary>
  public sealed class StagedCatalog : CatalogAbstract<Stage>
  {
    public IItem<int> Seed =>
      Declare(
        Item.Of<int>(SelectedEnvironment is Stage.Staging ? "Companies" : "DevSeed")
          .Bind(b => b.Literal(3))
      );
  }

  private static ServiceProvider Host(Action<IFlowthruBuilder> register)
  {
    var services = new ServiceCollection();
    services.AddFlowthru(register);
    return services.BuildServiceProvider();
  }

  private static IReadOnlyList<PreFlightError> Check(ServiceProvider sp, params Type[] catalogs) =>
    DuplicateItemLabelPreFlight.Check(sp, catalogs);

  [Test]
  public void ALabelTwoCatalogsDeclare_IsOneError_NamingBoth()
  {
    using var sp = Host(b =>
    {
      b.RegisterCatalog<RawCatalog>();
      b.RegisterCatalog<ReportingCatalog>();
    });

    var errors = Check(sp, typeof(RawCatalog), typeof(ReportingCatalog));

    var error = (PreFlightError.DuplicateLabel)errors.Single();
    Assert.That(error.Label, Is.EqualTo("Companies"));
    Assert.That(error.Scope, Is.EqualTo(PreFlightError.DuplicateLabel.ItemScope));
    Assert.That(
      error.Declarations,
      Is.EqualTo(new[] { "RawCatalog.Companies", "ReportingCatalog.Companies" })
    );
    Assert.That(
      error.Message,
      Does.Contain("'Companies'").And.Contain("RawCatalog.Companies and ReportingCatalog.Companies")
    );
    Assert.That(
      PreFlightErrorClassifier.Classify(error).DiagnosticCode,
      Is.EqualTo(FlowthruDiagnosticCodes.PreFlightDuplicateLabel)
    );
  }

  [Test]
  public void TwoPropertiesOfOneCatalog_Collide_ButAnAliasDoesNot()
  {
    using var sp = Host(b => b.RegisterCatalog<SelfCollidingCatalog>());

    var error = (PreFlightError.DuplicateLabel)Check(sp, typeof(SelfCollidingCatalog)).Single();

    // Alias returns First's item, so the two are one declaration.
    Assert.That(error.Declarations, Has.Count.EqualTo(2));
    Assert.That(error.Declarations, Does.Contain("SelfCollidingCatalog.Second"));
  }

  [Test]
  public void AnAlias_IsOneDeclaration()
  {
    using var sp = Host(b => b.RegisterCatalog<AliasingCatalog>());

    Assert.That(Check(sp, typeof(AliasingCatalog)), Is.Empty);
  }

  [TestCase("Development", 0)]
  [TestCase("Staging", 1)]
  public void AnEnvironmentCatalog_CountsOnlyItsSelectedEnvironment(string environment, int errors)
  {
    using var sp = Host(b =>
    {
      b.RegisterCatalog<RawCatalog>();
      b.RegisterCatalog<StagedCatalog>().SelectEnvironment(environment);
    });

    Assert.That(Check(sp, typeof(RawCatalog), typeof(StagedCatalog)), Has.Count.EqualTo(errors));
  }

  [Test]
  public async Task ARun_FailsPreFlight_EvenWhenNoFlowUsesTheOtherDeclaration()
  {
    await using var sp = Host(b =>
    {
      b.RegisterCatalog<RawCatalog>();
      b.RegisterCatalog<ReportingCatalog>();
      b.RegisterFlow<RawCatalog>(
        "main",
        c =>
          FlowBuilder.CreateFlow(
            "main",
            p => p.AddStep<int, int>("copy", x => x, c.Companies, c.Result)
          )
      );
    });

    var result = await sp.GetRequiredService<IFlowthruService>()
      .RunAsync("main", new ExecutionOptions { ValidationDepth = ValidationDepth.None });

    Assert.That(result.IsSuccess, Is.False);
    var cause = ((RuntimeError.PreFlightFailed)result.FirstFailure!.Error).Cause;
    Assert.That(cause, Is.InstanceOf<PreFlightError.DuplicateLabel>());
    Assert.That(
      ((PreFlightError.DuplicateLabel)cause).Scope,
      Is.EqualTo(PreFlightError.DuplicateLabel.ItemScope)
    );
  }
}
