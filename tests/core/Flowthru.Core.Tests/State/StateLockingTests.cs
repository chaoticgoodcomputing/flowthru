using Flowthru.Data.Catalog;
using Flowthru.Data.Storage;
using Flowthru.Prelude;
using Flowthru.State;
using Flowthru.Tests.Kits.Catalog;
using Flowthru.Validation.PreFlight;
using Flowthru.Validation.Runtime;
using Microsoft.Extensions.Time.Testing;

namespace Flowthru.Core.Tests.State;

/// <summary>
/// The state lock over recorded-metadata documents: runs share it, check,
/// migrate and clean hold it alone; a refused operation names the holder; a
/// lease that isn't renewed lapses; a lost lease is reported; shared holders'
/// saves take turns; a store that can't hold a lock, or a record that can't
/// be read, refuses the lock.
/// </summary>
[TestFixture]
public class StateLockingTests
{
  private string _dir = null!;
  private readonly List<StateLockSession> _sessions = [];
  private FakeTimeProvider? _clock;

  [SetUp]
  public void SetUp()
  {
    _dir = Path.Combine(Path.GetTempPath(), $"flowthru-lock-{Guid.NewGuid():N}");
    Directory.CreateDirectory(_dir);
  }

  [TearDown]
  public async Task TearDown()
  {
    // Releasing rewrites the record, and on a fake clock a release that
    // collides with a renewal pauses on that clock before trying again.
    foreach (var session in _sessions)
    {
      if (_clock is null)
        await session.DisposeAsync();
      else
        await Driving(_clock, session.DisposeAsync().AsTask());
    }
    _sessions.Clear();
    _clock = null;
    try
    {
      Directory.Delete(_dir, recursive: true);
    }
    catch (IOException) { }
  }

  private IItem<RecordedMetadata> Document(string name = "metadata.json") =>
    TestItems.Bind(
      Item.Of<RecordedMetadata>("flowthru.metadata")
        .Persistent()
        .Bind(b => b.Json().AtPath(Path.Combine(_dir, name)))
    );

  private static StateLocking Locking(TimeSpan? lease = null, TimeSpan? renewal = null) =>
    new(
      lease: lease ?? TimeSpan.FromSeconds(30),
      renewal: renewal ?? TimeSpan.FromSeconds(10),
      poll: TimeSpan.FromMilliseconds(20)
    );

  /// <summary>
  /// Locking on a fake clock, for the tests about leases: time moves only
  /// when <see cref="RenewedAsync"/> or the test moves it.
  /// </summary>
  private (StateLocking Locking, FakeTimeProvider Clock) OnAFakeClock(
    TimeSpan lease,
    TimeSpan renewal
  )
  {
    var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
    _clock = clock;
    return (new StateLocking(clock, lease, renewal, poll: TimeSpan.FromMilliseconds(20)), clock);
  }

  /// <summary>
  /// Move <paramref name="clock"/> one renewal on, and wait (in real time)
  /// until every one of <paramref name="holders"/> has renewed its entry.
  /// </summary>
  private async Task RenewedAsync(
    StateLocking locking,
    FakeTimeProvider clock,
    params StateLockSession[] holders
  )
  {
    clock.Advance(locking.Renewal);
    var renewedBy = clock.GetUtcNow() + locking.Lease;
    var store = StateLocking.LockOf(Document())!;
    for (var attempt = 0; attempt < 500; attempt++)
    {
      var record = ((EffResult<StateLockRecord?>.Success)await store.ReadLock().Run()).Value;
      var content = record is null ? null : StateLockContent.Parse(record, out _);
      if (
        holders.All(h => content?.Holders.FirstOrDefault(e => e.Id == h.Id)?.ExpiresAt >= renewedBy)
      )
        return;
      await Task.Delay(10);
      // A renewal loop that hadn't started its wait yet, or renewals that
      // collided and pause on the clock before trying again, need time to
      // move on a little further.
      if (attempt % 5 == 4)
        clock.Advance(locking.Renewal / 5);
    }
    Assert.Fail("The holders didn't renew their entries.");
  }

