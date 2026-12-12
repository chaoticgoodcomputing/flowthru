using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;
using Flowthru.Data.Schema;
using Flowthru.Flow;
using Flowthru.Hosting;
using Flowthru.State;
using Flowthru.Tests.Kits.Catalog;
using Flowthru.Validation.PreFlight;
using Microsoft.Extensions.DependencyInjection;

namespace Flowthru.Core.Tests.State;

/// <summary>
/// Runs and <c>flowthru check</c> through the state lock: a check never
/// judges an item a step is rewriting, so it can't put back failures the
/// rewrite cleared; a check is refused, or waits, while a run holds the
/// lock; and a run is refused while a check holds it.
/// </summary>
[TestFixture]
[NonParallelizable]
public class StateLockFlowTests
{
  public sealed record Company(string Id, decimal Rating) : IStructuredSerializable;

  private string _dir = null!;

  [SetUp]
  public void SetUp()
  {
    _dir = Path.Combine(Path.GetTempPath(), $"flowthru-lockflow-{Guid.NewGuid():N}");
    Directory.CreateDirectory(_dir);
  }

  [TearDown]
  public void TearDown()
  {
    try
    {
      Directory.Delete(_dir, recursive: true);
    }
    catch (IOException) { }
  }

  private string PathOf(string name) => Path.Combine(_dir, name);

  private void WriteInput(params Company[] rows) =>
    File.WriteAllText(
      PathOf("input.json"),
      "[" + string.Join(",", rows.Select(r => $"{{\"Id\":\"{r.Id}\",\"Rating\":{r.Rating}}}")) + "]"
    );

  /// <summary>Input → <c>produce</c> → Mid, whose rating should be at most one, checked on demand.</summary>
  public sealed class Catalog(string directory) : CatalogAbstract
  {
    public IItem<IEnumerable<Company>> Input =>
      Declare(
        Item.Of<IEnumerable<Company>>("Input")
          .Bind(b => b.Json().AtPath(Path.Combine(directory, "input.json")))
      );

    public IItem<IEnumerable<Company>> Mid =>
      Declare(
        Item.Of<IEnumerable<Company>>("Mid")
          .CheckEach(
            condition: c => c.Rating <= 1m,
            label: "rating should be at most one",
            at: CheckAt.OnDemand
          )
          .Bind(b => b.Json().AtPath(Path.Combine(directory, "mid.json")))
      );
  }

  /// <summary>
  /// A host whose <c>produce</c> step, once <paramref name="gate"/> is set,
  /// signals <paramref name="entered"/> and waits for the gate before it
  /// returns.
  /// </summary>
  private ServiceProvider Host(
    TaskCompletionSource? entered = null,
    TaskCompletionSource? gate = null
  )
  {
    var services = new ServiceCollection();
    services.AddFlowthru(b =>
    {
      b.RegisterCatalog(_ => new Catalog(_dir));
      b.RegisterFlow<Catalog>(
        "main",
        c =>
          FlowBuilder.CreateFlow(
            "main",
            p =>
              p.AddStep(
                "produce",
                (IEnumerable<Company> rows) =>
                {
                  entered?.TrySetResult();
                  gate?.Task.GetAwaiter().GetResult();
                  return rows;
                },
                c.Input,
                c.Mid,
                codeVersion: null
              )
          )
      );
      b.UseCacheStorage(m => m.Json().AtPath(PathOf("cache.json")));
      b.UseRecordedMetadataStorage(m => m.Json().AtPath(PathOf("metadata.json")));
    });
    return services.BuildServiceProvider();
  }

  private IItem<RecordedMetadata> Metadata() =>
    TestItems.Bind(
      Item.Of<RecordedMetadata>("flowthru.metadata")
        .Persistent()
        .Bind(b => b.Json().AtPath(PathOf("metadata.json")))
    );

  private async Task<IReadOnlyDictionary<string, Flowthru.Caching.InvalidItemMark>> Marks()
  {
    var load = await RecordedMetadataStore.LoadAsync(Metadata());
    Assert.That(load.TryGetMetadata(out var metadata), Is.True, $"refused: {load}");
    return metadata!.InvalidItems;
  }

