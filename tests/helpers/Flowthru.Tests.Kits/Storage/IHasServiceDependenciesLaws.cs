using Flowthru.Data.Catalog;
using Flowthru.Data.Storage;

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
  /// The adapter names at least one service (it implements the facet
  /// because it has one), each once, the same on every read.
  /// </summary>
  [Test]
  public void ServiceDependenciesAreADistinctListLaw()
  {
    var subject = Subject();
    var dependencies = subject.ServiceDependencies;

    Assert.That(dependencies, Is.Not.Empty.And.None.Null);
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

    var item = new Item<T>("ServiceDependenciesLaws", adapter);

    Assert.That(
      item.ServiceDependencies,
      Is.EqualTo(((IHasServiceDependencies)adapter).ServiceDependencies)
    );
  }
}
