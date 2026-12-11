using Flowthru.Data.Catalog;
using Flowthru.Extensions.Xml.Tests.Fixtures;
using Flowthru.Tests.Kits.Prelude;

namespace Flowthru.Extensions.Xml.Tests.Laws;

/// <summary>Runs <see cref="IAndLaws"/> against <see cref="XmlFormat{T}"/>.</summary>
[TestFixture]
public class XmlFormatAndLaws : IAndLaws
{
  protected override object CreateSubject() =>
    FormatHalf(Item.Of<XmlTestItem>("Manifest").Bind(b => b.Xml().AtPath("manifest.xml")).Binding!);
}
