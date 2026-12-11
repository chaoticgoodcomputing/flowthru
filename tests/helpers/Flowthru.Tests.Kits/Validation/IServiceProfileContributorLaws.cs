using Flowthru.Validation.Runtime;

namespace Flowthru.Tests.Kits.Validation;

/// <summary>
/// Laws every <see cref="IServiceProfileContributor"/> must satisfy: it
/// speaks for its own resources with a usable profile, stays silent
/// (<c>null</c>) on everyone else's, and answers the same way each time.
/// Contributors are folded by conservative meet, so a contributor that
/// answers for a dependency it doesn't own throttles another extension's
/// steps.
/// </summary>
[LawsFor(typeof(IServiceProfileContributor))]
public abstract class IServiceProfileContributorLaws
{
  /// <summary>Build the contributor under test.</summary>
  protected abstract IServiceProfileContributor CreateContributor();

  /// <summary>A dependency the contributor speaks for.</summary>
  protected abstract ServiceDependency OwnDependency();

  private sealed class UnrelatedService;

  /// <summary>Its own dependency gets a profile with capacities of at least one.</summary>
  [Test]
  public void SpeaksForItsOwnLaw()
  {
    var profile = CreateContributor().Contribute(OwnDependency());

    Assert.That(profile, Is.Not.Null);
    Assert.That(profile!.Capacity, Is.GreaterThanOrEqualTo(1));
    Assert.That(profile.ReadCapacity, Is.GreaterThanOrEqualTo(1));
  }

  /// <summary>A C# service or another extension's dependency gets no answer.</summary>
  [Test]
  public void SilentOnOthersLaw()
  {
    var contributor = CreateContributor();

    Assert.That(contributor.Contribute(ServiceDependency.Of<UnrelatedService>()), Is.Null);
    Assert.That(contributor.Contribute(ForeignServiceDependency.AsServiceDependency()), Is.Null);
  }

  /// <summary>The same dependency gets the same profile each time.</summary>
  [Test]
  public void AnswerIsRepeatableLaw()
  {
    var contributor = CreateContributor();

    Assert.That(
      contributor.Contribute(OwnDependency()),
      Is.EqualTo(contributor.Contribute(OwnDependency()))
    );
  }
}
