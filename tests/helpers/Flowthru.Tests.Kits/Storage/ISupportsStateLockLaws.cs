using Flowthru.Data.Storage;
using Flowthru.Prelude;

namespace Flowthru.Tests.Kits.Storage;

/// <summary>
/// Laws every store implementing <see cref="ISupportsStateLock"/> must
/// satisfy. Core's state lock is built on them: a fresh store has no lock
/// record; a write expecting no record creates it only when there is none; a
/// write expecting a version replaces the record only while that version is
/// current; of several writers expecting the same version exactly one wins;
/// every instance over one record sees the same record; and the record is
/// not the document beside it.
/// </summary>
/// <remarks>
/// A subclass returns, from <see cref="NewStore"/>, a way to open instances
/// over one fresh store: each call to <see cref="NewStore"/> is a store no
/// earlier call touched, and each call to the returned function opens another
/// instance over the same record.
/// </remarks>
[LawsFor(typeof(ISupportsStateLock))]
public abstract class ISupportsStateLockLaws
{
  /// <summary>
  /// A fresh store, as a function opening instances over its lock record.
  /// </summary>
  protected abstract Func<ISupportsStateLock> NewStore();

  /// <summary>
  /// Whether the document beside <paramref name="subject"/>'s lock record
  /// exists; <c>null</c> when the subject can't say. Defaults to the
  /// medium's <see cref="IStorageMedium.Exists"/>.
  /// </summary>
  protected virtual FlowIO<bool>? DocumentExists(ISupportsStateLock subject) =>
    subject is IStorageMedium medium ? medium.Exists() : null;

  /// <summary>How many writers the concurrency laws race.</summary>
  protected virtual int Contenders => 8;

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

  /// <summary>A store no lock was ever written to has no record.</summary>
  [Test]
  public async Task AFreshStoreHasNoRecordLaw()
  {
    var subject = NewStore()();

    Assert.That(await Ok(subject.ReadLock()), Is.Null);
  }

  /// <summary>A write expecting no record creates it, and reads back whole.</summary>
  [Test]
  public async Task AWriteExpectingNoRecordCreatesItLaw()
  {
    var subject = NewStore()();
    const string content = "{\n  \"Holders\": [\"é ✓ 名\"]\n}";

    Assert.That(await Ok(subject.WriteLock(content, null)), Is.True);

    var record = await Ok(subject.ReadLock());
    Assert.That(record, Is.Not.Null);
    Assert.That(record!.Content, Is.EqualTo(content));
    Assert.That(record.Version, Is.Not.Empty);
  }

  /// <summary>A write expecting no record changes nothing once there is one.</summary>
  [Test]
  public async Task AWriteExpectingNoRecordIsRefusedWhenThereIsOneLaw()
  {
    var subject = NewStore()();
    await Ok(subject.WriteLock("first", null));

    Assert.That(await Ok(subject.WriteLock("second", null)), Is.False);
    Assert.That((await Ok(subject.ReadLock()))!.Content, Is.EqualTo("first"));
  }

  /// <summary>
  /// A write expecting the current version replaces the record, and the
  /// version changes.
  /// </summary>
  [Test]
  public async Task AWriteExpectingTheCurrentVersionReplacesTheRecordLaw()
  {
    var subject = NewStore()();
    await Ok(subject.WriteLock("first", null));
    var first = (await Ok(subject.ReadLock()))!;

    Assert.That(await Ok(subject.WriteLock("second", first.Version)), Is.True);

    var second = (await Ok(subject.ReadLock()))!;
    Assert.That(second.Content, Is.EqualTo("second"));
    Assert.That(second.Version, Is.Not.EqualTo(first.Version));
  }