  /// <summary>
  /// Await <paramref name="task"/>, moving <paramref name="clock"/> on while it
  /// runs: a save that finds the writer slot busy, or an update that collided,
  /// pauses on the clock before trying again.
  /// </summary>
  private static async Task Driving(FakeTimeProvider clock, Task task)
  {
    for (var attempt = 0; attempt < 1000 && !task.IsCompleted; attempt++)
    {
      clock.Advance(TimeSpan.FromMilliseconds(250));
      await Task.Delay(5);
    }
    await task;
  }

  /// <inheritdoc cref="Driving(FakeTimeProvider, Task)"/>
  private static async Task<T> Driving<T>(FakeTimeProvider clock, Task<T> task)
  {
    await Driving(clock, (Task)task);
    return await task;
  }

  private async Task<StateLockAcquisition> Acquire(
    StateLocking locking,
    StateLockMode mode,
    TimeSpan wait = default,
    params IItem<RecordedMetadata>[] documents
  )
  {
    var acquisition = await locking.AcquireAsync(
      documents.Length == 0 ? [Document()] : documents,
      mode,
      mode == StateLockMode.Shared ? "run" : "check",
      wait,
      CancellationToken.None
    );
    if (acquisition is StateLockAcquisition.Acquired acquired)
      _sessions.Add(acquired.Session);
    return acquisition;
  }

  private static StateLockSession Held(StateLockAcquisition acquisition)
  {
    Assert.That(
      acquisition,
      Is.InstanceOf<StateLockAcquisition.Acquired>(),
      () =>
        acquisition is StateLockAcquisition.Refused refused
          ? string.Join("; ", refused.Errors.Select(e => e.Message))
          : ""
    );
    return ((StateLockAcquisition.Acquired)acquisition).Session;
  }

  private static PreFlightError Refusal(StateLockAcquisition acquisition)
  {
    Assert.That(acquisition, Is.InstanceOf<StateLockAcquisition.Refused>());
    return ((StateLockAcquisition.Refused)acquisition).Errors.Single();
  }

  [Test]
  public async Task Runs_ShareTheLock()
  {
    var locking = Locking();

    Held(await Acquire(locking, StateLockMode.Shared));
    Held(await Acquire(locking, StateLockMode.Shared));
  }

  [Test]
  public async Task ACheck_IsRefusedWhileARunHoldsTheLock_NamingTheRun()
  {
    var locking = Locking();
    var run = Held(await Acquire(locking, StateLockMode.Shared));

    var refusal = Refusal(await Acquire(locking, StateLockMode.Exclusive));

    Assert.That(refusal, Is.InstanceOf<PreFlightError.StateLocked>());
    var locked = (PreFlightError.StateLocked)refusal;
    Assert.That(locked.Holders.Single().Id, Is.EqualTo(run.Id));
    Assert.That(locked.Holders.Single().Operation, Is.EqualTo("run"));
    Assert.That(locked.Holders.Single().ProcessId, Is.EqualTo(Environment.ProcessId));
    Assert.That(locked.Location, Does.EndWith("metadata.json.lock"));
    Assert.That(locked.Message, Does.Contain($"flowthru unlock {run.Id} --apply"));
  }

  [Test]
  public async Task ARun_IsRefusedWhileACheckHoldsTheLock()
  {
    var locking = Locking();
    Held(await Acquire(locking, StateLockMode.Exclusive));

    Assert.That(
      Refusal(await Acquire(locking, StateLockMode.Shared)),
      Is.InstanceOf<PreFlightError.StateLocked>()
    );
  }

  [Test]
  public async Task Releasing_FreesTheLock()
  {
    var locking = Locking();
    var run = Held(await Acquire(locking, StateLockMode.Shared));
    await run.DisposeAsync();

    Held(await Acquire(locking, StateLockMode.Exclusive));
  }

  [Test]
  public async Task Waiting_TakesTheLockOnceItIsReleased()
  {
    var locking = Locking();
    var run = Held(await Acquire(locking, StateLockMode.Shared));

    var check = Acquire(locking, StateLockMode.Exclusive, TimeSpan.FromSeconds(10));
    await Task.Delay(150);
    Assert.That(check.IsCompleted, Is.False, "The check should wait while the run holds the lock.");
    await run.DisposeAsync();

    Held(await check);
  }

