using System.Collections.Immutable;
using System.Xml.Serialization;
using Flowthru.Data.Schema;
using Flowthru.Data.Storage.Xml;
using Flowthru.Prelude;

namespace Flowthru.Extensions.Xml.Tests;

[FlowthruSchema]
public partial record XmlChild
{
  public string Label { get; init; } = "";
  public int Score { get; init; }
}

/// <summary>An item schema with the read-only collection shapes FT1005 steers to.</summary>
[FlowthruSchema]
[XmlRoot("Collections")]
public partial record XmlCollectionsItem
{
  public required string Name { get; init; }
  public IReadOnlyList<int> Tags { get; init; } = [];
  public ImmutableArray<double> Weights { get; init; } = [];
  public IReadOnlyList<XmlChild> Children { get; init; } = [];

  [XmlArray("labels")]
  public IReadOnlyCollection<string> Labels { get; init; } = [];
}

/// <summary>
/// <see cref="SingletonXmlAdapter{T}"/> round-trips the read-only
/// collections that <see cref="XmlSerializer"/> can't hold on its own:
/// interface-typed collections (rejected when the serializer is built) and
/// <see cref="ImmutableArray{T}"/> (fails on read).
/// </summary>
[TestFixture]
[Category("Xml")]
public class SingletonXmlReadOnlyCollectionTests
{
  private string _tempDir = null!;
  private string _filePath = null!;

  [SetUp]
  public void SetUp()
  {
    _tempDir = Path.Combine(Path.GetTempPath(), $"flowthru_xml_rocoll_{Guid.NewGuid():N}");
    Directory.CreateDirectory(_tempDir);
    _filePath = Path.Combine(_tempDir, "item.xml");
  }

  [TearDown]
  public void TearDown()
  {
    if (Directory.Exists(_tempDir))
      Directory.Delete(_tempDir, recursive: true);
  }

  private async Task<XmlCollectionsItem> RoundTrip(XmlCollectionsItem item)
  {
    var adapter = new SingletonXmlAdapter<XmlCollectionsItem>(_filePath);
    var save = await adapter.Save(item).Run();
    Assert.That(save, Is.InstanceOf<EffResult<FlowUnit>.Success>(), save.ToString());
    var load = await adapter.Load().Run();
    Assert.That(load, Is.InstanceOf<EffResult<XmlCollectionsItem>.Success>(), load.ToString());
    return ((EffResult<XmlCollectionsItem>.Success)load).Value;
  }

  [Test]
  public async Task EveryShape_RoundTrips()
  {
    var loaded = await RoundTrip(
      new XmlCollectionsItem
      {
        Name = "a",
        Tags = [3, 1, 2],
        Weights = [0.5, 1.5],
        Children =
        [
          new XmlChild { Label = "x", Score = 1 },
          new XmlChild { Label = "y", Score = 2 },
        ],
        Labels = ["p", "q"],
      }
    );

    Assert.That(loaded.Name, Is.EqualTo("a"));
    Assert.That(loaded.Tags, Is.EqualTo(new[] { 3, 1, 2 }));
    Assert.That(loaded.Weights, Is.EqualTo(new[] { 0.5, 1.5 }));
    Assert.That(
      loaded.Children,
      Is.EqualTo(
        new[]
        {
          new XmlChild { Label = "x", Score = 1 },
          new XmlChild { Label = "y", Score = 2 },
        }
      )
    );
    Assert.That(loaded.Labels, Is.EqualTo(new[] { "p", "q" }));
  }

  [Test]
  public async Task EmptyCollections_RoundTripEmpty()
  {
    var loaded = await RoundTrip(new XmlCollectionsItem { Name = "a" });

    Assert.That(loaded.Tags, Is.Empty);
    Assert.That(loaded.Weights.IsDefault, Is.False);
    Assert.That(loaded.Weights, Is.Empty);
    Assert.That(loaded.Children, Is.Empty);
  }

  [Test]
  public async Task DefaultImmutableArray_RoundTripsAsDefault()
  {
    var loaded = await RoundTrip(new XmlCollectionsItem { Name = "a", Weights = default });

    Assert.That(loaded.Weights.IsDefault, Is.True);
  }

  [Test]
  public async Task Collections_UseTheNativeArrayLayout()
  {
    await new SingletonXmlAdapter<XmlCollectionsItem>(_filePath)
      .Save(
        new XmlCollectionsItem
        {
          Name = "a",
          Tags = [7],
          Labels = ["p"],
        }
      )
      .Run();

    var xml = await File.ReadAllTextAsync(_filePath);
    Assert.That(xml, Does.Contain("<Tags>"));
    Assert.That(xml, Does.Contain("<int>7</int>"));
    Assert.That(xml, Does.Contain("<labels>"));
  }
}