  [Test]
  public async Task ACheckStartedDuringARewrite_WaitsForIt_AndJudgesTheRewrittenData()
  {
    // Mid holds a rating above one: a check would mark it.
    WriteInput(new Company("C1", 2m));
    using (var first = Host())
      Assert.That(
        (await first.GetRequiredService<IFlowthruService>().RunAsync()).IsSuccess,
        Is.True
      );

    // A step rewrites it with good data, and a check starts mid-rewrite.
    WriteInput(new Company("C1", 0.5m));
    var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    using var host = Host(entered, gate);
    var service = host.GetRequiredService<IFlowthruService>();
    var run = Task.Run(() => service.RunAsync());
    await entered.Task.WaitAsync(TimeSpan.FromSeconds(30));

    var check = Task.Run(() => service.CheckAsync(stateLockWait: TimeSpan.FromSeconds(30)));
    await Task.Delay(300);
    Assert.That(check.IsCompleted, Is.False, "the check waits while the run holds the lock");
    gate.SetResult();

    var ran = await run;
    var report = await check;
    Assert.That(ran.IsSuccess, Is.True, ran.FirstFailure?.Error.Message);
    Assert.That(
      report.Items.Single(i => i.ItemLabel == "Mid").Passed("rating should be at most one"),
      Is.True,
      "the check judged the rewritten data"
    );
    Assert.That(report.InvalidItems, Is.Empty);
    Assert.That(await Marks(), Does.Not.ContainKey("Mid"), "the rewrite's result stands");
  }

  [Test]
  public async Task ACheckStartedDuringARun_WithoutWaiting_IsRefusedNamingTheRun()
  {
    WriteInput(new Company("C1", 0.5m));
    var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    using var host = Host(entered, gate);
    var service = host.GetRequiredService<IFlowthruService>();
    var run = Task.Run(() => service.RunAsync());
    await entered.Task.WaitAsync(TimeSpan.FromSeconds(30));

    try
    {
      var refused = Assert.ThrowsAsync<PreFlightFailedException>(() => service.CheckAsync());
      var locked = refused!.Errors.OfType<PreFlightError.StateLocked>().Single();
      Assert.That(locked.Holders.Single().Operation, Is.EqualTo("run"));
    }
    finally
    {
      gate.SetResult();
    }
    Assert.That((await run).IsSuccess, Is.True);
  }

  [Test]
  public async Task ARun_IsRefusedAtPreFlight_WhileACheckHoldsTheLock()
  {
    WriteInput(new Company("C1", 0.5m));
    await using var check = await new StateLocking().HoldAsync(
      [Metadata()],
      StateLockMode.Exclusive,
      "check",
      TimeSpan.Zero,
      CancellationToken.None
    );
    using var host = Host();

    var result = await host.GetRequiredService<IFlowthruService>().RunAsync();

    Assert.That(result.PreFlightFailed, Is.True);
    var failure = result.StepResults.OfType<StepResult.Failed>().Single();
    Assert.That(failure.StepLabel, Does.StartWith("preflight:state-lock:"));
    Assert.That(
      Flowthru.Diagnostics.RuntimeErrorClassifier.Classify(failure.Error).DiagnosticCode,
      Is.EqualTo("FT3030")
    );
    Assert.That(File.Exists(PathOf("mid.json")), Is.False, "no step ran");
  }

  [Test]
  public async Task ARunWaiting_GoesAheadOnceTheCheckReleasesTheLock()
  {
    WriteInput(new Company("C1", 0.5m));
    var check = await new StateLocking().HoldAsync(
      [Metadata()],
      StateLockMode.Exclusive,
      "check",
      TimeSpan.Zero,
      CancellationToken.None
    );
    using var host = Host();

    var run = host.GetRequiredService<IFlowthruService>()
      .RunAsync(
        options: ExecutionOptions.Default with
        {
          StateLockWait = TimeSpan.FromSeconds(30),
        }
      );
    await Task.Delay(300);
    Assert.That(run.IsCompleted, Is.False);
    await check.DisposeAsync();

    var result = await run;
    Assert.That(result.IsSuccess, Is.True, result.FirstFailure?.Error.Message);
  }

  [Test]
  public async Task ADryRun_TakesNoLock()
  {
    WriteInput(new Company("C1", 0.5m));
    await using var check = await new StateLocking().HoldAsync(
      [Metadata()],
      StateLockMode.Exclusive,
      "check",
      TimeSpan.Zero,
      CancellationToken.None
    );
    using var host = Host();

    var result = await host.GetRequiredService<IFlowthruService>()
      .RunAsync(options: ExecutionOptions.Default with { DryRun = DryRunOption.On });

    Assert.That(result.PreFlightFailed, Is.False, result.FirstFailure?.Error.Message);
  }