  /// <summary>
  /// A write expecting a version that is no longer current changes nothing.
  /// </summary>
  /// <remarks>
  /// A store may give equal content equal versions (an S3 ETag is a hash of
  /// the content), so the law replaces the record with different content.
  /// </remarks>
  [Test]
  public async Task AWriteExpectingAStaleVersionIsRefusedLaw()
  {
    var subject = NewStore()();
    await Ok(subject.WriteLock("first", null));
    var stale = (await Ok(subject.ReadLock()))!.Version;
    await Ok(subject.WriteLock("second", stale));

    Assert.That(await Ok(subject.WriteLock("late", stale)), Is.False);
    Assert.That((await Ok(subject.ReadLock()))!.Content, Is.EqualTo("second"));
  }

  /// <summary>An empty record is still a record: it has a version and refuses a create.</summary>
  [Test]
  public async Task AnEmptyRecordIsStillARecordLaw()
  {
    var subject = NewStore()();
    await Ok(subject.WriteLock("held", null));
    var held = (await Ok(subject.ReadLock()))!.Version;

    Assert.That(await Ok(subject.WriteLock("", held)), Is.True);

    var released = await Ok(subject.ReadLock());
    Assert.That(released, Is.Not.Null);
    Assert.That(released!.Content, Is.Empty);
    Assert.That(await Ok(subject.WriteLock("again", null)), Is.False);
    Assert.That(await Ok(subject.WriteLock("again", released.Version)), Is.True);
  }

  /// <summary>Of several instances creating the record at once, exactly one succeeds.</summary>
  [Test]
  public async Task ExactlyOneOfConcurrentCreatorsWinsLaw()
  {
    var open = NewStore();
    var contenders = Enumerable.Range(0, Contenders).Select(_ => open()).ToList();

    var outcomes = await Task.WhenAll(
      contenders.Select((c, i) => Task.Run(() => Ok(c.WriteLock($"writer-{i}", null))))
    );

    Assert.That(outcomes.Count(won => won), Is.EqualTo(1));
    var winner = Array.IndexOf(outcomes, true);
    Assert.That((await Ok(open().ReadLock()))!.Content, Is.EqualTo($"writer-{winner}"));
  }

  /// <summary>Of several instances replacing one version at once, exactly one succeeds.</summary>
  [Test]
  public async Task ExactlyOneOfConcurrentReplacersWinsLaw()
  {
    var open = NewStore();
    await Ok(open().WriteLock("start", null));
    var version = (await Ok(open().ReadLock()))!.Version;
    var contenders = Enumerable.Range(0, Contenders).Select(_ => open()).ToList();

    var outcomes = await Task.WhenAll(
      contenders.Select((c, i) => Task.Run(() => Ok(c.WriteLock($"writer-{i}", version))))
    );

    Assert.That(outcomes.Count(won => won), Is.EqualTo(1));
    var winner = Array.IndexOf(outcomes, true);
    Assert.That((await Ok(open().ReadLock()))!.Content, Is.EqualTo($"writer-{winner}"));
  }

  /// <summary>
  /// Instances over one store share its record and name the same location;
  /// another store's lock lives elsewhere.
  /// </summary>
  [Test]
  public async Task InstancesOverOneStoreShareItsRecordLaw()
  {
    var open = NewStore();
    var first = open();
    var second = open();
    await Ok(first.WriteLock("shared", null));

    Assert.That((await Ok(second.ReadLock()))!.Content, Is.EqualTo("shared"));
    Assert.That(second.LockLocation, Is.EqualTo(first.LockLocation));
    Assert.That(first.LockLocation, Is.Not.Empty);
    Assert.That(NewStore()().LockLocation, Is.Not.EqualTo(first.LockLocation));
  }

  /// <summary>Writing the lock record doesn't create the document beside it.</summary>
  [Test]
  public async Task TheLockRecordIsNotTheDocumentLaw()
  {
    var subject = NewStore()();
    var before = DocumentExists(subject);
    if (before is null)
      Assert.Ignore("The subject can't say whether its document exists.");

    Assert.That(await Ok(before!), Is.False);
    await Ok(subject.WriteLock("held", null));

    Assert.That(await Ok(DocumentExists(subject)!), Is.False);
  }
}
