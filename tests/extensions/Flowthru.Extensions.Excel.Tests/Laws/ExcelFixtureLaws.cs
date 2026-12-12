using Flowthru.Data.Catalog;
using Flowthru.Extensions.Excel.Tests.Fixtures;
using Flowthru.Tests.Kits;
using Flowthru.Tests.Kits.Catalog;

namespace Flowthru.Extensions.Excel.Tests.Laws;

/// <summary>Runs <see cref="IFixtureAttributeLaws{TSchema}"/> against <see cref="ExcelFixtureAttribute"/>.</summary>
[LawsSubject(typeof(ExcelFixtureAttribute))]
[TestFixture]
public class ExcelFixtureLaws : IFixtureAttributeLaws<ProductRow>
{
  protected override FixtureAttribute CreateFixture(string path, string sourceFilePath) =>
    new ExcelFixtureAttribute(path, sourceFilePath);

  protected override string ExpectedFormat => "excel";

  protected override string FixtureFileName => "fixture.xlsx";
}
