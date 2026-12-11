using Flowthru.Step.Python;
using Flowthru.Tests.Kits;

namespace Flowthru.Extensions.Python.Tests.Laws;

/// <summary>
/// Laws every <see cref="IPythonCapability"/> must satisfy: its requirements
/// name each package once, each with a reason the pre-flight diagnostic can
/// print, and are the same every time they're read (the requirements hook and
/// the analyzer must agree).
/// </summary>
[LawsFor(typeof(IPythonCapability))]
public abstract class IPythonCapabilityLaws
{
  /// <summary>Build the capability under test.</summary>
  protected abstract IPythonCapability CreateCapability();

  /// <summary>Each package appears once, with a reason.</summary>
  [Test]
  public void RequirementsAreWellFormedLaw()
  {
    var requirements = CreateCapability().Requirements;

    Assert.That(requirements, Is.Not.Null);
    Assert.That(requirements.Select(r => r.Package), Is.Unique.And.All.Not.Null.And.All.Not.Empty);
    Assert.That(requirements.Select(r => r.Reason), Is.All.Not.Null.And.All.Not.Empty);
  }

  /// <summary>Reading the requirements twice, or from another instance, gives the same list.</summary>
  [Test]
  public void RequirementsAreStableLaw()
  {
    var capability = CreateCapability();
    var first = capability.Requirements;

    Assert.That(capability.Requirements, Is.EqualTo(first));
    Assert.That(CreateCapability().Requirements, Is.EqualTo(first));
  }
}
