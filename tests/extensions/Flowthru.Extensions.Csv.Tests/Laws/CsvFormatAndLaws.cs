using Flowthru.Data.Catalog;
using Flowthru.Extensions.Csv.Tests.Fixtures;
using Flowthru.Tests.Kits;
using Flowthru.Tests.Kits.Prelude;

namespace Flowthru.Extensions.Csv.Tests.Laws;

/// <summary>Runs <see cref="IAndLaws"/> against <see cref="CsvFormat{TRow}"/>.</summary>
[LawsSubject(typeof(CsvFormat<>))]
[TestFixture]
public class CsvFormatAndLaws : IAndLaws
{
  protected override object CreateSubject() =>
    FormatHalf(
      Item.Of<IEnumerable<FlatRow>>("Rows")
        .Bind(b => b.Csv().OnLocal(LocalRoot.Data).At("rows.csv"))
        .Binding!
    );
}
