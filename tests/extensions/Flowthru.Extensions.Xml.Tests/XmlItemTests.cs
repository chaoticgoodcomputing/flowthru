using Flowthru.Data.Catalog;
using Flowthru.Data.Storage;
using Flowthru.Extensions.Xml.Tests.Fixtures;
using Flowthru.Prelude;
using Flowthru.Tests.Kits.Catalog;
using SysIO = System.IO;

namespace Flowthru.Extensions.Xml.Tests;

/// <summary>
/// Items bound with <c>b.Xml()</c> and <c>b.Directory(f =&gt; f.Xml())</c>
/// round-trip through the adapter.
/// </summary>
[TestFixture]
[Category("Xml")]
public class XmlItemTests
{
  private string _root = null!;

  [SetUp]
  public void SetUp()
  {
    _root = SysIO.Path.Combine(SysIO.Path.GetTempPath(), $"flowthru-xml-ife-{Guid.NewGuid():N}");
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

  // ── b.Xml() ────────────────────────────────────────────────

  [Test]
  public async Task SingletonXml_RoundTripsThroughAdapter()
  {
    var path = SysIO.Path.Combine(_root, "doc.xml");
    var item = TestItems.Bind(Item.Of<XmlTestItem>("doc").Bind(b => b.Xml().AtPath(path)));

    var input = new XmlTestItem { Name = "Hello", Count = 7 };
    await item.Save(input).Run();
    var result = await item.Load().Run();

    var loaded = ((EffResult<XmlTestItem>.Success)result).Value;
    Assert.That(loaded.Name, Is.EqualTo("Hello"));
    Assert.That(loaded.Count, Is.EqualTo(7));
  }

  [Test]
  public void SingletonXml_AssignsLabel()
  {
    var item = TestItems.Bind(
      Item.Of<XmlTestItem>("configured-label")
        .Bind(b => b.Xml().AtPath(SysIO.Path.Combine(_root, "x.xml")))
    );
    Assert.That(item.Label, Is.EqualTo("configured-label"));
  }

  // ── b.Directory(f => f.Xml()) ────────────────────────────────────────────────

  [Test]
  public async Task DirectoryXml_RoundTripsThroughAdapter()
  {
    var item = TestItems.Bind(
      Item.Of<DirectoryOf<XmlTestItem>>("docs").Bind(b => b.Directory(f => f.Xml()).AtPath(_root))
    );

    var input = new DirectoryOf<XmlTestItem>(
      new Dictionary<string, XmlTestItem>
      {
        ["a.xml"] = new XmlTestItem { Name = "Alpha", Count = 1 },
        ["b.xml"] = new XmlTestItem { Name = "Beta", Count = 2 },
      }
    );

    await item.Save(input).Run();
    var loadResult = await item.Load().Run();
    var loaded = ((EffResult<DirectoryOf<XmlTestItem>>.Success)loadResult).Value;

    Assert.That(loaded.Count, Is.EqualTo(2));
    var byBase = loaded.ToDictionary(kvp => SysIO.Path.GetFileName(kvp.Key), kvp => kvp.Value.Name);
    Assert.That(byBase["a.xml"], Is.EqualTo("Alpha"));
    Assert.That(byBase["b.xml"], Is.EqualTo("Beta"));
  }

  [Test]
  public async Task DirectoryXml_RespectsCustomFilePattern()
  {
    var item = TestItems.Bind(
      Item.Of<DirectoryOf<XmlTestItem>>("docs")
        .Bind(b => b.Directory(f => f.Xml()).AtPath(_root).WithFilePattern("*.config.xml"))
    );

    var input = new DirectoryOf<XmlTestItem>(
      new Dictionary<string, XmlTestItem>
      {
        ["alpha.config.xml"] = new XmlTestItem { Name = "Alpha", Count = 1 },
      }
    );
    await item.Save(input).Run();

    // A non-matching pre-existing file should NOT be deleted.
    SysIO.File.WriteAllText(SysIO.Path.Combine(_root, "other.xml"), "kept");

    await item.Save(input).Run();

    Assert.That(
      SysIO.File.Exists(SysIO.Path.Combine(_root, "other.xml")),
      Is.True,
      "Non-matching files should survive the Save's hard-delete pass."
    );
  }
}
