using Flowthru.Data.Storage;
using Flowthru.Prelude;

namespace Flowthru.Tests.Kits.Storage;

/// <summary>
/// Laws every <see cref="ISupportsStagedByteLocation{T}"/> adapter, and the
/// <see cref="IStagedByteLocation{T}"/> it reserves, must satisfy. An engine
/// writes an item's data straight into the stage; Core reads the stage back
/// through the item's format to judge its write checks, then publishes or
/// discards it, so failing data is never visible.
/// </summary>
/// <remarks>
/// A subclass supplies a fresh adapter over empty storage, two distinct
/// values, and <see cref="EngineWrite"/>: what an engine does with a located
/// stage (writes a value's bytes there in the item's format).
/// </remarks>
[LawsFor(typeof(ISupportsStagedByteLocation<>))]
[LawsFor(typeof(IStagedByteLocation<>))]
public abstract class ISupportsStagedByteLocationLaws<T>
{
  /// <summary>A fresh adapter over empty storage that stages byte locations.</summary>
  protected abstract IStorageAdapter<T> CreateAdapter();

  /// <summary>The value already stored before a stage.</summary>
  protected abstract T Stored { get; }

  /// <summary>The value the engine writes into a stage; differs from <see cref="Stored"/>.</summary>
  protected abstract T Staged { get; }

  /// <summary>Write <paramref name="value"/>'s bytes at <paramref name="location"/>, as an engine would.</summary>
  protected abstract Task EngineWrite(ByteLocation location, T value);

  private static async Task<TValue> Ok<TValue>(FlowIO<TValue> io)
  {
    var result = await io.Run();
    Assert.That(
      result,
      Is.InstanceOf<EffResult<TValue>.Success>(),
      () => $"Expected success, got {result}."
    );
    return ((EffResult<TValue>.Success)result).Value;
  }

  private (IStorageAdapter<T> Adapter, ISupportsStagedByteLocation<T> Stager) Create()
  {
    var adapter = CreateAdapter();
    Assert.That(adapter, Is.InstanceOf<ISupportsStagedByteLocation<T>>());
    return (adapter, (ISupportsStagedByteLocation<T>)adapter);
  }

  private async Task<IStagedByteLocation<T>> StageWritten(ISupportsStagedByteLocation<T> stager)
  {
    var stage = await Ok(stager.StageBytes());
    await EngineWrite(await Ok(stage.LocateBytes()), Staged);
    return stage;
  }

  private static string Address(ByteLocation location) =>
    location switch
    {
      ByteLocation.LocalFile file => Path.GetFullPath(file.Path),
      ByteLocation.RemoteUri remote => remote.Uri.AbsoluteUri,
      _ => location.ToString(),
    };

  /// <summary>
  /// A stage says where its bytes go, the same place every time, and that
  /// place isn't where the stored data lives.
  /// </summary>
  [Test]
  public async Task StageLocatesItsOwnPlaceLaw()
  {
    var (adapter, stager) = Create();
    var stage = await Ok(stager.StageBytes());

    var first = Address(await Ok(stage.LocateBytes()));
    var second = Address(await Ok(stage.LocateBytes()));

    Assert.That(second, Is.EqualTo(first), "A stage's location must be stable.");
    if (adapter is ISupportsByteLocation stored)
    {
      Assert.That(
        first,
        Is.Not.EqualTo(Address(await Ok(stored.LocateBytes()))),
        "A stage must not be where the stored data lives."
      );
    }
    await Ok(stage.Discard());
  }

  /// <summary>Each stage reserves its own place, so concurrent engine writes never collide.</summary>
  [Test]
  public async Task EachStageIsItsOwnPlaceLaw()
  {
    var (_, stager) = Create();
    var first = await Ok(stager.StageBytes());
    var second = await Ok(stager.StageBytes());

    Assert.That(
      Address(await Ok(second.LocateBytes())),
      Is.Not.EqualTo(Address(await Ok(first.LocateBytes())))
    );
    await Ok(first.Discard());
    await Ok(second.Discard());
  }

  /// <summary>What the engine wrote reads back through the stage, and the stored data is untouched.</summary>
  [Test]
  public async Task EngineWriteIsReadableButNotVisibleLaw()
  {
    var (adapter, stager) = Create();
    await Ok(adapter.Save(Stored));

    var stage = await StageWritten(stager);

    Assert.That(await Ok(stage.Load()), Is.EqualTo(Staged));
    Assert.That(await Ok(adapter.Load()), Is.EqualTo(Stored));
    await Ok(stage.Discard());
  }

  /// <summary>Publishing makes what the engine wrote the stored data.</summary>
  [Test]
  public async Task PublishMakesTheEngineWriteStoredLaw()
  {
    var (adapter, stager) = Create();
    await Ok(adapter.Save(Stored));
    var stage = await StageWritten(stager);

    await Ok(stage.Publish());

    Assert.That(await Ok(adapter.Load()), Is.EqualTo(Staged));
  }

  /// <summary>Discarding leaves the stored data, and the stage no longer holds the engine's bytes.</summary>
  [Test]
  public async Task DiscardLeavesTheStoredDataLaw()
  {
    var (adapter, stager) = Create();
    await Ok(adapter.Save(Stored));
    var stage = await StageWritten(stager);
    var location = await Ok(stage.LocateBytes());

    await Ok(stage.Discard());

    Assert.That(await Ok(adapter.Load()), Is.EqualTo(Stored));
    if (location is ByteLocation.LocalFile file)
      Assert.That(File.Exists(file.Path), Is.False, "Discard must remove the staged bytes.");
  }

  /// <summary>Discarding over empty storage leaves nothing stored.</summary>
  [Test]
  public async Task DiscardOverEmptyStorageLeavesNothingLaw()
  {
    var (adapter, stager) = Create();
    var stage = await StageWritten(stager);

    await Ok(stage.Discard());

    Assert.That(await Ok(adapter.Exists()), Is.False);
  }
}
