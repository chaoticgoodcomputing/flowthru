using System.Runtime.CompilerServices;
using Flowthru.Caching;
using Flowthru.Data.Catalog;
using Flowthru.Flow;
using Flowthru.Hosting;
using Flowthru.Prelude;
using Flowthru.Tests.Kits.Catalog;
using Microsoft.Extensions.DependencyInjection;

namespace Flowthru.Core.Tests.Flow;

/// <summary>
/// A run drops its hold on the value of an in-memory item it writes once
/// every step of the run that reads it has succeeded, so the garbage
/// collector can reclaim it while the rest of the run goes on.
/// </summary>
[TestFixture]
[Category("Flow")]
public class IntermediateReleaseTests
{
  /// <summary>A value big enough to notice, made where no test local can hold it.</summary>
  public sealed class Payload
  {
    public byte[] Bytes { get; } = new byte[64 * 1024];
  }

  /// <summary>Where a step leaves a weak reference to the value it made.</summary>
  private sealed class Made
  {
    public WeakReference? Value { get; set; }
  }

  [MethodImpl(MethodImplOptions.NoInlining)]
  private static Payload Make(Made made)
  {
    var payload = new Payload();
    made.Value = new WeakReference(payload);
    return payload;
  }

  private static void Collect()
  {
    GC.Collect();
    GC.WaitForPendingFinalizers();
    GC.Collect();
  }

  private static async Task<string> FailureOf<T>(IItem<T> item) =>
    await item.Load().Run() switch
    {
      EffResult<T>.Failure f => f.Error.Message,
      EffResult<T>.Success s => throw new AssertionException(
        $"'{item.Label}' still holds {s.Value}; expected it to be released."
      ),
    };

  private static async Task<T> ValueOf<T>(IItem<T> item) =>
    await item.Load().Run() switch
    {
      EffResult<T>.Success s => s.Value,
      EffResult<T>.Failure f => throw new AssertionException(
        $"'{item.Label}' couldn't be read: {f.Error.Message}"
      ),
    };

  [Test]
  public async Task AnIntermediate_IsCollectable_OnceItsOnlyReaderSucceeds()
  {
    var seed = TestItems.Memory<int>("rel-gc-seed");
    var payload = TestItems.Memory<Payload>("rel-gc-payload");
    var size = TestItems.Memory<int>("rel-gc-size");
    await seed.Save(1).Run();
    var made = new Made();

    var flow = FlowBuilder.CreateFlow(
      "rel-gc",
      b =>
      {
        b.AddStep<int, Payload>("make", _ => Make(made), seed, payload);
        b.AddStep<Payload, int>("measure", p => p.Bytes.Length, payload, size);
      }
    );

    var result = await flow.RunAsync();
    Assert.That(result.IsSuccess, Is.True, string.Join("; ", result.StepResults));
    Collect();

    Assert.That(made.Value, Is.Not.Null);
    Assert.That(made.Value!.IsAlive, Is.False, "Core still holds the intermediate's value.");
    Assert.That(await ValueOf(size), Is.EqualTo(64 * 1024));
  }

  [Test]
  public async Task WithReleaseOff_AnIntermediateStaysHeld()
  {
    var seed = TestItems.Memory<int>("rel-off-seed");
    var payload = TestItems.Memory<Payload>("rel-off-payload");
    var size = TestItems.Memory<int>("rel-off-size");
    await seed.Save(1).Run();
    var made = new Made();

    var flow = FlowBuilder.CreateFlow(
      "rel-off",
      b =>
      {
        b.AddStep<int, Payload>("make", _ => Make(made), seed, payload);
        b.AddStep<Payload, int>("measure", p => p.Bytes.Length, payload, size);
      }
    );

    var result = await flow.RunAsync(new ExecutionOptions { ReleaseIntermediates = false });
    Assert.That(result.IsSuccess, Is.True, string.Join("; ", result.StepResults));
    Collect();

    Assert.That(made.Value!.IsAlive, Is.True);
    Assert.That((await ValueOf(payload)).Bytes, Has.Length.EqualTo(64 * 1024));
  }

