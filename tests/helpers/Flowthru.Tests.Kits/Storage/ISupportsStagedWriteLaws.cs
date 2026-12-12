using Flowthru.Data.Storage;
using Flowthru.Prelude;

namespace Flowthru.Tests.Kits.Storage;

/// <summary>
/// Shared laws every <see cref="ISupportsStagedWrite{T}"/> adapter must
/// satisfy (<c>AfterWrite</c>): a staged write reads back as
/// staged, stays invisible to <see cref="IStorageAdapter{T}.Load"/> until it
/// is published, and leaves the stored data as it was when discarded.
/// </summary>
/// <remarks>
/// A subclass returns a fresh adapter over empty storage from
/// <see cref="CreateAdapter"/>, and two different values the store round-trips
/// exactly (<see cref="Stored"/>, <see cref="Staged"/>).
/// </remarks>
/// <typeparam name="T">The container type the adapter saves.</typeparam>
[LawsFor(typeof(ISupportsStagedWrite<>))]
[LawsFor(typeof(IStagedWrite<>))]
public abstract class ISupportsStagedWriteLaws<T>
{
  /// <summary>A fresh adapter over empty storage that can stage writes.</summary>
  protected abstract IStorageAdapter<T> CreateAdapter();

  /// <summary>The value saved before staging.</summary>
  protected abstract T Stored { get; }

  /// <summary>The value staged; must differ from <see cref="Stored"/>.</summary>
  protected abstract T Staged { get; }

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

  private (IStorageAdapter<T> Adapter, ISupportsStagedWrite<T> Stager) Create()
  {
    var adapter = CreateAdapter();
    Assert.That(adapter, Is.InstanceOf<ISupportsStagedWrite<T>>());
    return (adapter, (ISupportsStagedWrite<T>)adapter);
  }

  /// <summary>A subclass's adapter reports it can stage here.</summary>
  [Test]
  public void CanStageLaw()
  {
    var (_, stager) = Create();

    Assert.That(stager.CanStage, Is.True);
  }

  /// <summary>
  /// A staged write reads back as staged, while the adapter still loads the
  /// stored data.
  /// </summary>
  [Test]
  public async Task StagedWriteIsReadableButNotVisibleLaw()
  {
    var (adapter, stager) = Create();
    await Ok(adapter.Save(Stored));

    var staged = await Ok(stager.Stage(Staged));

    Assert.That(await Ok(staged.Load()), Is.EqualTo(Staged));
    Assert.That(await Ok(adapter.Load()), Is.EqualTo(Stored));
    await Ok(staged.Discard());
  }

  /// <summary>Publishing a staged write makes it the stored data.</summary>
  [Test]
  public async Task PublishMakesTheStagedWriteStoredLaw()
  {
    var (adapter, stager) = Create();
    await Ok(adapter.Save(Stored));
    var staged = await Ok(stager.Stage(Staged));

    await Ok(staged.Publish());

    Assert.That(await Ok(adapter.Load()), Is.EqualTo(Staged));
  }

  /// <summary>Discarding a staged write leaves the stored data as it was.</summary>
  [Test]
  public async Task DiscardLeavesTheStoredDataLaw()
  {
    var (adapter, stager) = Create();
    await Ok(adapter.Save(Stored));
    var staged = await Ok(stager.Stage(Staged));

    await Ok(staged.Discard());

    Assert.That(await Ok(adapter.Load()), Is.EqualTo(Stored));
  }

  /// <summary>Discarding a staged write over empty storage leaves it empty.</summary>
  [Test]
  public async Task DiscardOverEmptyStorageLeavesNothingLaw()
  {
    var (adapter, stager) = Create();
    var staged = await Ok(stager.Stage(Staged));

    await Ok(staged.Discard());

    Assert.That(await Ok(adapter.Exists()), Is.False);
  }
}
