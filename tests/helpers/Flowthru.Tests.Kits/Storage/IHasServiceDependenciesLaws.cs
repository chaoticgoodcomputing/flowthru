using Flowthru.Data.Catalog;
using Flowthru.Data.Storage;
using Flowthru.Tests.Kits.Catalog;

namespace Flowthru.Tests.Kits.Storage;

/// <summary>
/// Laws every adapter implementing <see cref="IHasServiceDependencies"/>
/// must satisfy: it lists the shared services its reads and writes contend
/// on, without nulls or duplicates, without doing I/O, and an item over it
/// surfaces exactly that list for the scheduler to gate on.
/// </summary>
/// <remarks>
/// A subclass builds the adapter with <see cref="CreateAdapter"/>; building
/// it must not need the service to be reachable.
/// </remarks>
/// <typeparam name="T">The adapter's container type.</typeparam>
[LawsFor(typeof(IHasServiceDependencies))]
public abstract class IHasServiceDependenciesLaws<T>
  where T : notnull
{
  /// <summary>Build the adapter under test. Called once per law.</summary>
  protected abstract IStorageAdapter<T> CreateAdapter();

  private IHasServiceDependencies Subject()
  {
    var adapter = CreateAdapter();
    Assert.That(adapter, Is.InstanceOf<IHasServiceDependencies>());
    return (IHasServiceDependencies)adapter;
  }

  /// <summary>
  /// The adapter names each service once, the same on every read. An
  /// adapter whose storage uses no shared service (a composed adapter over a
  /// local file) answers with an empty list.
  /// </summary>
  [Test]
  public void ServiceDependenciesAreADistinctListLaw()
  {
    var subject = Subject();
    var dependencies = subject.ServiceDependencies;

    Assert.That(dependencies, Is.Not.Null.And.None.Null);
    Assert.That(dependencies, Is.Unique);
    Assert.That(subject.ServiceDependencies, Is.EqualTo(dependencies));
  }

  /// <summary>
  /// An item built over the adapter reports the adapter's dependencies as
  /// its own <see cref="INode.ServiceDependencies"/>.
  /// </summary>
  [Test]
  public void AnItemSurfacesTheAdaptersDependenciesLaw()
  {
    var adapter = CreateAdapter();

    var item = TestItems.Over("ServiceDependenciesLaws", adapter);

    Assert.That(
      item.ServiceDependencies,
      Is.EqualTo(((IHasServiceDependencies)adapter).ServiceDependencies)
    );
  }
}