  [Test]
  public async Task ReadingAReleasedIntermediate_FailsNamingWhyItIsGone()
  {
    var seed = TestItems.Memory<int>("rel-read-seed");
    var middle = TestItems.Memory<int>("rel-read-middle");
    var end = TestItems.Memory<int>("rel-read-end");
    await seed.Save(1).Run();

    var flow = FlowBuilder.CreateFlow(
      "rel-read",
      b =>
      {
        b.AddStep<int, int>("first", x => x + 1, seed, middle);
        b.AddStep<int, int>("second", x => x + 1, middle, end);
      }
    );

    var result = await flow.RunAsync();
    Assert.That(result.IsSuccess, Is.True, string.Join("; ", result.StepResults));

    var message = await FailureOf(middle);
    Assert.That(message, Does.Contain("'rel-read-middle'"));
    Assert.That(message, Does.Contain("released"));
    Assert.That(message, Does.Contain("'second'"));
    Assert.That(message, Does.Contain(nameof(ExecutionOptions.ReleaseIntermediates)));
    Assert.That(await middle.Exists().Run(), Is.InstanceOf<EffResult<bool>.Success>());
    Assert.That(((EffResult<bool>.Success)await middle.Exists().Run()).Value, Is.False);
  }

  [Test]
  public async Task AReleasedIntermediate_HoldsAgain_OnceWritten()
  {
    var middle = TestItems.Memory<int>("rel-rewrite-middle");
    var end = TestItems.Memory<int>("rel-rewrite-end");

    var flow = FlowBuilder.CreateFlow(
      "rel-rewrite",
      b =>
      {
        b.AddStep<int>("first", () => 41, middle);
        b.AddStep<int, int>("second", x => x + 1, middle, end);
      }
    );

    Assert.That((await flow.RunAsync()).IsSuccess, Is.True);
    Assert.That((await flow.RunAsync()).IsSuccess, Is.True, "a second run rewrites it");
    await middle.Save(7).Run();
    Assert.That(await ValueOf(middle), Is.EqualTo(7));
  }

  [Test]
  public async Task AnOutputNoStepReads_StaysReadableAfterTheRun()
  {
    var seed = TestItems.Memory<int>("rel-terminal-seed");
    var middle = TestItems.Memory<int>("rel-terminal-middle");
    var end = TestItems.Memory<int>("rel-terminal-end");
    await seed.Save(1).Run();

    var flow = FlowBuilder.CreateFlow(
      "rel-terminal",
      b =>
      {
        b.AddStep<int, int>("first", x => x + 1, seed, middle);
        b.AddStep<int, int>("second", x => x * 10, middle, end);
      }
    );

    Assert.That((await flow.RunAsync()).IsSuccess, Is.True);
    Assert.That(await ValueOf(end), Is.EqualTo(20));
  }

  [Test]
  public async Task AnInputTheRunDoesNotWrite_IsNeverReleased()
  {
    var seed = TestItems.Memory<int>("rel-seed-seed");
    var end = TestItems.Memory<int>("rel-seed-end");
    await seed.Save(3).Run();

    var flow = FlowBuilder.CreateFlow(
      "rel-seed",
      b => b.AddStep<int, int>("only", x => x * 2, seed, end)
    );

    Assert.That((await flow.RunAsync()).IsSuccess, Is.True);
    Assert.That((await flow.RunAsync()).IsSuccess, Is.True, "a second run reads it again");
    Assert.That(await ValueOf(seed), Is.EqualTo(3));
  }