  [Test]
  public async Task Waiting_GivesUpAfterTheTimeout_SayingHowLongItWaited()
  {
    var locking = Locking();
    Held(await Acquire(locking, StateLockMode.Shared));

    var refusal = Refusal(
      await Acquire(locking, StateLockMode.Exclusive, TimeSpan.FromMilliseconds(200))
    );

    Assert.That(
      ((PreFlightError.StateLocked)refusal).Waited,
      Is.GreaterThanOrEqualTo(TimeSpan.FromMilliseconds(200))
    );
  }

  [Test]
  public async Task ALeaseNobodyRenews_LapsesAndIsTakenOver_AndItsHolderFindsItLost()
  {
    // Renewal far slower than the lease: the run's entry lapses.
    var (slow, clock) = OnAFakeClock(
      lease: TimeSpan.FromSeconds(30),
      renewal: TimeSpan.FromHours(1)
    );
    var run = Held(await Acquire(slow, StateLockMode.Shared));
    clock.Advance(TimeSpan.FromMinutes(1));

    Held(
      await Acquire(
        new StateLocking(clock, TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(10)),
        StateLockMode.Exclusive
      )
    );

    // Its next save finds it gone.
    await RecordedMetadataStore.SaveAsync(
      Document(),
      new Dictionary<string, InvalidityChange> { ["Orders"] = new(null, clock.GetUtcNow()) },
      StateWriteLock.Holding(run),
      CancellationToken.None
    );
    Assert.That(run.Lost, Is.InstanceOf<RuntimeError.StateLockLost>());
  }

  [Test]
  public async Task RenewingTheLease_KeepsTheLockPastIt()
  {
    var (locking, clock) = OnAFakeClock(
      lease: TimeSpan.FromSeconds(30),
      renewal: TimeSpan.FromSeconds(10)
    );
    var run = Held(await Acquire(locking, StateLockMode.Shared));
    // Three leases on, renewed as it goes.
    for (var i = 0; i < 9; i++)
      await RenewedAsync(locking, clock, run);

    Assert.That(
      Refusal(await Driving(clock, Acquire(locking, StateLockMode.Exclusive))),
      Is.InstanceOf<PreFlightError.StateLocked>()
    );
    Assert.That(run.Lost, Is.Null);
  }

  [Test]
  public async Task ABrokenLock_IsFoundLostAtTheNextRenewal()
  {
    var (locking, clock) = OnAFakeClock(
      lease: TimeSpan.FromSeconds(30),
      renewal: TimeSpan.FromSeconds(10)
    );
    var run = Held(await Acquire(locking, StateLockMode.Shared));

    var store = StateLocking.LockOf(Document())!;
    await locking.UpdateAsync<bool>(
      store,
      (content, _) => (content with { Holders = [] }, true),
      CancellationToken.None
    );
    for (var attempt = 0; attempt < 500 && run.Lost is null; attempt++)
    {
      clock.Advance(locking.Renewal / 5);
      await Task.Delay(10);
    }

    Assert.That(run.Lost, Is.InstanceOf<RuntimeError.StateLockLost>());
    Assert.That(run.Lost!.Message, Does.Contain("flowthru unlock"));
  }

  [Test]
  public async Task ASaveThatOutlivesTheLease_KeepsItsWriterSlot()
  {
    var (locking, clock) = OnAFakeClock(
      lease: TimeSpan.FromSeconds(30),
      renewal: TimeSpan.FromSeconds(10)
    );
    var first = Held(await Acquire(locking, StateLockMode.Shared));
    var second = Held(await Acquire(locking, StateLockMode.Shared));
    var store = StateLocking.LockOf(Document())!;
    var saving = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

    // The first run's save runs three leases long.
    var slow = first.WritingAsync(
      Document(),
      async () =>
      {
        saving.SetResult();
        await release.Task;
        return true;
      },
      CancellationToken.None
    );
    await Driving(clock, saving.Task);
    for (var i = 0; i < 9; i++)
      await RenewedAsync(locking, clock, first, second);
    var record = ((EffResult<StateLockRecord?>.Success)await store.ReadLock().Run()).Value!;
    var content = StateLockContent.Parse(record, out _)!;

    Assert.That(content.Writer?.Id, Is.EqualTo(first.Id));
    Assert.That(content.Writer!.ExpiresAt, Is.GreaterThan(clock.GetUtcNow()));

    // The second run's save waits for it rather than writing mid-save.
    var secondSaved = false;
    var other = second.WritingAsync(
      Document(),
      () =>
      {
        secondSaved = true;
        return Task.FromResult(true);
      },
      CancellationToken.None
    );
    // It retries on the clock; time moves on, and it still waits.
    for (var i = 0; i < 10; i++)
    {
      clock.Advance(TimeSpan.FromMilliseconds(250));
      await Task.Delay(10);
    }
    Assert.That(secondSaved, Is.False);
    release.SetResult();
    await Driving(clock, slow);
    await Driving(clock, other);
    Assert.That(secondSaved, Is.True);
  }