  [Test]
  public async Task WithValidationOff_ARunGoesAheadWithoutTheLock()
  {
    WriteInput(new Company("C1", 0.5m));
    await using var check = await new StateLocking().HoldAsync(
      [Metadata()],
      StateLockMode.Exclusive,
      "check",
      TimeSpan.Zero,
      CancellationToken.None
    );
    using var host = Host();

    var result = await host.GetRequiredService<IFlowthruService>()
      .RunAsync(options: ExecutionOptions.Default with { ValidationDepth = ValidationDepth.None });

    Assert.That(result.IsSuccess, Is.True, result.FirstFailure?.Error.Message);
  }

  [Test]
  public async Task MigrateAndClean_AreRefusedWhileARunHoldsTheLock()
  {
    await using var run = await new StateLocking().HoldAsync(
      [Metadata()],
      StateLockMode.Shared,
      "run",
      TimeSpan.Zero,
      CancellationToken.None
    );
    using var host = Host();

    Assert.ThrowsAsync<PreFlightFailedException>(
      () => host.GetRequiredService<StateMigrator>().ApplyAsync(MigrationScope.All)
    );
    Assert.ThrowsAsync<PreFlightFailedException>(
      () => host.GetRequiredService<NamespaceCleaner>().ApplyAsync()
    );
    Assert.ThrowsAsync<PreFlightFailedException>(
      () => host.GetRequiredService<NamespaceCleaner>().AdoptAsync(["Mid"])
    );
    // Planning takes no lock.
    Assert.DoesNotThrowAsync(
      () => host.GetRequiredService<StateMigrator>().PlanAsync(MigrationScope.All)
    );
  }

  /// <summary>Plant staging beside mid.json, last written <paramref name="age"/> ago.</summary>
  private string PlantStaging(string suffix, TimeSpan age)
  {
    var path = PathOf($".mid.json.flowthru-staged-{suffix}");
    File.WriteAllText(path, "[]");
    File.SetLastWriteTimeUtc(path, DateTime.UtcNow - age);
    return path;
  }

  [Test]
  public async Task ARun_KeepsStagingAnotherLiveRunMayStillPublish()
  {
    WriteInput(new Company("C1", 0.5m));
    // Another run took the lock ten minutes ago and is still writing.
    var other = new StateLockHolder(
      "other-run",
      StateLockMode.Shared,
      "run",
      "elsewhere",
      1,
      DateTimeOffset.UtcNow - TimeSpan.FromMinutes(10),
      DateTimeOffset.UtcNow + TimeSpan.FromMinutes(10)
    );
    await StateLocking
      .LockOf(Metadata())!
      .WriteLock(
        new StateLockContent(StateLockContent.CurrentVersion, [other], null).Serialize(),
        null
      )
      .Run();
    // Staged since it took the lock, but long enough ago to be past any lease.
    var inFlight = PlantStaging("inflight", TimeSpan.FromMinutes(5));
    // Staged before it took the lock: no live run's.
    var crashed = PlantStaging("crashed", TimeSpan.FromHours(1));
    using var host = Host();

    var result = await host.GetRequiredService<IFlowthruService>().RunAsync();

    Assert.That(result.IsSuccess, Is.True, string.Join("; ", result.StepResults));
    Assert.That(File.Exists(inFlight), Is.True, "the other run's staging was swept");
    Assert.That(File.Exists(crashed), Is.False, "a crashed run's staging was kept");
  }

  [Test]
  public async Task ARun_AloneInTheLock_SweepsOnlyStagingOlderThanALease()
  {
    WriteInput(new Company("C1", 0.5m));
    var fresh = PlantStaging("fresh", TimeSpan.FromSeconds(1));
    var stale = PlantStaging("stale", TimeSpan.FromMinutes(5));
    using var host = Host();

    var result = await host.GetRequiredService<IFlowthruService>().RunAsync();

    Assert.That(result.IsSuccess, Is.True, string.Join("; ", result.StepResults));
    Assert.That(File.Exists(fresh), Is.True, "staging younger than a lease may be a run's");
    Assert.That(File.Exists(stale), Is.False);
  }

