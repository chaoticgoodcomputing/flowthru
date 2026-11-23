using Flowthru.Cli;
using Flowthru.Data.Catalog;
using Flowthru.Flow;
using Flowthru.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace Flowthru.Cli.Tests;

/// <summary>
/// ADR 0013: <c>flowthru catalog list --env &lt;name&gt;</c> prints the resolved
/// checks × timings matrix of the registered flows, and runs nothing.
/// </summary>
[TestFixture]
[NonParallelizable]
public class CatalogListTests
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
  public void CatalogList_ParsesAsItsOwnCommand_WithAnEnvironment()
  {
    var parsed = ArgumentParser.Parse(new[] { "catalog", "list", "--env", "Staging" });

    Assert.That(parsed.ListCatalog, Is.True);
    Assert.That(parsed.Environment, Is.EqualTo("Staging"));
  }

  [Test]
  public async Task CatalogList_PrintsTheCheckTimingMatrix_AndRunsNothing()
  {
    var output = new StringWriter();
    Console.SetOut(output);
    Console.SetError(new StringWriter());
    var ran = false;

    var exit = await FlowthruCli.RunStandaloneAsync(
      new[] { "catalog", "list", "--env", "Staging" },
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
    Assert.That(text, Does.Contain("Staging"));
    Assert.That(text, Does.Contain("Orders (in memory)"));
    Assert.That(text, Does.Contain("ids should not be blank"));
  }
}
