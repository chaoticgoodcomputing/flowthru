using Flowthru.Data.Catalog;
using Flowthru.Extensions.Xml.Tests.Fixtures;
using Flowthru.Tests.Kits;
using Flowthru.Tests.Kits.Prelude;

namespace Flowthru.Extensions.Xml.Tests.Laws;

/// <summary>Runs <see cref="IAndLaws"/> against <see cref="XmlFormat{T}"/>.</summary>
[LawsSubject(typeof(XmlFormat<>))]
[TestFixture]
public class XmlFormatAndLaws : IAndLaws
{
  protected override object CreateSubject() =>
    FormatHalf(
      Item.Of<XmlTestItem>("Manifest")
        .Bind(b => b.Xml().OnLocal(LocalRoot.Data).At("manifest.xml"))
        .Binding!
    );
}
