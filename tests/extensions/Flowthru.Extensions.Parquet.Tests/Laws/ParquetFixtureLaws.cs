using Flowthru.Data.Catalog;
using Flowthru.Extensions.Parquet.Tests.Fixtures;
using Flowthru.Tests.Kits.Catalog;

namespace Flowthru.Extensions.Parquet.Tests.Laws;

/// <summary>Runs <see cref="IFixtureAttributeLaws{TSchema}"/> against <see cref="ParquetFixtureAttribute"/>.</summary>
[TestFixture]
public class ParquetFixtureLaws : IFixtureAttributeLaws<FlatRow>
{
  protected override FixtureAttribute CreateFixture(string path, string sourceFilePath) =>
    new ParquetFixtureAttribute(path, sourceFilePath);

  protected override string ExpectedFormat => "parquet";

  protected override string FixtureFileName => "fixture.parquet";
}
