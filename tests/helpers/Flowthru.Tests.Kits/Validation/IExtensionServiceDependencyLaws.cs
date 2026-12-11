using Flowthru.Validation.Runtime;

namespace Flowthru.Tests.Kits.Validation;

/// <summary>
/// Laws every <see cref="IExtensionServiceDependency"/> must satisfy. The
/// scheduler keys conflict gating on <see cref="IExtensionServiceDependency.DagId"/>,
/// so two dependencies on one resource must share it and it must never
/// collide with another extension's; pre-flight finds the dispatcher by
/// <see cref="IExtensionServiceDependency.Category"/>.
/// </summary>
/// <remarks>
/// A subclass builds a dependency on one resource with <see cref="CreateDependency"/>
/// (twice, independently, it must be the same resource) and, when the
/// extension has more than one resource, a dependency on another with
/// <see cref="CreateOtherResource"/>.
/// </remarks>
[LawsFor(typeof(IExtensionServiceDependency))]
public abstract class IExtensionServiceDependencyLaws
{
  /// <summary>A dependency on one resource. Each call builds it afresh.</summary>
  protected abstract IExtensionServiceDependency CreateDependency();

  /// <summary>
  /// A dependency on a different resource of the same extension, or
  /// <c>null</c> when the extension has a single shared resource.
  /// </summary>
  protected abstract IExtensionServiceDependency? CreateOtherResource();

  /// <summary>
  /// The id is namespaced <c>&lt;extension&gt;:&lt;resource&gt;</c>, so it
  /// can't collide with a C# service's type name or another extension's id.
  /// </summary>
  [Test]
  public void DagIdIsNamespacedLaw()
  {
    var id = CreateDependency().DagId;

    Assert.That(
      id,
      Does.Match("^[a-z][a-z0-9.-]*:.+$"),
      $"DagId '{id}' should be '<extension>:<resource>'."
    );
  }

  /// <summary>Category and display name are non-blank; the category is a lower-case token.</summary>
  [Test]
  public void CategoryAndDisplayNameLaw()
  {
    var dependency = CreateDependency();

    Assert.That(dependency.DisplayName, Is.Not.Null.And.Not.Empty);
    Assert.That(dependency.Category, Does.Match("^[a-z][a-z0-9.-]*$"));
  }

  /// <summary>Two dependencies on the same resource have the same id and category.</summary>
  [Test]
  public void SameResourceSameIdLaw()
  {
    var first = CreateDependency();
    var second = CreateDependency();

    Assert.That(second.DagId, Is.EqualTo(first.DagId));
    Assert.That(second.Category, Is.EqualTo(first.Category));
  }

  /// <summary>Dependencies on different resources have different ids, in the same category.</summary>
  [Test]
  public void OtherResourceOtherIdLaw()
  {
    if (CreateOtherResource() is not { } other)
    {
      Assert.Pass("The extension has one shared resource.");
      return;
    }
    var dependency = CreateDependency();

    Assert.That(other.DagId, Is.Not.EqualTo(dependency.DagId));
    Assert.That(other.Category, Is.EqualTo(dependency.Category));
  }

  /// <summary>Wrapped as Core's service dependency, it keeps its id and name.</summary>
  [Test]
  public void WrapsAsCoreServiceDependencyLaw()
  {
    var dependency = CreateDependency();
    var wrapped = new ServiceDependency.External(dependency);

    Assert.That(wrapped.DagId, Is.EqualTo(dependency.DagId));
    Assert.That(wrapped.DisplayName, Is.EqualTo(dependency.DisplayName));
  }
}
