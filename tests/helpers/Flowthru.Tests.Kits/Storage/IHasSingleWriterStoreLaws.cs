using Flowthru.Data.Storage;

namespace Flowthru.Tests.Kits.Storage;

/// <summary>
/// Laws every adapter implementing <see cref="IHasSingleWriterStore"/> must
/// satisfy: it names its store the same way on every read, without doing
/// I/O; two adapters over the same store name it the same; and adapters
/// over different stores don't.
/// </summary>
/// <remarks>
/// A subclass builds the adapters; building them must not need the store to
/// be reachable. <see cref="ExpectedSingleWriter"/> says whether the store
/// the kit is run against admits one writer at a time.
/// </remarks>
/// <typeparam name="T">The adapters' container type.</typeparam>
[LawsFor(typeof(IHasSingleWriterStore))]
public abstract class IHasSingleWriterStoreLaws<T>
{
  /// <summary>Build an adapter over the store under test. Called more than once per law.</summary>
  protected abstract IStorageAdapter<T> CreateAdapter();

  /// <summary>
  /// Build an adapter over a different store of the same kind, or
  /// <c>null</c> when the subclass can't.
  /// </summary>
  protected abstract IStorageAdapter<T>? CreateAdapterOverAnotherStore();

  /// <summary><c>true</c> when the store under test admits one writer at a time.</summary>
  protected abstract bool ExpectedSingleWriter { get; }

  private static IHasSingleWriterStore Subject(IStorageAdapter<T> adapter)
  {
    Assert.That(adapter, Is.InstanceOf<IHasSingleWriterStore>());
    return (IHasSingleWriterStore)adapter;
  }

  /// <summary>
  /// The adapter names a store exactly when its store admits one writer at a
  /// time, and names it the same on every read.
  /// </summary>
  [Test]
  public void TheStoreIsNamedOnlyWhenItAdmitsOneWriterLaw()
  {
    var subject = Subject(CreateAdapter());
    var store = subject.SingleWriterStore;

    Assert.That(store is not null, Is.EqualTo(ExpectedSingleWriter));
    if (store is not null)
      Assert.That(store, Is.Not.Empty);
    Assert.That(subject.SingleWriterStore, Is.EqualTo(store));
  }

  /// <summary>Two adapters over the same store name it the same.</summary>
  [Test]
  public void AdaptersOverOneStoreAgreeLaw()
  {
    Assert.That(
      Subject(CreateAdapter()).SingleWriterStore,
      Is.EqualTo(Subject(CreateAdapter()).SingleWriterStore)
    );
  }

  /// <summary>Adapters over different single-writer stores name different stores.</summary>
  [Test]
  public void AdaptersOverDifferentStoresDifferLaw()
  {
    var other = ExpectedSingleWriter ? CreateAdapterOverAnotherStore() : null;
    if (other is null)
      Assert.Ignore("The store under test admits concurrent writers, or has no other store.");
    Assert.That(
      Subject(other!).SingleWriterStore,
      Is.Not.EqualTo(Subject(CreateAdapter()).SingleWriterStore)
    );
  }
}
