using Flowthru.Data.Catalog;
using Flowthru.Extensions.Xml.Tests.Fixtures;
using Flowthru.Tests.Kits;
using Flowthru.Tests.Kits.Catalog;

namespace Flowthru.Extensions.Xml.Tests.Laws;

/// <summary>Runs <see cref="IFixtureAttributeLaws{TSchema}"/> against <see cref="XmlFixtureAttribute"/>.</summary>
[LawsSubject(typeof(XmlFixtureAttribute))]
[TestFixture]
public class XmlFixtureLaws : IFixtureAttributeLaws<XmlTestItem>
{
  protected override FixtureAttribute CreateFixture(string path, string sourceFilePath) =>
    new XmlFixtureAttribute(path, sourceFilePath);

  protected override string ExpectedFormat => "xml";

  protected override string FixtureFileName => "fixture.xml";
}
