using Flowthru.Data.Catalog;
using Flowthru.Data.Storage;
using Flowthru.Extensions.Xml.Tests.Fixtures;
using Flowthru.Prelude;
using Microsoft.Extensions.Configuration;

namespace Flowthru.Extensions.Xml.Tests;

/// <summary>
/// <c>.Bind(b =&gt; b.Xml().AtPath(…))</c> yields an inspectable XML
/// binding description (one document per file).
/// </summary>
[TestFixture]
[Category("Xml")]
public class XmlBindingTests
{
  private string _root = null!;

  [SetUp]
  public void SetUp()
  {
    _root = Path.Combine(Path.GetTempPath(), $"flowthru-xml-binding-{Guid.NewGuid():N}");
    Directory.CreateDirectory(_root);
  }

  [TearDown]
  public void TearDown()
  {
    if (Directory.Exists(_root))
      Directory.Delete(_root, recursive: true);
  }

  [Test]
  public void Description_ExposesFormatAndPath()
  {
    var binding = Item.Of<XmlTestItem>("Manifest")
      .Bind(b => b.Xml().OnLocal(LocalRoot.Data).At("manifest.xml"))
      .Binding!;

    Assert.That(
      binding,
      Is.TypeOf<FileBinding<XmlTestItem, XmlFormat<XmlTestItem>, LocalMedium>>()
    );
    Assert.That(binding.Format, Is.EqualTo("xml"));
    Assert.That(binding.Values[BindingKeys.Path], Is.EqualTo("manifest.xml"));
  }

  [Test]
  public void Format_DeclaresAnOpaqueEncoding()
  {
    var binding =
      (FileBinding<XmlTestItem, XmlFormat<XmlTestItem>, LocalMedium>)
        Item.Of<XmlTestItem>("Manifest")
          .Bind(b => b.Xml().OnLocal(LocalRoot.Data).At("manifest.xml"))
          .Binding!;

    Assert.That(binding.FormatPart.ByteEncoding, Is.EqualTo(new ByteEncoding.Opaque("xml")));
  }

  [Test]
  public void RoundTripsThroughBind_AtTheConfiguredPath()
  {
    var configuration = new ConfigurationBuilder()
      .AddInMemoryCollection(
        new Dictionary<string, string?> { ["Flowthru:Catalog:Manifest:Path"] = "other.xml" }
      )
      .Build();
    var context = new BindingContext(configuration: configuration).WithRoot(LocalRoot.Data, _root);
    var binding = Item.Of<XmlTestItem>("Manifest")
      .Bind(b => b.Xml().OnLocal(LocalRoot.Data).At("manifest.xml"))
      .Binding!;
    var adapter = context.Resolve("Manifest", binding).CreateAdapter(context);

    adapter.Save(new XmlTestItem { Name = "widget", Count = 3 }).Run().GetAwaiter().GetResult();
    var loaded = adapter.Load().Run().GetAwaiter().GetResult();

    Assert.That(File.Exists(Path.Combine(_root, "other.xml")));
    var item = ((EffResult<XmlTestItem>.Success)loaded).Value;
    Assert.That(item.Name, Is.EqualTo("widget"));
    Assert.That(item.Count, Is.EqualTo(3));
  }

  [Test]
  public void AUriInAtPath_IsRejectedWhenTheAdapterIsBuilt()
  {
    var binding = Item.Of<XmlTestItem>("Manifest")
      .Bind(b => b.Xml().AtPath("https://example.com/manifest.xml"))
      .Binding!;

    Assert.That(
      () => binding.CreateAdapter(BindingContext.Empty),
      Throws.InvalidOperationException.With.Message.Contain(".OnHttp(")
    );
  }

  [Test]
  public void TheFormat_NeitherStreamsNorStages()
  {
    var binding = Item.Of<XmlTestItem>("Manifest")
      .Bind(b => b.Xml().OnLocal(LocalRoot.Data).At("m.xml"))
      .Binding!;

    Assert.That(
      typeof(IStagedWriteBinding<XmlTestItem>).IsAssignableFrom(typeof(XmlFormat<XmlTestItem>)),
      Is.False
    );
    Assert.That(binding.Traits.LossyRoundTrip, Is.True);
  }

  [Test]
  public void DirectoryOfXml_UsesTheXmlPattern()
  {
    var binding = Item.Of<DirectoryOf<XmlTestItem>>("Docs")
      .Bind(b => b.Directory(f => f.Xml()).OnLocal(LocalRoot.Data).At("docs"))
      .Binding!;

    Assert.That(binding.Values["FilePattern"], Is.EqualTo("*.xml"));
  }

  [Test]
  public void TheXmlFormat_CanBeWritten() =>
    Assert.That(typeof(IWritableFormat).IsAssignableFrom(typeof(XmlFormat<XmlTestItem>)), Is.True);
}
