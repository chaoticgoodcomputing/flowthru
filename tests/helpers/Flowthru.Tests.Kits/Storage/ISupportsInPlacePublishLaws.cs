using Flowthru.Data.Storage;
using Flowthru.Prelude;

namespace Flowthru.Tests.Kits.Storage;

/// <summary>
/// Laws every <see cref="ISupportsInPlacePublish"/> store must satisfy. Whether
/// a staging store pairs is decided from the two descriptions alone, never
/// for itself or a foreign kind of store; publishing moves the staging data
/// over this store's, which the staging store then no longer holds.
/// </summary>
/// <remarks>
/// A subclass builds a store at a named place and a staging store that pairs
/// with it. When the stores are <see cref="IStorageMedium"/>s the kit reads
/// and writes their data itself; otherwise the subclass overrides
/// <see cref="Write"/> and <see cref="Read"/>.
/// </remarks>
[LawsFor(typeof(ISupportsInPlacePublish))]
public abstract class ISupportsInPlacePublishLaws
{
  /// <summary>An empty directory, fresh per test, that the stores may name.</summary>
  protected string Scratch { get; private set; } = null!;

  [SetUp]
  public void CreateScratch()
  {
    Scratch = Path.Combine(Path.GetTempPath(), $"flowthru-inplace-laws-{Guid.NewGuid():N}");
    Directory.CreateDirectory(Scratch);
  }

  [TearDown]
  public void DeleteScratch()
  {
    if (Directory.Exists(Scratch))
      Directory.Delete(Scratch, recursive: true);
  }

  /// <summary>A store at the place named <paramref name="name"/>; the same name, the same place.</summary>
  protected abstract ISupportsInPlacePublish CreateStore(string name);

  /// <summary>A staging store that the store named <paramref name="name"/> can publish from.</summary>
  protected abstract ISupportsInPlacePublish CreateStaging(string name);

  /// <summary>Write <paramref name="bytes"/> as <paramref name="store"/>'s data.</summary>
  protected virtual async Task Write(ISupportsInPlacePublish store, byte[] bytes) =>
    await Ok(Medium(store).WriteStream(new MemoryStream(bytes)));

  /// <summary><paramref name="store"/>'s data, or <c>null</c> when it holds none.</summary>
  protected virtual async Task<byte[]?> Read(ISupportsInPlacePublish store)
  {
    var medium = Medium(store);
    if (!await Ok(medium.Exists()))
      return null;
    await using var stream = await Ok(medium.ReadStream());
    using var copy = new MemoryStream();
    await stream.CopyToAsync(copy);
    return copy.ToArray();
  }

  private static IStorageMedium Medium(ISupportsInPlacePublish store) =>
    store as IStorageMedium
    ?? throw new InvalidOperationException(
      $"{store.GetType().Name} isn't a storage medium; override Write and Read."
    );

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
    Assert.That(CreateStore("orders").CanPublishInPlaceFrom(CreateStaging("orders")), Is.True);
  }

  /// <summary>A store never publishes from itself, nor from another description of its own place.</summary>
  [Test]
  public void NeverPairsWithItselfLaw()
  {
    var store = CreateStore("orders");

    Assert.That(store.CanPublishInPlaceFrom(store), Is.False);
    Assert.That(store.CanPublishInPlaceFrom(CreateStore("orders")), Is.False);
  }

  /// <summary>A foreign kind of store never pairs: the store can't take its data without a copy.</summary>
  [Test]
  public void NeverPairsWithAForeignStoreLaw()
  {
    Assert.That(CreateStore("orders").CanPublishInPlaceFrom(new ForeignStore()), Is.False);
  }

  /// <summary>Deciding whether two stores pair is pre-flight work: it touches nothing.</summary>
  [Test]
  public void PairingDoesNoIoLaw()
  {
    _ = CreateStore("orders").CanPublishInPlaceFrom(CreateStaging("orders"));

    Assert.That(Directory.EnumerateFileSystemEntries(Scratch), Is.Empty);
  }

  /// <summary>Publishing gives the store the staging data, which the staging store no longer holds.</summary>
  [Test]
  public async Task PublishMovesTheDataLaw()
  {
    var store = CreateStore("orders");
    var staging = CreateStaging("orders");
    await Write(staging, [4, 8, 15]);

    await Ok(store.PublishInPlaceFrom(staging));

    Assert.That(await Read(store), Is.EqualTo(new byte[] { 4, 8, 15 }));
    Assert.That(await Read(staging), Is.Null, "The staging store must no longer hold the data.");
  }

  /// <summary>Publishing replaces the data the store already held.</summary>
  [Test]
  public async Task PublishReplacesTheStoredDataLaw()
  {
    var store = CreateStore("orders");
    var staging = CreateStaging("orders");
    await Write(store, [1, 1, 1, 1]);
    await Write(staging, [2, 3]);

    await Ok(store.PublishInPlaceFrom(staging));

    Assert.That(await Read(store), Is.EqualTo(new byte[] { 2, 3 }));
  }

  private sealed class ForeignStore : ISupportsInPlacePublish
  {
    public bool CanPublishInPlaceFrom(ISupportsInPlacePublish staging) => false;

    public FlowIO<FlowUnit> PublishInPlaceFrom(ISupportsInPlacePublish staging) =>
      FlowIO.Pure(FlowUnit.Default);
  }
}
