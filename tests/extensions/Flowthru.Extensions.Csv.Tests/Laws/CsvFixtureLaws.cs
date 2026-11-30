using Flowthru.Data.Catalog;
using Flowthru.Extensions.Csv.Tests.Fixtures;
using Flowthru.Tests.Kits.Catalog;

namespace Flowthru.Extensions.Csv.Tests.Laws;

/// <summary>Runs <see cref="IFixtureAttributeLaws{TSchema}"/> against <see cref="CsvFixtureAttribute"/>.</summary>
[TestFixture]
public class CsvFixtureLaws : IFixtureAttributeLaws<FlatRow>
{
  protected override FixtureAttribute CreateFixture(string path, string sourceFilePath) =>
    new CsvFixtureAttribute(path, sourceFilePath);

  protected override string ExpectedFormat => "csv";

  protected override string FixtureFileName => "fixture.csv";
}
