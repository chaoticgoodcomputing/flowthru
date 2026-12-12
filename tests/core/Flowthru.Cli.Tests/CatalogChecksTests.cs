using Flowthru.Cli;
using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;
using Flowthru.Flow;
using Flowthru.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace Flowthru.Cli.Tests;

/// <summary>
/// <c>flowthru catalog checks --env &lt;name&gt;</c> prints the resolved
/// checks × timings matrix of the registered flows, and runs nothing.
/// </summary>
[TestFixture]
[NonParallelizable]
public class CatalogChecksTests
{
  public sealed record Order(string Id);

  public sealed class OrdersCatalog : CatalogAbstract
  {
    public IItem<IEnumerable<Order>> Orders =>
      Declare(
        Item.Of<IEnumerable<Order>>("Orders")
          .CheckEach(condition: o => o.Id.Length > 0, label: "ids should not be blank")
      );

    public IItem<IEnumerable<Order>> Copy => Declare(Item.Of<IEnumerable<Order>>("OrdersCopy"));
  }

  [Test]
  public void CatalogChecks_ParsesAsItsOwnCommand_WithAnEnvironment()
  {
    var parsed = ArgumentParser.Parse(new[] { "catalog", "checks", "--env", "Staging" });

    Assert.That(parsed.ListCatalogChecks, Is.True);
    Assert.That(parsed.ListCatalog, Is.False);
    Assert.That(parsed.Environment, Is.EqualTo("Staging"));
  }

  [Test]
  public async Task CatalogChecks_PrintsTheCheckTimingMatrix_AndRunsNothing()
  {
    var output = new StringWriter();
    Console.SetOut(output);
    Console.SetError(new StringWriter());
    var ran = false;

    var exit = await FlowthruCli.RunStandaloneAsync(
      new[] { "catalog", "checks" },
      services =>
        services.AddFlowthru(b =>
        {
          b.RegisterCatalog(_ => new OrdersCatalog());
          b.RegisterFlow<OrdersCatalog>(
            "main",
            c =>
              FlowBuilder.CreateFlow(
                "main",
                p =>
                  p.AddStep<IEnumerable<Order>, IEnumerable<Order>>(
                    "copy",
                    rows =>
                    {
                      ran = true;
                      return rows;
                    },
                    c.Orders,
                    c.Copy
                  )
              )
          );
        })
    );

    Assert.That(exit, Is.EqualTo(0));
    Assert.That(ran, Is.False);
    var text = output.ToString();
    Assert.That(text, Does.Contain("Check timings in environment"));
    Assert.That(text, Does.Contain("Orders (in memory)"));
    Assert.That(text, Does.Contain("ids should not be blank"));
  }

  // ── Observations and resource checks are listed too ──────────────────────

  public sealed class Warehouse;

  public sealed class ObservedCatalog : CatalogAbstract
  {
    public IItem<IEnumerable<Order>> Orders =>
      Declare(
        Item.Of<IEnumerable<Order>>("Orders")
          .Observe(
            metric: rows => rows.Count(),
            label: "order count",
            at: CheckAt.Auto | CheckAt.OnDemand
          )
          .Bind(_ => new WarehouseBinding())
      );

    public IItem<IEnumerable<Order>> Copy => Declare(Item.Of<IEnumerable<Order>>("OrdersCopy"));
  }

  [Test]
  public async Task CatalogChecks_ListsObservations_AndOnDemandResourceChecks()
  {
    var output = new StringWriter();
    Console.SetOut(output);
    Console.SetError(new StringWriter());

    var exit = await FlowthruCli.RunStandaloneAsync(
      new[] { "catalog", "checks" },
      services =>
        services.AddFlowthru(b =>
        {
          b.RegisterCatalog(_ => new ObservedCatalog());
          b.RegisterFlow<ObservedCatalog>(
            "main",
            c =>
              FlowBuilder.CreateFlow(
                "main",
                p =>
                  p.AddStep<IEnumerable<Order>, IEnumerable<Order>>(
                    "copy",
                    rows => rows,
                    c.Orders,
                    c.Copy
                  )
              )
          );
        })
    );

    Assert.That(exit, Is.EqualTo(0));
    var lines = output.ToString().Split('\n');
    Assert.That(lines, Has.Some.Contains("Warehouse (shared resource)"));
    Assert.That(
      lines.Single(l => l.Contains("warehouse should answer")).TrimEnd(),
      Does.EndWith("○  ○  -  -  -  ●"),
      "a resource check pinned to OnDemand shows"
    );
    Assert.That(
      lines.Single(l => l.Contains("order count")).TrimEnd(),
      Does.StartWith("  ◆ order count").And.EndWith("-  ○  -  -  ●  ●"),
      "an observation shows with its resolved timings"
    );
  }

  private sealed record WarehouseBinding : IBinding<IEnumerable<Order>>
  {
    public global::Flowthru.Data.Quality.StructuralChecks<
      IEnumerable<CatalogChecksTests.Order>
    > StructuralChecks =>
      global::Flowthru
        .Data
        .Quality
        .StructuralChecks<IEnumerable<CatalogChecksTests.Order>>
        .Standard;
    public global::Flowthru.Data.Catalog.BindingTraits Traits =>
      global::Flowthru.Data.Catalog.BindingTraits.Default;

    public string Format => "warehouse";

    public IReadOnlyDictionary<string, string> Values { get; } = new Dictionary<string, string>();

    public IReadOnlyList<string> AcceptedKeys => [];

    public IBinding<IEnumerable<Order>> WithValues(IReadOnlyDictionary<string, string> values) =>
      this;

    public IReadOnlyList<Flowthru.Validation.Runtime.ServiceDependency> ServiceDependencies =>
      [Flowthru.Validation.Runtime.ServiceDependency.Of<Warehouse>()];

    public IReadOnlyList<Flowthru.Data.Quality.ResourceCheck> ResourceChecks =>
      Flowthru
        .Data.Quality.Resource.Of(Flowthru.Validation.Runtime.ServiceDependency.Of<Warehouse>())
        .Using<Warehouse>()
        .Check(
          condition: (_, _) => Task.FromResult(true),
          label: "warehouse should answer",
          at: Flowthru.Data.Quality.CheckAt.OnDemand
        );

    public Flowthru.Data.Storage.IStorageAdapter<IEnumerable<Order>> CreateAdapter(
      BindingContext context
    ) => new Flowthru.Data.Storage.MemoryStorageAdapter<IEnumerable<Order>>();
  }
}
