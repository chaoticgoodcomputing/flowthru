using Flowthru.Data.Catalog;
using Flowthru.Data.Storage;
using Flowthru.Tests.Kits.Catalog;

namespace Flowthru.Tests.Kits.Storage;

/// <summary>
/// Laws every adapter implementing <see cref="IHasStorageKind"/> must
/// satisfy: its kind is a canonical lowercase identifier, the same on every
/// read, and an item over it reports that kind for metadata renderers.
/// </summary>
/// <typeparam name="T">The adapter's container type.</typeparam>
[LawsFor(typeof(IHasStorageKind))]
public abstract class IHasStorageKindLaws<T>
  where T : notnull
{
  /// <summary>Build the adapter under test. Called once per law.</summary>
  protected abstract IStorageAdapter<T> CreateAdapter();

  /// <summary>
  /// The kind is a canonical identifier (lowercase letters, digits and
  /// dashes, starting with a letter), the same on every read: renderers map
  /// it by exact match.
  /// </summary>
  [Test]
  public void StorageKindIsACanonicalIdentifierLaw()
  {
    var adapter = CreateAdapter();
    Assert.That(adapter, Is.InstanceOf<IHasStorageKind>());
    var kind = ((IHasStorageKind)adapter).StorageKind;

    Assert.That(kind, Does.Match("^[a-z][a-z0-9-]*$"));
    Assert.That(((IHasStorageKind)adapter).StorageKind, Is.EqualTo(kind));
  }

  /// <summary>An item built over the adapter reports the adapter's kind.</summary>
  [Test]
  public void AnItemReportsTheAdaptersKindLaw()
  {
    var adapter = CreateAdapter();

    var item = TestItems.Over("StorageKindLaws", adapter);

    Assert.That(item.StorageKind(), Is.EqualTo(((IHasStorageKind)adapter).StorageKind));
  }
}
