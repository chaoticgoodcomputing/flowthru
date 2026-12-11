using Flowthru.Validation.Runtime;

namespace Flowthru.Tests.Kits.Validation;

/// <summary>
/// Laws every <see cref="ICapacityConstrainable"/> dependency must satisfy:
/// <see cref="ICapacityConstrainable.ClampTo"/> only lowers capacities, as
/// the extension's own profile contributor reads them, and keeps the
/// dependency the same resource.
/// </summary>
/// <remarks>
/// A subclass builds a dependency with finite capacities above one
/// (<see cref="CreateDependency"/>) and reads a dependency's resolved
/// capacities the way the scheduler will (<see cref="ProfileOf"/>, usually
/// through the extension's <see cref="IServiceProfileContributor"/>).
/// </remarks>
[LawsFor(typeof(ICapacityConstrainable))]
public abstract class ICapacityConstrainableLaws
{
  /// <summary>A constrainable dependency whose capacities are finite and above one.</summary>
  protected abstract ICapacityConstrainable CreateDependency();

  /// <summary>The profile the scheduler resolves for <paramref name="dependency"/>.</summary>
  protected abstract ServiceProfile ProfileOf(IExtensionServiceDependency dependency);

  private (IExtensionServiceDependency Dependency, ICapacityConstrainable Constrainable) Create()
  {
    var constrainable = CreateDependency();
    Assert.That(constrainable, Is.InstanceOf<IExtensionServiceDependency>());
    return ((IExtensionServiceDependency)constrainable, constrainable);
  }

  /// <summary>Clamping to one lowers both capacities to at most one.</summary>
  [Test]
  public void ClampLowersLaw()
  {
    var (_, constrainable) = Create();

    var profile = ProfileOf(constrainable.ClampTo(1, 1));

    Assert.That(profile.Capacity, Is.LessThanOrEqualTo(1));
    Assert.That(profile.ReadCapacity, Is.LessThanOrEqualTo(1));
  }

  /// <summary>Clamping to no limit changes nothing: the ratchet only lowers.</summary>
  [Test]
  public void ClampNeverRaisesLaw()
  {
    var (dependency, constrainable) = Create();

    var clamped = ProfileOf(constrainable.ClampTo(int.MaxValue, int.MaxValue));

    Assert.That(clamped, Is.EqualTo(ProfileOf(dependency)));
  }

  /// <summary>Clamping twice is clamping once to the lower limits.</summary>
  [Test]
  public void ClampComposesLaw()
  {
    var (_, constrainable) = Create();

    var twice = ((ICapacityConstrainable)constrainable.ClampTo(3, 2)).ClampTo(2, 3);
    var once = constrainable.ClampTo(2, 2);

    Assert.That(ProfileOf(twice), Is.EqualTo(ProfileOf(once)));
  }

  /// <summary>The clamped dependency is the same resource: same id, same category.</summary>
  [Test]
  public void ClampKeepsTheResourceLaw()
  {
    var (dependency, constrainable) = Create();

    var clamped = constrainable.ClampTo(1, 1);

    Assert.That(clamped.DagId, Is.EqualTo(dependency.DagId));
    Assert.That(clamped.Category, Is.EqualTo(dependency.Category));
    Assert.That(
      clamped,
      Is.InstanceOf<ICapacityConstrainable>(),
      "A clamped dependency can be clamped again."
    );
  }
}
