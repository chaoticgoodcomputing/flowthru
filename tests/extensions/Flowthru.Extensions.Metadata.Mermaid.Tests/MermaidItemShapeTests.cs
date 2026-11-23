using Flowthru.Data.Catalog;
using Flowthru.Diagnostics.Mermaid.Internal;
using Flowthru.Prelude;
using Flowthru.Data.Storage;

namespace Flowthru.Extensions.Metadata.Mermaid.Tests;

/// <summary>
/// Item node shapes: configuration items are hexagons, data items cylinders.
/// </summary>
[TestFixture]
[Category("Metadata.Mermaid")]
public class MermaidItemShapeTests
{
  [Test]
  public void ItemNodeSyntax_AConfigurationBoundItem_RendersAsAHexagon()
  {
    var item = new KindedItem("Options", storageKind: "configuration");

    var syntax = MermaidDiagramRenderer.ItemNodeSyntax("Options", item);

    Assert.That(syntax, Is.EqualTo("Options{{\"Options\"}}"));
  }

  [Test]
  public void ItemNodeSyntax_AnItemWithNoStorageKind_RendersAsACylinder()
  {
    var item = new KindedItem("Rows", storageKind: null);

    var syntax = MermaidDiagramRenderer.ItemNodeSyntax("Rows", item);

    Assert.That(syntax, Does.Contain("[("));
  }

  private sealed class KindedItem(string label, string? storageKind) : IItem<int>
  {
    public string Label { get; } = label;

    public string? StorageKind { get; } = storageKind;

    public NodeTraits Traits { get; } = new();

    public FlowIO<ValidationResult> Validate() => FlowIO.Pure(ValidationResult.Success());

    public FlowIO<int> Load() => FlowIO.Pure(0);

    public FlowIO<FlowUnit> Save(int data) => FlowIO.Pure(FlowUnit.Default);

    public FlowIO<bool> Exists() => FlowIO.Pure(true);

    public FlowIO<ValidationResult> InspectShallow(int sampleSize = 100) =>
      FlowIO.Pure(ValidationResult.Success());

    public FlowIO<ValidationResult> InspectDeep() => FlowIO.Pure(ValidationResult.Success());

    public FlowIO<ValidationResult> InspectTarget() => FlowIO.Pure(ValidationResult.Success());
  }
}
