using Flowthru.Data.Catalog;
using Flowthru.Extensions.Xml.Tests.Fixtures;
using Flowthru.Tests.Kits;
using Flowthru.Tests.Kits.Catalog;

namespace Flowthru.Extensions.Xml.Tests.Laws;

/// <summary>
/// Runs <see cref="IBindingLaws{T}"/> against a file binding over
/// <see cref="XmlFormat{T}"/>, pointed at a file that doesn't exist yet.
/// </summary>
[LawsSubject(typeof(XmlFormat<>))]
[TestFixture]
public class XmlBindingLaws : IBindingLaws<XmlTestItem>
{
  protected override IBinding<XmlTestItem> CreateBinding() =>
    Item.Of<XmlTestItem>("Manifest")
      .Bind(b => b.Xml().AtPath(Path.Combine(Scratch, "missing", "manifest.xml")))
      .Binding!;

  protected override IReadOnlyDictionary<string, string> ChangedValues() =>
    new Dictionary<string, string>
    {
      [BindingKeys.Path] = Path.Combine(Scratch, "elsewhere", "manifest.xml"),
    };

  protected override IEnumerable<XmlTestItem> SampleValues() =>
    [new XmlTestItem { Name = "manifest <&>", Count = 3 }];

  protected override void AssertSameValue(XmlTestItem expected, XmlTestItem actual) =>
    Assert.That((actual.Name, actual.Count), Is.EqualTo((expected.Name, expected.Count)));
}
