using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;
using Flowthru.Data.Storage;

namespace Flowthru.Tests.Kits.Catalog;

/// <summary>
/// Laws every <see cref="IItem"/> must satisfy: it names its data type,
/// <see cref="IItem.Exists"/> agrees with what was stored, and a view (an
/// item made from another, like <c>item.AsStream()</c> or
/// <c>item.InPlace()</c>) reports its origin's checks and storage facets, so
/// the engine judges and probes the data the view reads or writes.
/// </summary>
/// <remarks>
/// <para>
/// A subclass builds the item with <see cref="CreateItem"/> and stores a
/// well-formed value for it with <see cref="StoreSample"/> (through the item,
/// or through its origin when the view can't write). An item over typed data
/// derives from <see cref="IItemLaws{T}"/>, which adds the load law.
/// </para>
/// <para>
/// A view overrides <see cref="OriginOf"/> to return the item it was made
/// from, and <see cref="ExpectedPath"/> with the access path it gives.
/// </para>
/// </remarks>
[LawsFor(typeof(IItem))]
public abstract class IItemLaws : INodeLaws
{
  /// <inheritdoc/>
  protected sealed override INode CreateNode() => CreateItem();

  /// <summary>Build the item under test over empty storage. Called once per law.</summary>
  protected abstract IItem CreateItem();

  /// <summary>Store a well-formed value where <paramref name="item"/> reads it.</summary>
  protected abstract Task StoreSample(IItem item);

  /// <summary>The type <see cref="IItem.DataType"/> must report.</summary>
  protected abstract Type ExpectedDataType { get; }

  /// <summary>
  /// The item <paramref name="item"/> is a view of, or <c>null</c> when it
  /// isn't a view. The subclass keeps the origin it built in
  /// <see cref="CreateItem"/>.
  /// </summary>
  protected virtual IItem? OriginOf(IItem item) => null;

  /// <summary>
  /// The access path <see cref="ItemChecking.Path"/> reports for this item:
  /// <see cref="AccessPath.InMemory"/> for an item used whole.
  /// </summary>
  protected virtual AccessPath ExpectedPath => new AccessPath.InMemory();

  /// <summary>
  /// The storage facets a view reports, given its origin's: the origin's
  /// own, unless the view hides a capability on purpose.
  /// </summary>
  protected virtual StorageFacets ExpectedFacets(StorageFacets origin) => origin;

  /// <summary>
  /// <c>false</c> for an item whose storage exists before anything is
  /// stored (configuration, say).
  /// </summary>
  protected virtual bool StartsEmpty => true;

  /// <summary>
  /// <c>false</c> for an item that keeps nothing it could report through
  /// <see cref="IItem.Exists"/> (a write-through sink).
  /// </summary>
  protected virtual bool HasStoredState => true;

  /// <summary>
  /// <c>false</c> for an item whose <see cref="INode.Validate"/> doesn't
  /// judge stored data (a sink, say).
  /// </summary>
  protected virtual bool ValidatesStoredData => true;

  /// <summary><see cref="IItem.DataType"/> is the item's data type.</summary>
  [Test]
  public void DataTypeIsTheItemsTypeLaw()
  {
    Assert.That(CreateItem().DataType, Is.EqualTo(ExpectedDataType));
  }

  /// <summary>Over empty storage, the item doesn't exist yet.</summary>
  [Test]
  public async Task NothingExistsBeforeAStoreLaw()
  {
    if (!StartsEmpty)
      Assert.Pass("The item's storage exists before anything is stored.");

    Assert.That(await Ok(CreateItem().Exists()), Is.False);
  }

  /// <summary>Once a value is stored, the item exists.</summary>
  [Test]
  public async Task ExistsAfterAStoreLaw()
  {
    if (!HasStoredState)
      Assert.Pass("The item keeps no stored state.");
    var item = CreateItem();

    await StoreSample(item);

    Assert.That(await Ok(item.Exists()), Is.True);
  }

  /// <summary>Validating well-formed stored data finds no errors.</summary>
  [Test]
  public async Task ValidateOnStoredDataPassesLaw()
  {
    if (!ValidatesStoredData)
      Assert.Pass("The item's Validate doesn't judge stored data.");
    var item = CreateItem();
    await StoreSample(item);

    var result = await Ok(item.Validate());

    Assert.That(result.Errors, Is.Empty);
  }

