using Flowthru.Validation.Runtime;

namespace Flowthru.Tests.Kits.Validation;

/// <summary>
/// Laws every <see cref="IFlowServiceInspector{TService}"/> must satisfy: a
/// healthy service passes, a broken one fails, and either way the answer is
/// a result built with <see cref="Inspect"/>, never an exception, and the
/// same each time.
/// </summary>
/// <typeparam name="TService">The service the inspector probes.</typeparam>
[LawsFor(typeof(IFlowServiceInspector<>))]
public abstract class IFlowServiceInspectorLaws<TService>
  where TService : notnull
{
  /// <summary>Build the inspector under test.</summary>
  protected abstract IFlowServiceInspector<TService> CreateInspector();

  /// <summary>A service the inspector should pass.</summary>
  protected abstract TService HealthyService();

  /// <summary>A service the inspector should fail, or <c>null</c> when it can't tell.</summary>
  protected abstract TService? BrokenService();

  /// <summary>A healthy service passes.</summary>
  [Test]
  public async Task PassesAHealthyServiceLaw()
  {
    var result = await CreateInspector().InspectAsync(HealthyService(), CancellationToken.None);

    Assert.That(result, Is.EqualTo(Inspect.Pass()));
  }

  /// <summary>A broken service fails with a result, not an exception.</summary>
  [Test]
  public async Task FailsABrokenServiceLaw()
  {
    if (BrokenService() is not { } broken)
    {
      Assert.Pass("The inspector has no failing case.");
      return;
    }

    var result = await CreateInspector().InspectAsync(broken, CancellationToken.None);

    Assert.That(result, Is.Not.EqualTo(Inspect.Pass()));
    Assert.That(result, Is.Not.EqualTo(default(InspectionResult)), "Build results with Inspect.");
  }

  /// <summary>Inspecting the same service twice gives the same verdict.</summary>
  [Test]
  public async Task ResultIsRepeatableLaw()
  {
    var inspector = CreateInspector();
    var service = BrokenService() ?? HealthyService();

    var first = await inspector.InspectAsync(service, CancellationToken.None);
    var second = await inspector.InspectAsync(service, CancellationToken.None);

    Assert.That(second == Inspect.Pass(), Is.EqualTo(first == Inspect.Pass()));
  }
}