  [Test]
  public async Task AnItemTwoStepsRead_IsHeldUntilTheLastOfThemSucceeds(
    [Values(1, 4)] int parallelism
  )
  {
    var seed = TestItems.Memory<int>($"rel-two-seed-{parallelism}");
    var shared = TestItems.Memory<int>($"rel-two-shared-{parallelism}");
    var early = TestItems.Memory<int>($"rel-two-early-{parallelism}");
    var late = TestItems.Memory<int>($"rel-two-late-{parallelism}");
    await seed.Save(5).Run();

    // "late" reads "early"'s output too, so it always runs after "early" has
    // finished with the shared item.
    var flow = FlowBuilder.CreateFlow(
      $"rel-two-{parallelism}",
      b =>
      {
        b.AddStep<int, int>("produce", x => x, seed, shared);
        b.AddStep<int, int>("early", x => x + 1, shared, early);
        b.AddStep<int, int, int>("late", t => t.Item1 + t.Item2, (shared, early), late);
      }
    );

    var result = await flow.RunAsync(new ExecutionOptions { Parallelism = parallelism });
    Assert.That(result.IsSuccess, Is.True, string.Join("; ", result.StepResults));
    Assert.That(await ValueOf(late), Is.EqualTo(11));
    Assert.That(await FailureOf(shared), Does.Contain("'late'"));
  }

  [Test]
  public async Task AFailedReader_LeavesItsInputHeld_SoARetrySeesIt()
  {
    var seed = TestItems.Memory<int>("rel-retry-seed");
    var middle = TestItems.Memory<int>("rel-retry-middle");
    var end = TestItems.Memory<int>("rel-retry-end");
    await seed.Save(1).Run();
    var attempts = 0;

    var flow = FlowBuilder.CreateFlow(
      "rel-retry",
      b =>
      {
        b.AddStep<int, int>("first", x => x + 1, seed, middle);
        b.AddStep<int, int>(
          "flaky",
          x => ++attempts == 1 ? throw new InvalidOperationException("flaked") : x * 10,
          middle,
          end
        );
      }
    );

    var failed = await flow.RunAsync();
    Assert.That(failed.IsSuccess, Is.False);
    Assert.That(await ValueOf(middle), Is.EqualTo(2), "a failed reader keeps its input");

    var retried = await flow.RunSliceAsync(
      new FlowSliceStrategy.Only(new HashSet<string> { "flaky" })
    );
    Assert.That(retried.IsSuccess, Is.True, string.Join("; ", retried.StepResults));
    Assert.That(await ValueOf(end), Is.EqualTo(20));
  }

  [Test]
  public async Task AStepServedFromTheCache_CountsAsHavingRead()
  {
    var seed = TestItems.Memory<int>("rel-cache-seed");
    var shared = TestItems.Memory<int>("rel-cache-shared");
    var ran = TestItems.Memory<int>("rel-cache-ran");
    var cached = TestItems.Memory<int>("rel-cache-cached");
    await seed.Save(1).Run();

    var flow = FlowBuilder.CreateFlow(
      "rel-cache",
      b =>
      {
        b.AddStep<int, int>("produce", x => x, seed, shared);
        b.AddStep<int, int>("runs", x => x + 1, shared, ran);
        b.AddStep<int, int>("fresh", x => x + 2, shared, cached);
      }
    );
    var plan = CachePlan.Empty with
    {
      FreshStepLabels = new HashSet<string>(StringComparer.Ordinal) { "fresh" },
    };

    var result = await flow.RunAsync(new ExecutionOptions { CachePlan = plan });
    Assert.That(result.IsSuccess, Is.True, string.Join("; ", result.StepResults));
    Assert.That(
      ((StepResult.Succeeded)result.StepResults.Single(r => r.StepLabel == "fresh")).Reason,
      Is.EqualTo("cached")
    );
    Assert.That(await FailureOf(shared), Does.Contain("released"));
  }

