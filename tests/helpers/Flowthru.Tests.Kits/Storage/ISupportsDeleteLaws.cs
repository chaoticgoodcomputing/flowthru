using Flowthru.Data.Storage;
using Flowthru.Prelude;

namespace Flowthru.Tests.Kits.Storage;

/// <summary>
/// Shared laws every <see cref="ISupportsDelete"/> store or medium must
/// satisfy: a store that says it can delete removes its data so it no
/// longer exists, deleting nothing (or deleting twice) succeeds, and a store
/// that says it can't refuses as a failed effect without touching its data.
/// Core relies on these to clear a transient item after a successful run.
/// </summary>
/// <remarks>
/// A subclass builds fresh, independent subjects: <see cref="CreateEmpty"/>
/// over storage holding nothing, <see cref="CreateHoldingData"/> over storage
/// holding something, and answers <see cref="Exists"/> for its subject (an
/// adapter's or a medium's <c>Exists()</c>). A subject that composes another
/// store (an adapter over a medium) can only delete when that store can;
/// it overrides <see cref="CreateUndeletable"/> to show it refuses then.
/// </remarks>
[LawsFor(typeof(ISupportsDelete))]
public abstract class ISupportsDeleteLaws
{
  /// <summary>A fresh subject over storage that holds nothing, and that can delete.</summary>
  protected abstract ISupportsDelete CreateEmpty();

  /// <summary>A fresh subject over storage that holds data, and that can delete.</summary>
  protected abstract Task<ISupportsDelete> CreateHoldingData();

  /// <summary>Whether <paramref name="subject"/>'s stored data exists.</summary>
  protected abstract FlowIO<bool> Exists(ISupportsDelete subject);

  /// <summary>
  /// A subject that holds data but can't delete it (for an adapter, one over
  /// a medium that can't), or <c>null</c> when every configuration of the
  /// implementation can delete.
  /// </summary>
  protected virtual Task<ISupportsDelete?> CreateUndeletable() =>
    Task.FromResult<ISupportsDelete?>(null);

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

  /// <summary>A subject from <see cref="CreateEmpty"/> or <see cref="CreateHoldingData"/> reports it can delete.</summary>
  [Test]
  public async Task CanDeleteLaw()
  {
    Assert.That(CreateEmpty().CanDelete, Is.True);
    Assert.That((await CreateHoldingData()).CanDelete, Is.True);
  }

  /// <summary>Deleting removes the stored data: the subject no longer exists.</summary>
  [Test]
  public async Task DeleteRemovesTheDataLaw()
  {
    var subject = await CreateHoldingData();
    Assert.That(await Ok(Exists(subject)), Is.True, "CreateHoldingData must hold data.");

    await Ok(subject.Delete());

    Assert.That(await Ok(Exists(subject)), Is.False, "The data still exists after Delete.");
  }

  /// <summary>Deleting when nothing is stored succeeds and leaves nothing.</summary>
  [Test]
  public async Task DeleteWithNothingStoredSucceedsLaw()
  {
    var subject = CreateEmpty();

    await Ok(subject.Delete());

    Assert.That(await Ok(Exists(subject)), Is.False);
  }

  /// <summary>Deleting twice succeeds: the second delete finds nothing to remove.</summary>
  [Test]
  public async Task DeleteTwiceSucceedsLaw()
  {
    var subject = await CreateHoldingData();

    await Ok(subject.Delete());
    await Ok(subject.Delete());

    Assert.That(await Ok(Exists(subject)), Is.False);
  }

  /// <summary>
  /// A subject that can't delete says so (<see cref="ISupportsDelete.CanDelete"/>
  /// is <c>false</c>), refuses <see cref="ISupportsDelete.Delete"/> as a failed
  /// effect, and leaves its data in place. Passes vacuously when the
  /// implementation can always delete.
  /// </summary>
  [Test]
  public async Task CantDeleteRefusesAndKeepsTheDataLaw()
  {
    var subject = await CreateUndeletable();
    if (subject is null)
    {
      Assert.Pass("Every configuration of this implementation can delete.");
    }

    Assert.That(subject.CanDelete, Is.False);
    var result = await subject.Delete().Run();
    Assert.That(result, Is.InstanceOf<EffResult<FlowUnit>.Failure>());
    Assert.That(await Ok(Exists(subject)), Is.True, "A refused delete must keep the data.");
  }
}