  [Test]
  public async Task Acquiring_CancelledPartWay_LetsGoOfTheLocksItTook()
  {
    using var cancel = new CancellationTokenSource();
    var contended = FakeStateStores.Document(new ContendedLockStore(cancel), "other");
    var locking = Locking();

    Assert.ThrowsAsync(
      Is.InstanceOf<OperationCanceledException>(),
      () =>
        locking.AcquireAsync(
          [Document("a.json"), contended],
          StateLockMode.Shared,
          "run",
          TimeSpan.Zero,
          cancel.Token
        )
    );

    // a.json was taken before the cancellation, and let go after it.
    Held(await Acquire(locking, StateLockMode.Exclusive, default, Document("a.json")));
  }

  [Test]
  public async Task TwoItemsOverOneDocument_ShareOneLock()
  {
    var locking = Locking();
    var run = Held(await Acquire(locking, StateLockMode.Shared, default, Document(), Document()));
    await run.DisposeAsync();

    Held(await Acquire(locking, StateLockMode.Exclusive));
  }

  [Test]
  public async Task AnOperationOverSeveralDocuments_TakesAllOrNone()
  {
    var locking = Locking();
    Held(await Acquire(locking, StateLockMode.Exclusive, default, Document("b.json")));

    Refusal(
      await Acquire(locking, StateLockMode.Shared, default, Document("a.json"), Document("b.json"))
    );

    // a.json was let go when b.json was found held.
    Held(await Acquire(locking, StateLockMode.Exclusive, default, Document("a.json")));
  }

  [Test]
  public async Task ADocumentWhoseStoreCantLock_IsRefused()
  {
    var refusal = Refusal(
      await Acquire(
        Locking(),
        StateLockMode.Shared,
        documents: [FakeStateStores.Document(new UnlockableStore())]
      )
    );

    Assert.That(refusal, Is.InstanceOf<PreFlightError.StateStoreCannotLock>());
  }

  [Test]
  public async Task ADocumentNotDeclaredPersistent_IsRefused()
  {
    var inMemory = TestItems.Bind(Item.Of<RecordedMetadata>("flowthru.metadata"));

    var refusal = Refusal(await Acquire(Locking(), StateLockMode.Shared, documents: [inMemory]));

    Assert.That(refusal, Is.InstanceOf<PreFlightError.RecordedMetadataNotPersistent>());
    Assert.That(refusal.Message, Does.Contain(".Persistent()"));
  }

  [Test]
  public async Task ADocumentWhoseStoreRefusesItself_IsRefused_WithWhatTheStoreSays()
  {
    var store = new RefusingStore("Add modelBuilder.AddFlowthruState() to OnModelCreating.");

    var refusal = Refusal(
      await Acquire(Locking(), StateLockMode.Shared, documents: [FakeStateStores.Document(store)])
    );

    Assert.That(refusal, Is.InstanceOf<PreFlightError.StateStoreUnusable>());
    Assert.That(refusal.Message, Does.Contain("AddFlowthruState()"));
    var lockRecord = await store.ReadLock().Run();
    Assert.That(((EffResult<StateLockRecord?>.Success)lockRecord).Value, Is.Null);
  }

  [Test]
  public async Task AStoreThatProvisions_IsProvisionedBeforeItsFirstLockWrite_AndRecordsWhatItCreated()
  {
    var store = new ProvisioningStore();
    var document = FakeStateStores.Document(store);

    var session = Held(await Acquire(Locking(), StateLockMode.Shared, documents: [document]));
    await session.DisposeAsync();
    _sessions.Remove(session);

    Assert.That(store.Provisioned, Is.True);
    Assert.That(store.LockWritesBeforeProvisioning, Is.Zero);
    var load = await RecordedMetadataStore.LoadAsync(document);
    Assert.That(load.TryGetMetadata(out var metadata), Is.True, $"{load}");
    var owned = metadata!.OwnedNamespaces.Single();
    Assert.That(owned.Key, Is.EqualTo(store.Namespace!.Key));
    Assert.That(owned.Value.ObjectId, Is.EqualTo(store.ObjectId));
    Assert.That(owned.Value.Origin, Is.EqualTo(OwnershipOrigin.Created));
    var table = metadata.OwnedTables.Single();
    Assert.That(table.Key, Is.EqualTo(store.Table!.Key));
    Assert.That(table.Value.ObjectId, Is.EqualTo(store.TableObjectId));
    Assert.That(table.Value.Catalog, Is.EqualTo("(state)"));
  }

