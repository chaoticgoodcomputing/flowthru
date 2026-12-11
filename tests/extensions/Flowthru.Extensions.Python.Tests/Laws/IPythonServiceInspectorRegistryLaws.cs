using Flowthru.Step.Python;
using Flowthru.Tests.Kits;

namespace Flowthru.Extensions.Python.Tests.Laws;

/// <summary>
/// Laws every <see cref="IPythonServiceInspectorRegistry"/> must satisfy:
/// every service registered on <see cref="PythonRuntimeOptions"/> is listed
/// and found by its exact class path, and an unregistered path is a miss,
/// not an exception.
/// </summary>
[LawsFor(typeof(IPythonServiceInspectorRegistry))]
public abstract class IPythonServiceInspectorRegistryLaws
{
  /// <summary>Build the registry from <paramref name="options"/>.</summary>
  protected abstract IPythonServiceInspectorRegistry CreateRegistry(PythonRuntimeOptions options);

  private static PythonRuntimeOptions TwoServices()
  {
    var options = new PythonRuntimeOptions();
    options.RegisterService("laws.services.Alpha", s => s.WithInspector("laws.inspectors.alpha"));
    options.RegisterService("laws.services.Beta", s => s.WithInspector("laws.inspectors.beta"));
    return options;
  }

  /// <summary>Every registered service is listed, once.</summary>
  [Test]
  public void ListsEveryRegistrationLaw()
  {
    var registry = CreateRegistry(TwoServices());

    Assert.That(
      registry.Registrations.Select(r => r.ServiceClassPath),
      Is.EquivalentTo(new[] { "laws.services.Alpha", "laws.services.Beta" })
    );
  }

  /// <summary>A registered class path finds its registration, with its inspector.</summary>
  [Test]
  public void FindsByClassPathLaw()
  {
    var registry = CreateRegistry(TwoServices());

    Assert.That(registry.TryGet("laws.services.Beta", out var registration), Is.True);
    Assert.That(registration!.ServiceClassPath, Is.EqualTo("laws.services.Beta"));
    Assert.That(registration.InspectorModule, Is.EqualTo("laws.inspectors.beta"));
  }

  /// <summary>An unregistered class path, or one differing only in case, is a miss with no registration.</summary>
  [Test]
  public void UnregisteredIsAMissLaw()
  {
    var registry = CreateRegistry(TwoServices());

    Assert.That(registry.TryGet("laws.services.Gamma", out var missing), Is.False);
    Assert.That(missing, Is.Null);
    Assert.That(
      registry.TryGet("laws.services.alpha", out _),
      Is.False,
      "Lookups are by exact class path."
    );
  }

  /// <summary>A registry built from no registrations lists none.</summary>
  [Test]
  public void EmptyOptionsListNothingLaw() =>
    Assert.That(CreateRegistry(new PythonRuntimeOptions()).Registrations, Is.Empty);
}
