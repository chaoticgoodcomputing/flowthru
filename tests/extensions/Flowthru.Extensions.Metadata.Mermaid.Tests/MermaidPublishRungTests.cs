using Flowthru.Data.Catalog;
using Flowthru.Data.Schema;
using Flowthru.Diagnostics;
using Flowthru.Diagnostics.Mermaid;
using Flowthru.Diagnostics.Mermaid.Internal;
using Flowthru.Flow;
using Flowthru.Step;
using SysIO = System.IO;

namespace Flowthru.Extensions.Metadata.Mermaid.Tests;

/// <summary>
/// The plan and the run diagram label each publish's edge into its item with
/// the rung it publishes on (in-place, native, copy).
/// </summary>
[TestFixture]
[Category("Metadata.Mermaid")]
public class MermaidPublishRungTests
{
  public sealed record Row(string Id) : IStructuredSerializable;

  private sealed class StagedCatalog(string dir) : CatalogAbstract
  {
    public IItem<IEnumerable<Row>> Raw =>
      Declare(Item.Of<IEnumerable<Row>>("Raw").Bind(b => b.Memory()));

    public IItem<IEnumerable<Row>> Orders =>
      Declare(
        Item.Of<IEnumerable<Row>>("Orders")
          .Staged()
          .Bind(b => b.Json().AtPath(SysIO.Path.Combine(dir, "orders.json")))
      );

    public IItem<IEnumerable<Row>> Customers =>
      Declare(
        Item.Of<IEnumerable<Row>>("Customers")
          .Staged(b => b.Memory())
          .Bind(b => b.Json().AtPath(SysIO.Path.Combine(dir, "customers.json")))
      );
  }

  private static FlowMetadataContext Context()
  {
    var c = new StagedCatalog(SysIO.Path.GetTempPath());
    var flow = FlowBuilder.CreateFlow(
      "main",
      p =>
        p.AddStep<IEnumerable<Row>, IEnumerable<Row>, IEnumerable<Row>>(
          "split",
          rows => (rows, rows),
          c.Raw,
          (c.Orders, c.Customers)
        )
    );
    return FlowMetadataContext.Unsliced(flow);
  }

  private const string Publish = "Publish_Orders_Customers";

  [Test]
  public void ThePlan_LabelsEachPublishEdgeWithItsRung()
  {
    var diagram = MermaidDiagramRenderer.RenderDag(
      Context(),
      showFullDag: true,
      MermaidFlowchartDirection.TopToBottom,
      MermaidDiagramRenderer.Theme.Default
    );

    Assert.That(diagram, Does.Contain($"{Publish} -->|in-place| Orders"));
    Assert.That(diagram, Does.Contain($"{Publish} -->|copy| Customers"));
    // Other edges stay unlabelled.
    Assert.That(diagram, Does.Contain("Raw --> split"));
  }

  [Test]
  public void TheRunDiagram_LabelsThemToo()
  {
    var ctx = Context();
    var run = new FlowRunMetadataContext
    {
      Static = ctx,
      Result = new FlowResult(Array.Empty<StepResult>(), TimeSpan.Zero),
    };

    var diagram = MermaidDiagramRenderer.RenderRun(
      run,
      showFullDag: true,
      MermaidFlowchartDirection.TopToBottom,
      MermaidDiagramRenderer.Theme.Default
    );

    Assert.That(diagram, Does.Contain($"{Publish} -->|in-place| Orders"));
  }

  [Test]
  public void ThePerFlowPlan_LabelsThemToo()
  {
    var diagram = MermaidDiagramRenderer.RenderDagPerFlow(
      Context(),
      showFullDag: true,
      MermaidFlowchartDirection.TopToBottom,
      MermaidDiagramRenderer.Theme.Default,
      headingLevel: 2
    );

    Assert.That(diagram, Does.Contain($"{Publish} -->|in-place| Orders"));
    Assert.That(diagram, Does.Contain($"{Publish} -->|copy| Customers"));
  }
}