  [Test]
  public async Task AStoreThatProvisions_IsNotProvisioned_WhenTheLockIsRefused()
  {
    var store = new ProvisioningStore();
    var unlockable = FakeStateStores.Document(new UnlockableStore(), "other");

    Refusal(
      await Acquire(
        Locking(),
        StateLockMode.Shared,
        documents: [FakeStateStores.Document(store), unlockable]
      )
    );

    Assert.That(store.Provisioned, Is.False);
  }

  [TestCase("not json at all", "isn't valid JSON")]
  [TestCase("{\"SchemaVersion\": 99, \"Holders\": []}", "newer Flowthru")]
  public async Task ALockRecordThatCantBeRead_IsRefused(string content, string says)
  {
    var store = StateLocking.LockOf(Document())!;
    await store.WriteLock(content, null).Run();

    var refusal = Refusal(await Acquire(Locking(), StateLockMode.Shared));

    Assert.That(refusal, Is.InstanceOf<PreFlightError.StateLockFailed>());
    Assert.That(refusal.Message, Does.Contain(says));
  }

  [Test]
  public async Task RunsSavingOneDocumentAtOnce_LoseNoneOfEachOthersSaves()
  {
    var locking = Locking();
    var runs = new[]
    {
      Held(await Acquire(locking, StateLockMode.Shared)),
      Held(await Acquire(locking, StateLockMode.Shared)),
      Held(await Acquire(locking, StateLockMode.Shared)),
    };

    await Task.WhenAll(
      runs.Select(
        (run, r) =>
          Task.Run(async () =>
          {
            for (var i = 0; i < 10; i++)
            {
              var saved = await RecordedMetadataStore.SaveAsync(
                Document(),
                new Dictionary<string, InvalidityChange>
                {
                  [$"run{r}-item{i}"] = new(
                    Flowthru.Core.Tests.Caching.TestMarks.Mark(
                      "c",
                      "c should hold",
                      "failed",
                      DateTimeOffset.UtcNow
                    ),
                    DateTimeOffset.UtcNow
                  ),
                },
                StateWriteLock.Holding(run),
                CancellationToken.None
              );
              Assert.That(saved, Is.True);
            }
          })
      )
    );

    var load = await RecordedMetadataStore.LoadAsync(Document());
    Assert.That(load.TryGetMetadata(out var metadata), Is.True);
    Assert.That(metadata!.InvalidItems, Has.Count.EqualTo(30));
    Assert.That(runs.Select(r => r.Lost), Is.All.Null);
  }

  // ── A store that ignores conditional writes ─────────────────────────

  [TestCase(false, true, "If-Match")]
  [TestCase(true, false, "If-None-Match")]
  public async Task AStoreThatIgnoresConditionalWrites_IsRefusedWithFT3040_AndKeepsNoHolder(
    bool ignoresCreate,
    bool ignoresReplace,
    string says
  )
  {
    var store = new IgnoringConditionsStore(ignoresCreate, ignoresReplace);

    var refusal = Refusal(
      await Acquire(Locking(), StateLockMode.Shared, documents: [FakeStateStores.Document(store)])
    );

    Assert.That(refusal, Is.InstanceOf<PreFlightError.StateLockUnsafe>());
    Assert.That(refusal.Message, Does.Contain(says));
    Assert.That(
      Flowthru.Diagnostics.PreFlightErrorClassifier.Classify(refusal).DiagnosticCode,
      Is.EqualTo("FT3040")
    );
    var content = StateLockContent.Parse(store.Record, out _);
    Assert.That(content!.Holders, Is.Empty, "the refused operation released what it took");
  }

