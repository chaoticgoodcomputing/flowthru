using Flowthru.Data.Catalog;
using Flowthru.Data.Schema;
using Flowthru.Flow;
using Flowthru.Hosting;
using Flowthru.State;
using Microsoft.Extensions.DependencyInjection;

namespace Flowthru.Cli.Tests;

/// <summary>
/// The state lock from the command line: <c>--wait</c>, the refusals of
/// <c>migrate --apply</c> and <c>clean --apply</c> while a run holds the
/// lock, and <c>flowthru unlock</c>, which shows and breaks it.
/// </summary>
[TestFixture]
[NonParallelizable]
public class StateLockCommandTests
{
  public sealed record Row(string Id) : IStructuredSerializable;

  public sealed class RowsCatalog(string dir) : CatalogAbstract
  {
    public IItem<IEnumerable<Row>> Input =>
      Declare(
        Item.Of<IEnumerable<Row>>("Input")
          .Bind(b => b.Json().AtPath(Path.Combine(dir, "input.json")))
      );

    public IItem<IEnumerable<Row>> Output =>
      Declare(
        Item.Of<IEnumerable<Row>>("Output")
          .Bind(b => b.Json().AtPath(Path.Combine(dir, "output.json")))
      );
  }

  private static TaskCompletionSource? _entered;
  private static TaskCompletionSource? _gate;

  private static IEnumerable<Row> Copy(IEnumerable<Row> rows)
  {
    _entered?.TrySetResult();
    _gate?.Task.GetAwaiter().GetResult();
    return rows;
  }

  private string _dir = null!;
  private StringWriter _out = null!;
  private StringWriter _err = null!;

  [SetUp]
  public void SetUp()
  {
    _dir = Path.Combine(Path.GetTempPath(), $"flowthru-lock-cli-{Guid.NewGuid():N}");
    Directory.CreateDirectory(_dir);
    File.WriteAllText(PathOf("input.json"), "[{\"Id\":\"R1\"}]");
    _out = new StringWriter();
    _err = new StringWriter();
    Console.SetOut(_out);
    Console.SetError(_err);
    _entered = null;
    _gate = null;
  }

  [TearDown]
  public void TearDown()
  {
    _gate?.TrySetResult();
    _out.Dispose();
    _err.Dispose();
    try
    {
      Directory.Delete(_dir, recursive: true);
    }
    catch (IOException) { }
  }

  private string PathOf(string name) => Path.Combine(_dir, name);

  private void Configure(IServiceCollection services) =>
    services.AddFlowthru(b =>
    {
      b.RegisterCatalog(_ => new RowsCatalog(_dir));
      b.RegisterFlow<RowsCatalog>(
        "main",
        c =>
          FlowBuilder.CreateFlow(
            "main",
            p => p.AddStep("copy", (IEnumerable<Row> r) => Copy(r), c.Input, c.Output)
          )
      );
      b.UseCacheStorage(c => c.Json().AtPath(PathOf("cache.json")));
      b.UseRecordedMetadataStorage(m => m.Json().AtPath(PathOf("metadata.json")));
    });

  private Task<int> Cli(params string[] args) => FlowthruCli.RunStandaloneAsync(args, Configure);

  /// <summary>Start a run whose step waits for <see cref="_gate"/>, and wait until it does.</summary>
  private async Task<Task<int>> StartHeldRun()
  {
    _entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    _gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var run = Task.Run(() => Cli());
    await _entered.Task.WaitAsync(TimeSpan.FromSeconds(30));
    return run;
  }

  private async Task<IReadOnlyList<StateLockStatus>> Locks()
  {
    var services = new ServiceCollection();
    Configure(services);
    await using var provider = services.BuildServiceProvider();
    return await provider.GetRequiredService<StateLocks>().ListAsync();
  }

  [TestCase("500ms", 500)]
  [TestCase("30s", 30_000)]
  [TestCase("1.5s", 1_500)]
  [TestCase("5m", 300_000)]
  [TestCase("1h", 3_600_000)]
  [TestCase("00:01:30", 90_000)]
  public void Wait_TakesATimeout(string raw, int milliseconds)
  {
    var parsed = ArgumentParser.Parse(new[] { "--wait", raw });

    Assert.That(parsed.StateLockWait, Is.EqualTo(TimeSpan.FromMilliseconds(milliseconds)));
    Assert.That(parsed.Options.StateLockWait, Is.EqualTo(parsed.StateLockWait));
  }

  [Test]
  public void Wait_DefaultsToRefusingAtOnce() =>
    Assert.That(
      ArgumentParser.Parse(Array.Empty<string>()).StateLockWait,
      Is.EqualTo(TimeSpan.Zero)
    );

  [TestCase("soon")]
  [TestCase("-5s")]
  [TestCase("5d")]
  public void Wait_RefusesAValueThatIsntATimeout(string raw) =>
    Assert.Throws<ArgumentException>(() => ArgumentParser.Parse(new[] { "--wait", raw }));

  [Test]
  public void Wait_RequiresAValue() =>
    Assert.Throws<ArgumentException>(() => ArgumentParser.Parse(new[] { "--wait" }));

  [Test]
  public void Lease_TakesATimeout()
  {
    var parsed = ArgumentParser.Parse(new[] { "check", "--lease", "2m" });

    Assert.That(parsed.StateLockLease, Is.EqualTo(TimeSpan.FromMinutes(2)));
  }

  [Test]
  public void Lease_DefaultsToTheHosts() =>
    Assert.That(ArgumentParser.Parse(Array.Empty<string>()).StateLockLease, Is.Null);

  [Test]
  public void Lease_RefusesLessThanThreeSeconds() =>
    Assert.Throws<ArgumentException>(() => ArgumentParser.Parse(new[] { "--lease", "1s" }));