  [Test]
  public async Task ALazyOutput_StillReadsItsReleasedInput()
  {
    var source = TestItems.Memory<IEnumerable<int>>("rel-lazy-source");
    var evens = TestItems.Memory<IEnumerable<int>>("rel-lazy-evens");

    var flow = FlowBuilder.CreateFlow(
      "rel-lazy",
      b =>
      {
        b.AddStep<IEnumerable<int>>("produce", () => new[] { 1, 2, 3, 4 }, source);
        b.AddStep<IEnumerable<int>, IEnumerable<int>>(
          "filter",
          rows => rows.Where(r => r % 2 == 0),
          source,
          evens
        );
      }
    );

    Assert.That((await flow.RunAsync()).IsSuccess, Is.True);
    Assert.That(await FailureOf(source), Does.Contain("released"));
    Assert.That(await ValueOf(evens), Is.EqualTo(new[] { 2, 4 }));
  }

  [Test]
  public async Task ADryRun_ReleasesNothing()
  {
    var middle = TestItems.Memory<int>("rel-dry-middle");
    var end = TestItems.Memory<int>("rel-dry-end");
    await middle.Save(4).Run();

    var flow = FlowBuilder.CreateFlow(
      "rel-dry",
      b =>
      {
        b.AddStep<int>("first", () => 1, middle);
        b.AddStep<int, int>("second", x => x + 1, middle, end);
      }
    );

    await flow.RunAsync(new ExecutionOptions { DryRun = DryRunOption.On });
    Assert.That(await ValueOf(middle), Is.EqualTo(4));
  }

  // ── Through the host ───────────────────────────────────────────────────

  public sealed class HostedCatalog : CatalogAbstract
  {
    public IItem<int> Seed => Declare(Item.Of<int>("seed").Bind(b => b.Memory()));

    public IItem<int> Middle => Declare(Item.Of<int>("middle").Bind(b => b.Memory()));

    public IItem<int> End => Declare(Item.Of<int>("end").Bind(b => b.Memory()));
  }

  [Test]
  public async Task AHostedRun_ReleasesItsIntermediates_AndKeepsItsOutputs()
  {
    var catalog = new HostedCatalog();
    await catalog.Seed.Save(2).Run();
    var services = new ServiceCollection();
    services.AddFlowthru(b =>
    {
      b.RegisterCatalog(_ => catalog);
      b.RegisterFlow<HostedCatalog>(
        "main",
        c =>
          FlowBuilder.CreateFlow(
            "main",
            p =>
            {
              p.AddStep<int, int>("first", x => x + 1, c.Seed, c.Middle);
              p.AddStep<int, int>("second", x => x * 10, c.Middle, c.End);
            }
          )
      );
    });
    await using var sp = services.BuildServiceProvider();
    var flowthru = sp.GetRequiredService<IFlowthruService>();

    var first = await flowthru.RunAsync("main");
    Assert.That(first.IsSuccess, Is.True, string.Join("; ", first.StepResults));
    Assert.That(await ValueOf(catalog.End), Is.EqualTo(30));
    Assert.That(await FailureOf(catalog.Middle), Does.Contain("released"));

    var second = await flowthru.RunAsync("main");
    Assert.That(second.IsSuccess, Is.True, "a later run of the same host writes it again");
    Assert.That(await ValueOf(catalog.Seed), Is.EqualTo(2));
  }

  // ── Write-audit-publish ────────────────────────────────────────────────

  public sealed class StagedCatalog : CatalogAbstract
  {
    public IItem<int> Orders =>
      Declare(Item.Of<int>("orders").Staged(b => b.Memory()).Bind(b => b.Memory()));
  }

  [Test]
  public async Task AStagingItemInMemory_IsReleasedOncePublished()
  {
    var catalog = new StagedCatalog();
    var flow = FlowBuilder.CreateFlow(
      "rel-wap",
      p => p.AddStep<int>("write", () => 9, catalog.Orders)
    );

    var result = await flow.RunAsync();
    Assert.That(result.IsSuccess, Is.True, string.Join("; ", result.StepResults));
    Assert.That(await ValueOf(catalog.Orders), Is.EqualTo(9));
    Assert.That(await FailureOf(catalog.Orders.Staging()), Does.Contain("released"));
  }
}