  [Test]
  public async Task Unlock_ListsTheHolders_AndBreaksOnlyTheOneNamed()
  {
    var locking = new StateLocking();
    await using var first = await locking.HoldAsync(
      [Metadata()],
      StateLockMode.Shared,
      "run",
      TimeSpan.Zero,
      CancellationToken.None
    );
    await using var second = await locking.HoldAsync(
      [Metadata()],
      StateLockMode.Shared,
      "run",
      TimeSpan.Zero,
      CancellationToken.None
    );
    using var host = Host();
    var locks = host.GetRequiredService<StateLocks>();

    var listed = (await locks.ListAsync()).Single();
    Assert.That(listed.Location, Is.EqualTo(PathOf("metadata.json") + ".lock"));
    Assert.That(listed.Holders.Select(h => h.Id), Is.EquivalentTo(new[] { first.Id, second.Id }));

    var kept = (await locks.BreakAsync([first.Id])).Single();

    Assert.That(kept.Removed, Is.Empty, "a live holder is broken only when forced");
    Assert.That(kept.Refused.Select(h => h.Id), Is.EqualTo(new[] { first.Id }));
    Assert.That(kept.Holders, Has.Count.EqualTo(2));

    var broken = (await locks.BreakAsync([first.Id], force: true)).Single();

    Assert.That(broken.Removed.Select(h => h.Id), Is.EqualTo(new[] { first.Id }));
    Assert.That(broken.Refused, Is.Empty);
    Assert.That(broken.Holders.Select(h => h.Id), Is.EqualTo(new[] { second.Id }));
  }

  [Test]
  public async Task UnlockAll_KeepsLiveHolders_AndRemovesThoseWhoseLeaseLapsed()
  {
    var store = StateLocking.LockOf(Metadata())!;
    var now = DateTimeOffset.UtcNow;
    StateLockHolder Holder(string id, string operation, StateLockMode mode, TimeSpan expiresIn) =>
      new(id, mode, operation, "host", 1, now - TimeSpan.FromMinutes(1), now + expiresIn);
    await store
      .WriteLock(
        new StateLockContent(
          StateLockContent.CurrentVersion,
          [
            Holder("gone", "run", StateLockMode.Shared, TimeSpan.FromSeconds(-5)),
            Holder("live", "migrate", StateLockMode.Exclusive, TimeSpan.FromMinutes(5)),
          ],
          null
        ).Serialize(),
        null
      )
      .Run();
    using var host = Host();
    var locks = host.GetRequiredService<StateLocks>();

    var after = (await locks.BreakAsync([], all: true)).Single();

    Assert.That(after.Removed.Select(h => h.Id), Is.EqualTo(new[] { "gone" }));
    Assert.That(after.Refused.Select(h => h.Id), Is.EqualTo(new[] { "live" }));
    Assert.That(after.Holders.Select(h => h.Id), Is.EqualTo(new[] { "live" }));

    var forced = (await locks.BreakAsync([], all: true, force: true)).Single();
    Assert.That(forced.Holders, Is.Empty);
  }

  [Test]
  public async Task UnlockAll_ResetsAnUnreadableLockRecord()
  {
    var store = StateLocking.LockOf(Metadata())!;
    await store.WriteLock("garbage", null).Run();
    using var host = Host();
    var locks = host.GetRequiredService<StateLocks>();
    Assert.That((await locks.ListAsync()).Single().Problem, Does.Contain("isn't valid JSON"));

    var reset = (await locks.BreakAsync([], all: true)).Single();

    Assert.That(reset.Problem, Is.Null);
    Assert.That(reset.Holders, Is.Empty);
    await using var check = await new StateLocking().HoldAsync(
      [Metadata()],
      StateLockMode.Exclusive,
      "check",
      TimeSpan.Zero,
      CancellationToken.None
    );
  }

  [Test]
  public async Task ARunWhoseLockIsBrokenMidRun_StillSaves_AndFailsWithFT4011()
  {
    WriteInput(new Company("C1", 0.5m));
    var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    using var host = Host(entered, gate);
    var run = Task.Run(() => host.GetRequiredService<IFlowthruService>().RunAsync());
    await entered.Task.WaitAsync(TimeSpan.FromSeconds(30));

    var holder = (await host.GetRequiredService<StateLocks>().ListAsync())
      .Single()
      .Holders.Single();
    await host.GetRequiredService<StateLocks>().BreakAsync([holder.Id], force: true);
    gate.SetResult();
    var result = await run;

    Assert.That(File.Exists(PathOf("mid.json")), Is.True);
    var failure = result.StepResults.OfType<StepResult.Failed>().Single();
    Assert.That(failure.StepLabel, Is.EqualTo("state-lock"));
    Assert.That(
      Flowthru.Diagnostics.RuntimeErrorClassifier.Classify(failure.Error).DiagnosticCode,
      Is.EqualTo("FT4011")
    );
  }
}
