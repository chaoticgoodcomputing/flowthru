using Flowthru.Data.Storage;
using Flowthru.Prelude;
using Flowthru.Validation.Runtime;

namespace Flowthru.Tests.Kits.Storage;

/// <summary>
/// Laws every <see cref="ISupportsNativePublish"/> store must satisfy, and
/// the <see cref="IStagedPublish"/> it hands back. Whether a staging store
/// pairs is decided from the two descriptions alone, never for itself or a
/// foreign kind of store. A staged publish is invisible until published,
/// replaces the store's data when published, leaves it as it was when
/// discarded, and leaves the staging store's data where it was.
/// </summary>
/// <remarks>
/// A subclass builds a store at a named place and a staging store that pairs
/// with it, and reads and writes their rows (<see cref="Write"/>,
/// <see cref="Read"/>) through its own means.
/// </remarks>
/// <typeparam name="TRow">The row type the stores hold.</typeparam>
[LawsFor(typeof(ISupportsNativePublish))]
[LawsFor(typeof(IStagedPublish))]
public abstract class ISupportsNativePublishLaws<TRow>
{
  /// <summary>A store at the place named <paramref name="name"/>; the same name, the same place.</summary>
  protected abstract ISupportsNativePublish CreateStore(string name);

  /// <summary>A staging store that the store named <paramref name="name"/> can publish from.</summary>
  protected abstract ISupportsNativePublish CreateStaging(string name);

  /// <summary>Replace <paramref name="store"/>'s rows with <paramref name="rows"/>, committed.</summary>
  protected abstract Task Write(ISupportsNativePublish store, IReadOnlyList<TRow> rows);

  /// <summary><paramref name="store"/>'s committed rows, as another reader sees them.</summary>
  protected abstract Task<IReadOnlyList<TRow>> Read(ISupportsNativePublish store);

  /// <summary>Some rows (two or more).</summary>
  protected abstract IReadOnlyList<TRow> Rows();

  /// <summary>Other rows than <see cref="Rows"/>.</summary>
  protected abstract IReadOnlyList<TRow> OtherRows();

  private static async Task<T> Ok<T>(FlowIO<T> io)
  {
    var result = await io.Run();
    Assert.That(
      result,
      Is.InstanceOf<EffResult<T>.Success>(),
      () => $"Expected success, got {result}."
    );
    return ((EffResult<T>.Success)result).Value;
  }

  /// <summary>A store can publish from the staging store paired with it.</summary>
  [Test]
  public void PairsWithItsStagingLaw()
  {
    Assert.That(CreateStore("orders").CanPublishNativelyFrom(CreateStaging("orders")), Is.True);
  }

  /// <summary>A store never publishes from itself, nor from another description of its own place.</summary>
  [Test]
  public void NeverPairsWithItselfLaw()
  {
    var store = CreateStore("orders");

    Assert.That(store.CanPublishNativelyFrom(store), Is.False);
    Assert.That(store.CanPublishNativelyFrom(CreateStore("orders")), Is.False);
  }

  /// <summary>A foreign kind of store never pairs: the store can't reach its data.</summary>
  [Test]
  public void NeverPairsWithAForeignStoreLaw()
  {
    Assert.That(CreateStore("orders").CanPublishNativelyFrom(new ForeignStore()), Is.False);
  }

  /// <summary>A staged publish is out of sight: the store keeps its rows until it is published.</summary>
  [Test]
  public async Task AStagedPublishIsInvisibleUntilPublishedLaw()
  {
    var store = CreateStore("orders");
    var staging = CreateStaging("orders");
    await Write(store, OtherRows());
    await Write(staging, Rows());

    var staged = await Ok(store.StagePublishFrom(staging));
    var during = await Read(store);
    await Ok(staged.Publish());

    Assert.That(during, Is.EquivalentTo(OtherRows()));
    Assert.That(await Read(store), Is.EquivalentTo(Rows()));
  }

  /// <summary>Publishing replaces the store's rows and leaves the staging store's where they were.</summary>
  [Test]
  public async Task PublishReplacesTheRowsAndKeepsTheStagingRowsLaw()
  {
    var store = CreateStore("orders");
    var staging = CreateStaging("orders");
    await Write(store, OtherRows());
    await Write(staging, Rows());

    await Ok((await Ok(store.StagePublishFrom(staging))).Publish());

    Assert.That(await Read(store), Is.EquivalentTo(Rows()));
    Assert.That(await Read(staging), Is.EquivalentTo(Rows()));
  }

  /// <summary>Discarding leaves the store's rows as they were.</summary>
  [Test]
  public async Task DiscardLeavesTheStoreAsItWasLaw()
  {
    var store = CreateStore("orders");
    var staging = CreateStaging("orders");
    await Write(store, OtherRows());
    await Write(staging, Rows());

    await Ok((await Ok(store.StagePublishFrom(staging))).Discard());

    Assert.That(await Read(store), Is.EquivalentTo(OtherRows()));
  }

  private sealed class ForeignStore : ISupportsNativePublish
  {
    public bool CanPublishNativelyFrom(ISupportsNativePublish staging) => false;

    public FlowIO<IStagedPublish> StagePublishFrom(ISupportsNativePublish staging) =>
      FlowIO.Fail<IStagedPublish>(
        new RuntimeError.External("ForeignStore", new NotSupportedException())
      );
  }
}
