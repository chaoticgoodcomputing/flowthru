using System.Text.Json;
using Flowthru.Data.Catalog;
using Flowthru.Data.Schema;
using Flowthru.Diagnostics;
using Flowthru.Diagnostics.Json;
using Flowthru.Flow;
using Flowthru.Prelude;
using SysIO = System.IO;

namespace Flowthru.Extensions.Metadata.Json.Tests;

/// <summary>
/// Each publish step Core adds for a <c>.Staged()</c> item records the rung
/// it publishes on (in-place, native, copy) and why, in the DAG manifest and
/// so in the run record that embeds it.
/// </summary>
[TestFixture]
[Category("Metadata.Json")]
public class JsonPublishRungTests
{
  public sealed record Row(string Id) : IStructuredSerializable;

  private string _root = null!;

  [SetUp]
  public void SetUp()
  {
    _root = SysIO.Path.Combine(SysIO.Path.GetTempPath(), $"flowthru-json-rungs-{Guid.NewGuid():N}");
    SysIO.Directory.CreateDirectory(_root);
  }

  [TearDown]
  public void TearDown()
  {
    if (SysIO.Directory.Exists(_root))
      try
      {
        SysIO.Directory.Delete(_root, recursive: true);
      }
      catch
      { /* best effort */
      }
  }

  private sealed class StagedCatalog(string dir) : CatalogAbstract
  {
    public IItem<IEnumerable<Row>> Raw =>
      Declare(Item.Of<IEnumerable<Row>>("Raw").Bind(b => b.Memory()));

    // Derived staging beside a local file publishes in place (a rename).
    public IItem<IEnumerable<Row>> Orders =>
      Declare(
        Item.Of<IEnumerable<Row>>("Orders")
          .Staged()
          .Bind(b => b.Json().AtPath(SysIO.Path.Combine(dir, "orders.json")))
      );

    // Explicit staging in memory publishes by a copy through .NET.
    public IItem<IEnumerable<Row>> Customers =>
      Declare(
        Item.Of<IEnumerable<Row>>("Customers")
          .Staged(b => b.Memory())
          .Bind(b => b.Json().AtPath(SysIO.Path.Combine(dir, "customers.json")))
      );
  }

  private BuiltFlow Flow()
  {
    var c = new StagedCatalog(_root);
    return FlowBuilder.CreateFlow(
      "main",
      p =>
        p.AddStep<IEnumerable<Row>, IEnumerable<Row>, IEnumerable<Row>>(
          "split",
          rows => (rows, rows),
          c.Raw,
          (c.Orders, c.Customers)
        )
    );
  }

  private async Task<JsonElement> EmitDagAsync(FlowMetadataContext ctx)
  {
    var dir = SysIO.Path.Combine(_root, "out");
    var provider = new JsonMetadataProviderBuilder().WithOutputDirectory(dir).Build();
    var result = await ((IMetadataProvider)provider).Emit(ctx).Run();
    Assert.That(result, Is.InstanceOf<EffResult<FlowUnit>.Success>());
    var json = SysIO.File.ReadAllText(SysIO.Directory.GetFiles(dir, "*.json").Single());
    return JsonDocument.Parse(json).RootElement.Clone();
  }

  private static JsonElement Step(JsonElement root, string label) =>
    root.GetProperty("steps")
      .EnumerateArray()
      .Single(s => s.GetProperty("label").GetString() == label);

  [Test]
  public async Task APublishStep_RecordsEachPairsRungAndReason()
  {
    var root = await EmitDagAsync(FlowMetadataContext.Unsliced(Flow()));

    var publishes = Step(root, "Publish_Orders_Customers")
      .GetProperty("publishes")
      .EnumerateArray()
      .ToList();

    Assert.That(publishes, Has.Count.EqualTo(2));
    var orders = publishes.Single(p => p.GetProperty("item").GetString() == "Orders");
    var customers = publishes.Single(p => p.GetProperty("item").GetString() == "Customers");
    Assert.Multiple(() =>
    {
      Assert.That(orders.GetProperty("staging").GetString(), Is.EqualTo("Orders.Staging"));
      Assert.That(orders.GetProperty("rung").GetString(), Is.EqualTo("inPlace"));
      Assert.That(customers.GetProperty("staging").GetString(), Is.EqualTo("Customers.Staging"));
      Assert.That(customers.GetProperty("rung").GetString(), Is.EqualTo("copy"));
      Assert.That(orders.GetProperty("reason").GetString(), Is.Not.Empty);
    });
  }

  [Test]
  public async Task AStepThatPublishesNothing_HasNoPublishes()
  {
    var root = await EmitDagAsync(FlowMetadataContext.Unsliced(Flow()));

    Assert.That(Step(root, "split").TryGetProperty("publishes", out _), Is.False);
  }

  [Test]
  public async Task TheRunRecord_CarriesTheRungsToo()
  {
    var dir = SysIO.Path.Combine(_root, "out");
    var ctx = FlowMetadataContext.Unsliced(Flow());
    var provider = new JsonMetadataProviderBuilder().WithOutputDirectory(dir).Build();
    var runCtx = new FlowRunMetadataContext
    {
      Static = ctx,
      Result = new FlowResult(Array.Empty<StepResult>(), TimeSpan.Zero),
    };

    await ((IPostRunMetadataProvider)provider).Emit(runCtx).Run();

    var json = SysIO.File.ReadAllText(SysIO.Directory.GetFiles(dir, "*.json").Single());
    var dag = JsonDocument.Parse(json).RootElement.GetProperty("dag");
    var rungs = Step(dag, "Publish_Orders_Customers")
      .GetProperty("publishes")
      .EnumerateArray()
      .Select(p => p.GetProperty("rung").GetString());
    Assert.That(rungs, Is.EquivalentTo(new[] { "inPlace", "copy" }));
  }
}