  [Test]
  public void Lease_RequiresAValue() =>
    Assert.Throws<ArgumentException>(() => ArgumentParser.Parse(new[] { "--lease" }));

  [Test]
  public async Task ARunWithALease_HoldsItsLockForThatLong()
  {
    _entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    _gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var run = Task.Run(() => Cli("--lease", "2m"));
    await _entered.Task.WaitAsync(TimeSpan.FromSeconds(30));

    var holder = (await Locks()).Single().Holders.Single();
    _gate.SetResult();

    Assert.That(holder.ExpiresAt - holder.AcquiredAt, Is.EqualTo(TimeSpan.FromMinutes(2)));
    Assert.That(await run, Is.EqualTo(0));
  }

  [Test]
  public async Task ARun_SavesTheCacheManifestUnderItsOwnLockRecord()
  {
    Assert.That(await Cli(), Is.EqualTo(0));

    Assert.That(File.Exists(PathOf("cache.json.lock")), Is.True);
  }

  [Test]
  public void Unlock_ParsesAsItsOwnCommand()
  {
    var listing = ArgumentParser.Parse(new[] { "unlock" });
    var breaking = ArgumentParser.Parse(new[] { "unlock", "a1,b2", "c3", "--apply" });
    var all = ArgumentParser.Parse(new[] { "unlock", "--all", "--apply" });

    Assert.That(listing.Unlock, Is.True);
    Assert.That(listing.ApplyUnlock, Is.False);
    Assert.That(breaking.UnlockHolders, Is.EqualTo(new[] { "a1", "b2", "c3" }));
    Assert.That(breaking.ApplyUnlock, Is.True);
    Assert.That(all.UnlockAll, Is.True);
  }

  [TestCase("unlock", "--apply")]
  [TestCase("unlock", "a1", "--all")]
  public void Unlock_RefusesConflictingArguments(params string[] args) =>
    Assert.Throws<ArgumentException>(() => ArgumentParser.Parse(args));

  [Test]
  public async Task Unlock_WithNoLockHeld_SaysSo()
  {
    var exit = await Cli("unlock");

    Assert.That(exit, Is.EqualTo(0));
    Assert.That(_out.ToString(), Does.Contain("metadata.json.lock: not locked"));
  }

  [Test]
  public async Task Unlock_ListsTheRunHoldingTheLock_AndChangesNothing()
  {
    var run = await StartHeldRun();

    var exit = await Cli("unlock");
    var holder = (await Locks()).Single().Holders.Single();
    _gate!.SetResult();

    Assert.That(exit, Is.EqualTo(0));
    Assert.That(_out.ToString(), Does.Contain($"run {holder.Id} (shared, process"));
    Assert.That(await run, Is.EqualTo(0), "the run kept its lock");
  }

  [Test]
  public async Task UnlockApply_BreaksTheNamedHolder_AndTheRunReportsThatItLostTheLock()
  {
    var run = await StartHeldRun();
    var holder = (await Locks()).Single().Holders.Single();

    var shown = await Cli("unlock", holder.Id);
    Assert.That(shown, Is.EqualTo(0));
    Assert.That(_out.ToString(), Does.Contain("would remove").And.Contain("--apply"));
    Assert.That((await Locks()).Single().Holders, Has.Count.EqualTo(1));

    var refused = await Cli("unlock", holder.Id, "--apply");
    Assert.That(refused, Is.EqualTo(1), "a live holder is kept without --force");
    Assert.That(
      _out.ToString(),
      Does.Contain($"kept run {holder.Id}")
        .And.Contain("its lease is live, so it is still running")
        .And.Contain("--apply --force")
    );
    Assert.That((await Locks()).Single().Holders, Has.Count.EqualTo(1));

    var exit = await Cli("unlock", holder.Id, "--apply", "--force");
    _gate!.SetResult();

    Assert.That(exit, Is.EqualTo(0));
    Assert.That(_out.ToString(), Does.Contain($"removed run {holder.Id}"));
    Assert.That(await run, Is.EqualTo(1));
    Assert.That(_err.ToString(), Does.Contain("FT4011"));
    Assert.That(File.Exists(PathOf("output.json")), Is.True, "the run still wrote its output");
  }

  [Test]
  public async Task Unlock_AHolderThatHoldsNothing_ExitsTwo()
  {
    var exit = await Cli("unlock", "nobody", "--apply");

    Assert.That(exit, Is.EqualTo(2));
    Assert.That(_out.ToString(), Does.Contain("No state lock is held by nobody"));
  }

  [Test]
  public async Task MigrateApply_WhileARunHoldsTheLock_IsRefusedWithFT3030()
  {
    var run = await StartHeldRun();

    var exit = await Cli("migrate", "--apply");
    _gate!.SetResult();

    Assert.That(exit, Is.EqualTo(1));
    Assert.That(_err.ToString(), Does.Contain("FT3030").And.Contain("run "));
    Assert.That(await run, Is.EqualTo(0));
  }

  [Test]
  public async Task CleanApply_WhileARunHoldsTheLock_IsRefusedWithFT3030()
  {
    var run = await StartHeldRun();

    var exit = await Cli("clean", "--apply");
    _gate!.SetResult();

    Assert.That(exit, Is.EqualTo(1));
    Assert.That(_err.ToString(), Does.Contain("FT3030"));
    Assert.That(await run, Is.EqualTo(0));
  }

  [Test]
  public async Task ARun_WhileAnotherRunHoldsTheLock_GoesAhead()
  {
    var first = await StartHeldRun();
    var gate = _gate!;
    _entered = null;
    _gate = null;

    var second = await Cli();
    gate.SetResult();

    Assert.That(second, Is.EqualTo(0), "runs share the lock");
    Assert.That(await first, Is.EqualTo(0));
  }
}
