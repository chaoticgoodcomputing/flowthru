using Flowthru.Data.Catalog;
using Flowthru.Extensions.Excel.Tests.Fixtures;
using Flowthru.Tests.Kits;
using Flowthru.Tests.Kits.Prelude;

namespace Flowthru.Extensions.Excel.Tests.Laws;

/// <summary>Runs <see cref="IAndLaws"/> against <see cref="ExcelFormat{TRow}"/>.</summary>
[LawsSubject(typeof(ExcelFormat<>))]
[TestFixture]
public class ExcelFormatAndLaws : IAndLaws
{
  protected override object CreateSubject() =>
    FormatHalf(
      Item.Of<IEnumerable<NullableProductRow>>("Products")
        .Bind(b => b.Excel().OnLocal(LocalRoot.Data).At("products.xlsx"))
        .Binding!
    );
}
