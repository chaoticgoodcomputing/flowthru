using Flowthru.Data.Catalog;
using Flowthru.Data.Storage;
using Flowthru.Prelude;
using Flowthru.State;
using Flowthru.Tests.Kits.Catalog;
using Flowthru.Validation.PreFlight;
using Flowthru.Validation.Runtime;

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

  [SetUp]
  public void SetUp()
  {
    _dir = Path.Combine(Path.GetTempPath(), $"flowthru-lock-{Guid.NewGuid():N}");
    Directory.CreateDirectory(_dir);
  }

  [TearDown]
  public async Task TearDown()
  {
    foreach (var session in _sessions)
      await session.DisposeAsync();
    _sessions.Clear();
    try
    {
      Directory.Delete(_dir, recursive: true);
    }
    catch (IOException) { }
  }

  private IItem<RecordedMetadata> Document(string name = "metadata.json") =>
    TestItems.Bind(
      Item.Of<RecordedMetadata>("flowthru.metadata")
        .Bind(b => b.Json().AtPath(Path.Combine(_dir, name)))
    );

  private static StateLocking Locking(TimeSpan? lease = null, TimeSpan? renewal = null) =>
    new(
      lease: lease ?? TimeSpan.FromSeconds(30),
      renewal: renewal ?? TimeSpan.FromSeconds(10),
      poll: TimeSpan.FromMilliseconds(20)
    );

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
    var slow = Locking(lease: TimeSpan.FromMilliseconds(100), renewal: TimeSpan.FromHours(1));
    var run = Held(await Acquire(slow, StateLockMode.Shared));
    await Task.Delay(200);

    Held(await Acquire(Locking(), StateLockMode.Exclusive));

    // Its next save finds it gone.
    await RecordedMetadataStore.SaveAsync(
      Document(),
      new Dictionary<string, InvalidityChange> { ["Orders"] = new(null, DateTimeOffset.UtcNow) },
      CancellationToken.None
    );
    using (run.Use())
      await RecordedMetadataStore.SaveAsync(
        Document(),
        new Dictionary<string, InvalidityChange> { ["Orders"] = new(null, DateTimeOffset.UtcNow) },
        CancellationToken.None
      );
    Assert.That(run.Lost, Is.InstanceOf<RuntimeError.StateLockLost>());
  }

  [Test]
  public async Task RenewingTheLease_KeepsTheLockPastIt()
  {
    var locking = Locking(
      lease: TimeSpan.FromMilliseconds(300),
      renewal: TimeSpan.FromMilliseconds(50)
    );
    var run = Held(await Acquire(locking, StateLockMode.Shared));
    await Task.Delay(900);

    Assert.That(
      Refusal(await Acquire(locking, StateLockMode.Exclusive)),
      Is.InstanceOf<PreFlightError.StateLocked>()
    );
    Assert.That(run.Lost, Is.Null);
  }

  [Test]
  public async Task ABrokenLock_IsFoundLostAtTheNextRenewal()
  {
    var locking = Locking(lease: TimeSpan.FromSeconds(30), renewal: TimeSpan.FromMilliseconds(50));
    var run = Held(await Acquire(locking, StateLockMode.Shared));

    var store = StateLocking.LockOf(Document())!;
    await locking.UpdateAsync<bool>(
      store,
      (content, _) => (content with { Holders = [] }, true),
      CancellationToken.None
    );
    await Task.Delay(300);

    Assert.That(run.Lost, Is.InstanceOf<RuntimeError.StateLockLost>());
    Assert.That(run.Lost!.Message, Does.Contain("flowthru unlock"));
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
    var unlockable = TestItems.Over<RecordedMetadata>("flowthru.metadata", new UnlockableAdapter());

    var refusal = Refusal(
      await Locking()
        .AcquireAsync(
          [unlockable],
          StateLockMode.Shared,
          "run",
          TimeSpan.Zero,
          CancellationToken.None
        )
    );

    Assert.That(refusal, Is.InstanceOf<PreFlightError.StateStoreCannotLock>());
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
            using var _ = run.Use();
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

  private sealed class UnlockableAdapter : IStorageAdapter<RecordedMetadata>
  {
    private readonly MemoryStorageAdapter<RecordedMetadata> _inner = new();

    public StorageTraits Traits => _inner.Traits;

    public FlowIO<RecordedMetadata> Load() => _inner.Load();

    public FlowIO<FlowUnit> Save(RecordedMetadata data) => _inner.Save(data);

    public FlowIO<bool> Exists() => _inner.Exists();

    public FlowIO<ValidationResult> ProbeSample(int sampleSize) => _inner.ProbeSample(sampleSize);

    public FlowIO<ValidationResult> ProbeAllRows() => _inner.ProbeAllRows();

    public FlowIO<ValidationResult> ProbeWriteTarget() => _inner.ProbeWriteTarget();
  }
}