  [Test]
  public async Task TheConditionalWriteProbe_LeavesOnlyTheHoldersEntry_AndRunsOncePerLocation()
  {
    var store = new CountingLockStore();
    var document = FakeStateStores.Document(store);
    var locking = Locking();

    var first = Held(await Acquire(locking, StateLockMode.Shared, documents: [document]));
    var writesAfterFirst = store.LockWrites;
    Held(await Acquire(locking, StateLockMode.Shared, documents: [document]));

    var content = StateLockContent.Parse(store.Record, out _)!;
    Assert.That(content.Holders.Select(h => h.Id), Has.Member(first.Id));
    Assert.That(content.Holders, Has.Count.EqualTo(2));
    // The first acquisition wrote its entry and probed twice (both refused,
    // so neither changed the record); the second only wrote its entry.
    Assert.That(store.LockWrites - writesAfterFirst, Is.EqualTo(1));
    Assert.That(store.RefusedWrites, Is.EqualTo(2));
  }

  // ── The cache manifest's saves take its writer slot ─────────────────

  private IItem<Flowthru.Caching.CacheManifest> Cache() =>
    TestItems.Bind(
      Item.Of<Flowthru.Caching.CacheManifest>("flowthru.cache")
        .Bind(b => b.Json().AtPath(Path.Combine(_dir, "cache.json")))
    );

  [Test]
  public async Task RunsSavingTheCacheManifestAtOnce_LoseNoneOfEachOthersEntries()
  {
    var locking = Locking();
    var cacheLock = StateLocking.LockOf(Cache())!;
    async Task<StateLockSession> Run() =>
      Held(
        await locking.AcquireAsync(
          [Document()],
          StateLockMode.Shared,
          "run",
          TimeSpan.Zero,
          CancellationToken.None,
          savedAlongside: [cacheLock]
        )
      );
    var runs = new[] { await Run(), await Run(), await Run() };
    _sessions.AddRange(runs);

    await Task.WhenAll(
      runs.Select(
        (run, r) =>
          Task.Run(async () =>
          {
            for (var i = 0; i < 10; i++)
            {
              var failed = await Flowthru.Caching.CacheManifestStore.UpsertEntriesAsync(
                Cache(),
                new Dictionary<string, string> { [$"run{r}-step{i}"] = "fp" },
                new Dictionary<string, string>(),
                DateTimeOffset.UtcNow,
                StateWriteLock.Holding(run)
              );
              Assert.That(failed, Is.Null);
            }
          })
      )
    );

    var load = await Flowthru.Caching.CacheManifestStore.LoadAsync(Cache());
    Assert.That(load.TryGetManifest(out var manifest), Is.True);
    Assert.That(manifest!.Steps, Has.Count.EqualTo(30));
    Assert.That(File.Exists(Path.Combine(_dir, "cache.json.lock")), Is.True);
  }

  [Test]
  public async Task ACheckHoldingTheMetadataAlone_StillTakesTheCachesWriterSlot()
  {
    var cacheLock = StateLocking.LockOf(Cache())!;
    var check = Held(
      await Locking()
        .AcquireAsync(
          [Document()],
          StateLockMode.Exclusive,
          "check",
          TimeSpan.Zero,
          CancellationToken.None,
          savedAlongside: [cacheLock]
        )
    );
    _sessions.Add(check);

    // The cache's record holds the check shared, so a run over another
    // document that shares the cache isn't refused on its account.
    var content = StateLockContent.Parse(
      ((EffResult<StateLockRecord?>.Success)await cacheLock.ReadLock().Run()).Value,
      out _
    )!;
    Assert.That(content.Holders.Single().Mode, Is.EqualTo(StateLockMode.Shared));
    Held(await Acquire(Locking(), StateLockMode.Shared, default, Document("other.json")));
  }

  [Test]
  public async Task ACacheStoreWhoseLockCantBeTaken_IsSavedWithoutIt_AndRefusesNothing()
  {
    var ignoring = new IgnoringConditionsStore();

    var run = Held(
      await Locking()
        .AcquireAsync(
          [Document()],
          StateLockMode.Shared,
          "run",
          TimeSpan.Zero,
          CancellationToken.None,
          savedAlongside: [ignoring]
        )
    );
    _sessions.Add(run);

    var content = StateLockContent.Parse(ignoring.Record, out _);
    Assert.That(content!.Holders, Is.Empty);
  }
}
