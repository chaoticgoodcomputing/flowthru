using Flowthru.Data.Catalog;
using Flowthru.Tests.Kits.Catalog;

namespace Flowthru.Core.Tests.Catalog;

/// <summary>Runs <see cref="IFixtureAttributeLaws{TSchema}"/> against <see cref="JsonFixtureAttribute"/>.</summary>
[TestFixture]
public class JsonFixtureLaws : IFixtureAttributeLaws<JsonExtArrayRow>
{
  protected override FixtureAttribute CreateFixture(string path, string sourceFilePath) =>
    new JsonFixtureAttribute(path, sourceFilePath);

  protected override string ExpectedFormat => "json";

  protected override string FixtureFileName => "fixture.json";
}
