using Flowthru.Validation.Runtime;

namespace Flowthru.Tests.Kits.Validation;

/// <summary>
/// Laws every <see cref="IServiceProfileProvider"/> must satisfy: every
/// dependency resolves to a profile with capacities of at least one; a
/// dependency nobody declared stays <see cref="ServiceProfile.Unbounded"/>
/// (gating is a no-op until a resource declares itself); a declared one
/// resolves to what was declared; and the answer is repeatable.
/// </summary>
[LawsFor(typeof(IServiceProfileProvider))]
public abstract class IServiceProfileProviderLaws
{
  /// <summary>Build the provider under test.</summary>
  protected abstract IServiceProfileProvider CreateProvider();

  /// <summary>
  /// A dependency the provider knows, with the profile it must resolve to,
  /// or <c>null</c> for a provider that knows none.
  /// </summary>
  protected abstract (ServiceDependency Dependency, ServiceProfile Expected)? Declared();

  private sealed class UndeclaredService;

  /// <summary>A dependency nobody declared resolves to the unbounded profile.</summary>
  [Test]
  public void UndeclaredIsUnboundedLaw()
  {
    var provider = CreateProvider();

    Assert.That(
      provider.Resolve(ServiceDependency.Of<UndeclaredService>()),
      Is.EqualTo(ServiceProfile.Unbounded)
    );
    Assert.That(
      provider.Resolve(ForeignServiceDependency.AsServiceDependency()),
      Is.EqualTo(ServiceProfile.Unbounded)
    );
  }

  /// <summary>A declared dependency resolves to its declared profile, repeatably.</summary>
  [Test]
  public void DeclaredResolvesAsDeclaredLaw()
  {
    if (Declared() is not var (dependency, expected))
    {
      Assert.Pass("The provider knows no dependency.");
      return;
    }
    var provider = CreateProvider();

    var first = provider.Resolve(dependency);
    var second = provider.Resolve(dependency);

    Assert.That(first, Is.EqualTo(expected));
    Assert.That(second, Is.EqualTo(first));
  }

  /// <summary>Every resolved profile allows at least one operation of each kind.</summary>
  [Test]
  public void CapacitiesArePositiveLaw()
  {
    var provider = CreateProvider();
    var dependencies = new List<ServiceDependency> { ServiceDependency.Of<UndeclaredService>() };
    if (Declared() is var (declared, _))
      dependencies.Add(declared);

    foreach (var profile in dependencies.Select(provider.Resolve))
    {
      Assert.That(profile.Capacity, Is.GreaterThanOrEqualTo(1));
      Assert.That(profile.ReadCapacity, Is.GreaterThanOrEqualTo(1));
    }
  }
}
