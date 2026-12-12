using Flowthru.Data.Catalog;
using Flowthru.Extensions.Parquet.Tests.Fixtures;
using Flowthru.Tests.Kits;
using Flowthru.Tests.Kits.Prelude;

namespace Flowthru.Extensions.Parquet.Tests.Laws;

/// <summary>Runs <see cref="IAndLaws"/> against <see cref="ParquetFormat{TRow}"/>.</summary>
[LawsSubject(typeof(ParquetFormat<>))]
[TestFixture]
public class ParquetFormatAndLaws : IAndLaws
{
  protected override object CreateSubject() =>
    FormatHalf(
      Item.Of<IEnumerable<FlatRow>>("Rows")
        .Bind(b => b.Parquet().OnLocal(LocalRoot.Data).At("rows.parquet"))
        .Binding!
    );
}
