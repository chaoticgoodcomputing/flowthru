using Flowthru.Caching;
using Flowthru.Cli;
using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;
using Flowthru.Data.Schema;
using Flowthru.Flow;
using Flowthru.Hosting;
using Flowthru.State;
using Microsoft.Extensions.DependencyInjection;

namespace Flowthru.Cli.Tests;

/// <summary>
/// <c>flowthru check --env &lt;name&gt; [--item …] [--force]</c>
/// evaluates the <c>OnDemand</c> checks against stored data, honoring the
/// check cache and ttls, and sets the exit code for cron or CI.
/// </summary>
[TestFixture]
[NonParallelizable]
public class CheckCommandTests
{
  public sealed record Order(string Id, decimal Total) : IStructuredSerializable;

  private static int _totals;
  private static int _ids;

  private static bool CountTotal(Order o)
  {
    Interlocked.Increment(ref _totals);
    return o.Total >= 0m;
  }

  private static bool CountId(Order o)
  {
    Interlocked.Increment(ref _ids);
    return o.Id.Length > 0;
  }

  private string _dir = null!;

  [SetUp]
  public void SetUp()
  {
    _dir = Path.Combine(Path.GetTempPath(), $"flowthru-check-cli-{Guid.NewGuid():N}");
    Directory.CreateDirectory(_dir);
    _totals = 0;
    _ids = 0;
    Console.SetOut(new StringWriter());
    Console.SetError(new StringWriter());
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

  public sealed class OrdersCatalog(
    string orders,
    string copy,
    TimeSpan? ttl,
    CheckSeverity severity
  ) : CatalogAbstract
  {
    public IItem<IEnumerable<Order>> Orders =>
      Declare(
        Item.Of<IEnumerable<Order>>("Orders")
          .CheckEach(
            condition: o => CountTotal(o),
            label: "totals should not be negative",
            at: CheckAt.OnDemand,
            severity: severity,
            ttl: ttl
          )
          .Observe(metric: rows => rows.Sum(o => o.Total), label: "total")
          .Bind(b => b.Json().AtPath(orders))
      );

    public IItem<IEnumerable<Order>> Copy =>
      Declare(
        Item.Of<IEnumerable<Order>>("Copy")
          .CheckEach(
            condition: o => CountId(o),
            label: "ids should not be blank",
            at: CheckAt.OnDemand
          )
          .Bind(b => b.Json().AtPath(copy))
      );
  }

  private void Write(string name, params Order[] orders) =>
    File.WriteAllText(
      Path.Combine(_dir, name),
      "[" + string.Join(",", orders.Select(o => $"{{\"Id\":\"{o.Id}\",\"Total\":{o.Total}}}")) + "]"
    );

  private Task<int> Check(
    string[] args,
    TimeSpan? ttl = null,
    CheckSeverity severity = CheckSeverity.Error,
    TextWriter? output = null
  )
  {
    Console.SetOut(output ?? new StringWriter());
    return FlowthruCli.RunStandaloneAsync(
      args,
      services =>
        services.AddFlowthru(b =>
        {
          b.RegisterCatalog(_ => new OrdersCatalog(
            Path.Combine(_dir, "orders.json"),
            Path.Combine(_dir, "copy.json"),
            ttl,
            severity
          ));
          b.RegisterFlow<OrdersCatalog>(
            "main",
            c =>
              FlowBuilder.CreateFlow(
                "main",
                p => p.AddStep("copy", (IEnumerable<Order> r) => r, c.Orders, c.Copy)
              )
          );
          b.UseCacheStorage(_ =>
            ItemFactory.Singleton.Json<CacheManifest>(
              "flowthru.cache",
              Path.Combine(_dir, "cache.json")
            )
          );
          b.UseRecordedMetadataStorage(_ => MetadataItem());
        })
    );
  }

  [Test]
  public void Check_ParsesAsItsOwnCommand()
  {
    var parsed = ArgumentParser.Parse(
      new[]
      {
        "check",
        "--env",
        "Production",
        "--item",
        "Orders,Copy",
        "--item",
        "Other",
        "--force",
      }
    );

    Assert.That(parsed.RunChecks, Is.True);
    Assert.That(parsed.Environment, Is.EqualTo("Production"));
    Assert.That(parsed.CheckItems, Is.EqualTo(new[] { "Orders", "Copy", "Other" }));
    Assert.That(parsed.ForceChecks, Is.True);
  }

  [Test]
  public void Force_IsOnlyForCheck()
  {
    Assert.Throws<ArgumentException>(() => ArgumentParser.Parse(new[] { "--force" }));
  }

  [Test]
  public async Task Check_RunsTheOnDemandChecks_AndExitsZeroWhenTheyPass()
  {
    Write("orders.json", new Order("O1", 5m), new Order("O2", 7m));
    Write("copy.json", new Order("O1", 5m));
    var output = new StringWriter();

    var exit = await Check(new[] { "check", "--env", "Production" }, output: output);

    Assert.That(exit, Is.EqualTo(0));
    Assert.That(_totals, Is.EqualTo(2));
    Assert.That(_ids, Is.EqualTo(1));
    Assert.That(output.ToString(), Does.Contain("totals should not be negative"));
    Assert.That(File.Exists(Path.Combine(_dir, "copy.json")), Is.True, "no step ran over it");
  }

  [Test]
  public async Task Check_PrintsEveryObservation()
  {
    Write("orders.json", new Order("O1", 5m), new Order("O2", 7m));
    Write("copy.json", new Order("O1", 5m));
    var output = new StringWriter();

    var exit = await Check(new[] { "check" }, output: output);

    Assert.That(exit, Is.EqualTo(0));
    Assert.That(output.ToString(), Does.Contain("◆ Orders: total = 12"));
  }

  [Test]
  public async Task Check_ExitsNonZero_OnAnErrorFailure_ButNotOnAWarning()
  {
    Write("orders.json", new Order("O1", -5m));
    Write("copy.json", new Order("O1", 5m));

    var error = await Check(new[] { "check" });
    var warning = await Check(new[] { "check" }, severity: CheckSeverity.Warn);

    Assert.That(error, Is.EqualTo(1));
    Assert.That(warning, Is.EqualTo(0));
  }

  [Test]
  public async Task Check_ReusesCachedPasses_UnlessForced()
  {
    Write("orders.json", new Order("O1", 5m));
    Write("copy.json", new Order("O1", 5m));

    await Check(new[] { "check" });
    _totals = 0;
    var cached = await Check(new[] { "check" });
    Assert.That(cached, Is.EqualTo(0));
    Assert.That(_totals, Is.EqualTo(0), "the pass recorded against the unchanged file is reused");

    var forced = await Check(new[] { "check", "--force" });
    Assert.That(forced, Is.EqualTo(0));
    Assert.That(_totals, Is.EqualTo(1), "--force re-runs every check");
  }

  [Test]
  public async Task Check_MarksAReusedPass_AsCached()
  {
    Write("orders.json", new Order("O1", 5m));
    Write("copy.json", new Order("O1", 5m));

    var first = new StringWriter();
    await Check(new[] { "check" }, output: first);
    var second = new StringWriter();
    await Check(new[] { "check" }, output: second);

    Assert.That(first.ToString(), Does.Not.Contain("totals should not be negative (cached)"));
    Assert.That(
      second.ToString(),
      Does.Contain("✓ Orders: totals should not be negative (cached)")
    );
  }

  private IItem<RecordedMetadata> MetadataItem() =>
    ItemFactory.Singleton.Json<RecordedMetadata>(
      "flowthru.metadata",
      Path.Combine(_dir, "metadata.json")
    );

  private async Task MarkInvalid(string itemLabel, string checkLabel)
  {
    var now = DateTimeOffset.UtcNow;
    await RecordedMetadataStore.SaveAsync(
      MetadataItem(),
      new Dictionary<string, InvalidityChange>
      {
        [itemLabel] = new InvalidityChange(
          new InvalidItemMark(
            new Dictionary<string, MarkedFailure>
            {
              [checkLabel.Replace(' ', '-')] = new(
                checkLabel,
                DefinitionHash: "",
                ItemFingerprint: null,
                CheckAt.AfterWrite,
                "1 of 1 rows fail",
                now
              ),
            },
            now
          ),
          now
        ),
      }
    );
  }

  private async Task<bool> IsMarkedInvalid(string itemLabel)
  {
    var load = await RecordedMetadataStore.LoadAsync(MetadataItem());
    Assert.That(load.TryGetMetadata(out var metadata), Is.True, $"refused: {load}");
    return metadata!.InvalidItems.ContainsKey(itemLabel);
  }

  [Test]
  public async Task Check_NeverClearsAnInvalidMark_EvenWhenEveryCheckPasses()
  {
    Write("orders.json", new Order("O1", 5m));
    Write("copy.json", new Order("O1", 5m));
    await MarkInvalid("Copy", "ids should not be blank");
    var output = new StringWriter();

    var exit = await Check(new[] { "check" }, output: output);

    Assert.That(exit, Is.EqualTo(0));
    Assert.That(output.ToString(), Does.Contain("✓ Copy: ids should not be blank"));
    Assert.That(
      output.ToString(),
      Does.Contain("⊘ Copy: marked invalid; readers refuse it until a step rewrites it")
    );
    Assert.That(await IsMarkedInvalid("Copy"), Is.True);
  }

  [Test]
  public async Task Check_MarksAnItemAStepWritesInvalid_WhenOneOfItsChecksFails()
  {
    Write("orders.json", new Order("O1", 5m));
    Write("copy.json", new Order("", 5m));
    var output = new StringWriter();

    var exit = await Check(new[] { "check" }, output: output);

    Assert.That(exit, Is.EqualTo(1));
    Assert.That(output.ToString(), Does.Contain("⊘ Copy: marked invalid"));
    Assert.That(await IsMarkedInvalid("Copy"), Is.True);
  }

  [Test]
  public async Task Check_NeverMarksAnInputNoStepWrites()
  {
    Write("orders.json", new Order("O1", -5m));
    Write("copy.json", new Order("O1", 5m));

    var exit = await Check(new[] { "check" });

    Assert.That(exit, Is.EqualTo(1));
    Assert.That(await IsMarkedInvalid("Orders"), Is.False);
  }

  [Test]
  public async Task Check_ReRunsAPassOlderThanItsTtl()
  {
    Write("orders.json", new Order("O1", 5m));
    Write("copy.json", new Order("O1", 5m));
    var ttl = TimeSpan.FromMilliseconds(50);

    await Check(new[] { "check" }, ttl);
    Thread.Sleep(100);
    _totals = 0;
    await Check(new[] { "check" }, ttl);

    Assert.That(_totals, Is.EqualTo(1));
  }

  [Test]
  public async Task Check_WithItem_ChecksOnlyThatItem()
  {
    Write("orders.json", new Order("O1", 5m));
    Write("copy.json", new Order("O1", 5m));

    var exit = await Check(new[] { "check", "--item", "Copy" });

    Assert.That(exit, Is.EqualTo(0));
    Assert.That(_totals, Is.EqualTo(0));
    Assert.That(_ids, Is.EqualTo(1));
  }

  [Test]
  public async Task Check_ExitsNonZero_WhenAnItemsStoredDataCantBeLoaded()
  {
    Write("copy.json", new Order("O1", 5m));

    var exit = await Check(new[] { "check" });

    Assert.That(exit, Is.EqualTo(1));
  }

  [Test]
  public async Task Check_WithAnUnknownItem_IsAUsageError()
  {
    var exit = await Check(new[] { "check", "--item", "Nope" });

    Assert.That(exit, Is.EqualTo(2));
  }

  [Test]
  public async Task Check_PrintsALoadFailure_AndExitsNonZero()
  {
    Write("orders.json", new Order("O1", 5m));
    var error = new StringWriter();
    Console.SetError(error);

    var exit = await Check(new[] { "check" });

    Assert.That(exit, Is.EqualTo(1));
    Assert.That(error.ToString(), Does.Contain("✗ Copy: couldn't load the stored data"));
  }
}