  /// <summary>
  /// <see cref="IItem.Checking"/> reports the access path of this use, the
  /// same on every read.
  /// </summary>
  [Test]
  public void CheckingNamesTheAccessPathLaw()
  {
    var item = CreateItem();

    Assert.That(item.Checking, Is.Not.Null);
    Assert.That(item.Checking.Path, Is.EqualTo(ExpectedPath));
    Assert.That(item.Checking, Is.EqualTo(item.Checking));
  }

  /// <summary>
  /// A view carries its origin's checks: its <see cref="IItem.Checking"/> is
  /// the origin's, changing at most the path. A view that dropped them
  /// would let its reads and writes skip the origin's checks.
  /// </summary>
  [Test]
  public void AViewCarriesItsOriginsChecksLaw()
  {
    var item = CreateItem();
    if (OriginOf(item) is not { } origin)
    {
      Assert.Pass("Not a view.");
      return;
    }

    Assert.That(item.Checking with { Path = origin.Checking.Path }, Is.EqualTo(origin.Checking));
  }

  /// <summary>The storage facets are the same on every read.</summary>
  [Test]
  public void StorageFacetsAreStableLaw()
  {
    var item = CreateItem();

    Assert.That(item.StorageFacets, Is.Not.Null);
    Assert.That(item.StorageFacets, Is.EqualTo(item.StorageFacets));
  }

  /// <summary>
  /// A view reports its origin's storage facets (fingerprint, count, bulk
  /// endpoints, storage kind), so the cache and the engine see the storage
  /// the view reads.
  /// </summary>
  [Test]
  public void AViewReportsItsOriginsStorageFacetsLaw()
  {
    var item = CreateItem();
    if (OriginOf(item) is not { } origin)
    {
      Assert.Pass("Not a view.");
      return;
    }

    Assert.That(item.StorageFacets, Is.EqualTo(ExpectedFacets(origin.StorageFacets)));
  }
}

/// <summary>
/// <see cref="IItemLaws"/> for an <see cref="IItem{T}"/>: its data type is
/// <typeparamref name="T"/>, and after a store <see cref="IItem{T}.Load"/>
/// gives back what was stored.
/// </summary>
/// <remarks>
/// A subclass says what a load should observe with <see cref="SampleObserved"/>
/// and how to observe a loaded value with <see cref="Observe"/> (a stream is
/// compiled to its rows, say). An item that can't be read (a write-through
/// sink) overrides <see cref="Readable"/>.
/// </remarks>
/// <typeparam name="T">The item's data type.</typeparam>
[LawsFor(typeof(IItem<>))]
public abstract class IItemLaws<T> : IItemLaws
{
  /// <inheritdoc/>
  protected abstract override IItem<T> CreateItem();

  /// <inheritdoc/>
  protected sealed override Type ExpectedDataType => typeof(T);

  /// <inheritdoc/>
  protected sealed override Task StoreSample(IItem item) => StoreSample((IItem<T>)item);

  /// <summary>Store a well-formed value where <paramref name="item"/> reads it.</summary>
  protected abstract Task StoreSample(IItem<T> item);

  /// <summary>What observing a load after <see cref="StoreSample(IItem{T})"/> gives.</summary>
  protected abstract object? SampleObserved { get; }

  /// <summary>Turn a loaded value into something comparable; the value itself by default.</summary>
  protected virtual Task<object?> Observe(T loaded) => Task.FromResult<object?>(loaded);

  /// <summary><c>false</c> for an item that can only be written.</summary>
  protected virtual bool Readable => true;

  /// <summary>
  /// After a store, <see cref="IItem.Exists"/> is <c>true</c> and
  /// <see cref="IItem{T}.Load"/> gives back what was stored.
  /// </summary>
  [Test]
  public async Task LoadAgreesWithExistsAfterAStoreLaw()
  {
    if (!Readable)
      Assert.Pass("The item can only be written.");
    var item = CreateItem();

    await StoreSample(item);

    Assert.That(await Ok(item.Exists()), Is.True);
    Assert.That(await Observe(await Ok(item.Load())), Is.EqualTo(SampleObserved));
  }
}
