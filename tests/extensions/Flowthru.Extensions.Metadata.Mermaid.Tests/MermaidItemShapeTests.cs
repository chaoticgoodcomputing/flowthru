using Flowthru.Data.Catalog;
using Flowthru.Diagnostics.Mermaid.Internal;
using Flowthru.Tests.Kits.Catalog;
using Microsoft.Extensions.Configuration;

namespace Flowthru.Extensions.Metadata.Mermaid.Tests;

/// <summary>
/// Item node shapes: configuration items are hexagons, data items cylinders.
/// </summary>
[TestFixture]
[Category("Metadata.Mermaid")]
public class MermaidItemShapeTests
{
  public sealed class Options
  {
    public int Size { get; init; }
  }

  [Test]
  public void ItemNodeSyntax_AConfigurationBoundItem_RendersAsAHexagon()
  {
    var configuration = new ConfigurationBuilder()
      .AddInMemoryCollection(new Dictionary<string, string?> { ["Options:Size"] = "3" })
      .Build();
    var item = TestItems.Bind(
      Item.Of<Options>("Options").Bind(b => b.FromConfiguration().AtSection("Options")),
      new BindingContext(configuration)
    );

    var syntax = MermaidDiagramRenderer.ItemNodeSyntax("Options", item);

    Assert.That(syntax, Is.EqualTo("Options{{\"Options\"}}"));
  }

  [Test]
  public void ItemNodeSyntax_AnItemWithNoStorageKind_RendersAsACylinder()
  {
    var item = TestItems.Memory<int>("Rows");

    var syntax = MermaidDiagramRenderer.ItemNodeSyntax("Rows", item);

    Assert.That(syntax, Does.Contain("[("));
  }
}
