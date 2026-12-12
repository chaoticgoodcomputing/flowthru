using Flowthru.Validation.Runtime;
using static Flowthru.Tests.Kits.Validation.PreFlightVerdicts;

namespace Flowthru.Tests.Kits.Validation;

/// <summary>
/// Laws every <see cref="IServiceDependencyDispatcher"/> must satisfy: its
/// <see cref="IServiceDependencyDispatcher.Category"/> is the category of the
/// dependencies it inspects, inspecting one reaches a verdict, and a
/// dependency it can't handle is reported as a pre-flight error, never
/// thrown.
/// </summary>
[LawsFor(typeof(IServiceDependencyDispatcher))]
public abstract class IServiceDependencyDispatcherLaws
{
  /// <summary>Build the dispatcher under test.</summary>
  protected abstract IServiceDependencyDispatcher CreateDispatcher();

  /// <summary>A dependency of the dispatcher's category that it can inspect.</summary>
  protected abstract IExtensionServiceDependency OwnDependency();

  /// <summary>The category is a non-blank token, and the one its dependencies carry.</summary>
  [Test]
  public void CategoryMatchesItsDependenciesLaw()
  {
    var dispatcher = CreateDispatcher();

    Assert.That(dispatcher.Category, Does.Match("^[a-z][a-z0-9.-]*$"));
    Assert.That(OwnDependency().Category, Is.EqualTo(dispatcher.Category));
  }

  /// <summary>Inspecting its own dependency reaches a verdict (pass or errors), not a failed effect.</summary>
  [Test]
  public async Task InspectsItsOwnLaw()
  {
    var dispatcher = CreateDispatcher();
    var dependency = OwnDependency();

    var verdict = await VerdictOf(() => dispatcher.Inspect(dependency), dispatcher.Category);

    Assert.That(
      ErrorsOf(verdict),
      Has.All.Matches<Flowthru.Validation.PreFlight.PreFlightError>(e =>
        !string.IsNullOrWhiteSpace(e.Message)
      )
    );
  }

  /// <summary>
  /// A dependency it wasn't built for (routed to it by mistake) is reported
  /// as an error in the verdict, not thrown.
  /// </summary>
  [Test]
  public async Task MisroutedDependencyIsAnErrorLaw()
  {
    var dispatcher = CreateDispatcher();

    var verdict = await VerdictOf(
      () => dispatcher.Inspect(new ForeignServiceDependency()),
      dispatcher.Category
    );

    Assert.That(verdict.IsValid, Is.False);
  }
}
