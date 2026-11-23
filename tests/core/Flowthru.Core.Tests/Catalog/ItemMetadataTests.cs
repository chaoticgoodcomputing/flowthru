using Flowthru.Data.Catalog;
using Flowthru.Data.Schema;

namespace Flowthru.Core.Tests.Catalog;

/// <summary>
/// Catalog metadata from doc comments and column definitions
/// ([ADR-0016](/src/core/docs/adr/0016-catalog-metadata.md)), observed
/// through <see cref="IItem.Metadata"/> on items a compiled catalog creates.
/// </summary>
[TestFixture]
public class ItemMetadataTests
{
  [Test]
  public void DocumentedCatalogProperty_CarriesDescriptionAndCustomProperties()
  {
    var metadata = new MetadataCatalog().Companies.Metadata;

    Assert.That(metadata.Description, Is.EqualTo("Raw company records."));
    Assert.That(
      metadata.CustomProperties,
      Is.EquivalentTo(
        new Dictionary<string, string>
        {
          ["owner"] = "data-platform",
          ["classification"] = "internal",
        }
      )
    );
  }

  [Test]
  public void DocumentedJsonItemProperty_CarriesItsDescription()
  {
    var metadata = new MetadataCatalog().Shuttles.Metadata;

    Assert.That(metadata.Description, Is.EqualTo("Shuttles from disk."));
    Assert.That(metadata.CustomProperties, Is.Empty);
  }

  [Test]
  public void UndocumentedCatalogProperty_HasNoDescription()
  {
    var metadata = new MetadataCatalog().Undocumented.Metadata;

    Assert.That(metadata.Description, Is.Null);
    Assert.That(metadata.CustomProperties, Is.Empty);
  }

  [Test]
  public void ColumnDefinition_FlowsToEveryFieldOfThatNewType()
  {
    // MetadataCompanySchema declares the definition; MetadataReviewSchema
    // reuses MetadataCompanyId without repeating it.
    Assert.That(
      SchemaFields.Of(typeof(MetadataCompanySchema)),
      Is.EqualTo(
        new[]
        {
          new FieldMetadata("id", "https://ontology.example/CompanyId"),
          new FieldMetadata("Name", null),
        }
      )
    );
    Assert.That(
      SchemaFields.Of(typeof(MetadataReviewSchema)),
      Is.EqualTo(
        new[]
        {
          new FieldMetadata("CompanyId", "https://ontology.example/CompanyId"),
          new FieldMetadata("ParentId", "https://ontology.example/CompanyId"),
        }
      )
    );
  }

  [Test]
  public void ItemMetadata_CarriesTheFieldsOfItsRowType()
  {
    var metadata = new MetadataCatalog().Reviews.Metadata;

    Assert.That(
      metadata.Fields.Select(f => f.Definition),
      Is.EqualTo(
        new[] { "https://ontology.example/CompanyId", "https://ontology.example/CompanyId" }
      )
    );
  }

  [Test]
  public void DocumentedDeclaredProperty_CarriesDescriptionAndCustomProperties()
  {
    var metadata = new MetadataCatalog().Declared.Metadata;

    Assert.That(metadata.Description, Is.EqualTo("Companies declared from an anchor."));
    Assert.That(
      metadata.CustomProperties,
      Is.EquivalentTo(new Dictionary<string, string> { ["owner"] = "data-platform" })
    );
  }

  [Test]
  public void ItemOutsideACatalog_HasNoDescription()
  {
    var metadata = ItemFactory.Singleton.Memory<int>("loose").Metadata;

    Assert.That(metadata.Description, Is.Null);
    Assert.That(metadata.Fields, Is.Empty);
  }
}

public sealed record MetadataCompanyRow(int Id, string Name);

[FlowthruSchema]
public partial record MetadataCompanySchema
{
  [FlowthruColumn(typeof(string), Definition = "https://ontology.example/CompanyId")]
  [SerializedLabel("id")]
  public required MetadataCompanyId Id { get; init; }

  public required string Name { get; init; }
}

[FlowthruSchema]
public partial record MetadataReviewSchema
{
  [FlowthruColumn(typeof(string))]
  public required MetadataCompanyId CompanyId { get; init; }

  [FlowthruColumn(typeof(string))]
  public required MetadataCompanyId ParentId { get; init; }
}

[FlowthruSchema]
public sealed partial record MetadataShuttleRow(int Id);

public partial class MetadataCatalog : CatalogAbstract
{
  /// <summary>Raw company records.</summary>
  /// <owner>data-platform</owner>
  /// <classification>internal</classification>
  public IItem<IEnumerable<MetadataCompanyRow>> Companies =>
    CreateItem(() => ItemFactory.Enumerable.Memory<MetadataCompanyRow>("Companies"));

  /// <summary>Shuttles from disk.</summary>
  [JsonItem("shuttles.json")]
  public partial IItem<IEnumerable<MetadataShuttleRow>> Shuttles { get; }

  public IItem<IEnumerable<MetadataReviewSchema>> Reviews =>
    CreateItem(() => ItemFactory.Enumerable.Memory<MetadataReviewSchema>("Reviews"));

  /// <summary>Companies declared from an anchor.</summary>
  /// <owner>data-platform</owner>
  public IItem<IEnumerable<MetadataCompanyRow>> Declared =>
    Declare(Item.Of<IEnumerable<MetadataCompanyRow>>("Declared"));

  public IItem<int> Undocumented =>
    CreateItem(() => ItemFactory.Singleton.Memory<int>("Undocumented"));
}
