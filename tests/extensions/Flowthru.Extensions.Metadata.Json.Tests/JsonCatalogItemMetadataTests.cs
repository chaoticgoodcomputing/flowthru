using System.Text.Json;
using Flowthru.Data.Catalog;
using Flowthru.Data.Schema;
using Flowthru.Diagnostics;
using Flowthru.Diagnostics.Json;
using Flowthru.Flow;
using SysIO = System.IO;

namespace Flowthru.Extensions.Metadata.Json.Tests;

/// <summary>
/// Golden test for catalog metadata in the pre-run JSON
/// ([ADR-0016](/src/core/docs/adr/0016-catalog-metadata.md)): each catalog
/// item carries its doc-comment description, its custom doc elements as
/// custom properties, and its fields' authoritative definitions.
/// </summary>
[TestFixture]
[Category("Metadata.Json")]
public class JsonCatalogItemMetadataTests
{
  private string _root = null!;

  [SetUp]
  public void SetUp()
  {
    _root = SysIO.Path.Combine(
      SysIO.Path.GetTempPath(),
      $"flowthru-json-item-meta-{Guid.NewGuid():N}"
    );
    SysIO.Directory.CreateDirectory(_root);
  }

  [TearDown]
  public void TearDown()
  {
    if (SysIO.Directory.Exists(_root))
    {
      try
      {
        SysIO.Directory.Delete(_root, recursive: true);
      }
      catch
      { /* best effort */
      }
    }
  }

  [Test]
  public async Task CatalogItems_CarryDescriptionsCustomPropertiesAndDefinitions()
  {
    var catalog = new GoldenCatalog();
    var flow = FlowBuilder.CreateFlow(
      "golden",
      b =>
      {
        b.AddStep<IEnumerable<GoldenCompany>, int>(
          "count",
          companies => companies.Count(),
          catalog.Companies,
          catalog.CompanyCount
        );
      }
    );
    var provider = new JsonMetadataProviderBuilder()
      .WithOutputDirectory(_root)
      .WithFilenameTemplate("dag")
      .Build();

    await ((IMetadataProvider)provider).Emit(FlowMetadataContext.Unsliced(flow)).Run();

    using var document = JsonDocument.Parse(
      SysIO.File.ReadAllText(SysIO.Path.Combine(_root, "dag.json"))
    );
    var catalogItems = document.RootElement.GetProperty("catalogItems").GetRawText();
    Assert.That(
      Normalize(catalogItems),
      Is.EqualTo(
        Normalize(
          """
          [
            {
              "label": "Companies",
              "description": "Raw company records.",
              "customProperties": {
                "owner": "data-platform"
              },
              "fields": [
                {
                  "name": "id",
                  "definition": "https://ontology.example/CompanyId"
                },
                {
                  "name": "Name"
                }
              ]
            },
            {
              "label": "CompanyCount"
            }
          ]
          """
        )
      )
    );
  }

  private static string Normalize(string json) =>
    JsonSerializer.Serialize(JsonDocument.Parse(json).RootElement);
}

[FlowthruSchema]
public partial record GoldenCompany
{
  [FlowthruColumn(typeof(string), Definition = "https://ontology.example/CompanyId")]
  [SerializedLabel("id")]
  public required GoldenCompanyId Id { get; init; }

  public required string Name { get; init; }
}

public class GoldenCatalog : CatalogAbstract
{
  /// <summary>Raw company records.</summary>
  /// <owner>data-platform</owner>
  public IItem<IEnumerable<GoldenCompany>> Companies =>
    CreateItem(() => ItemFactory.Enumerable.Memory<GoldenCompany>("Companies"));

  public IItem<int> CompanyCount =>
    CreateItem(() => ItemFactory.Singleton.Memory<int>("CompanyCount"));
}
