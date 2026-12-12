using Flowthru.Data.Catalog;
using Flowthru.Data.Storage.Parquet;
using Flowthru.Extensions.Parquet.Tests.Fixtures;
using Flowthru.Tests.Kits;
using Flowthru.Tests.Kits.Catalog;

namespace Flowthru.Extensions.Parquet.Tests.Laws;

/// <summary>
/// Runs <see cref="IBindingLaws{T}"/> against the Parquet format (<see cref="ParquetFormat{TRow}"/>).
/// The description starts with options set, so every option key is in its
/// values and the round trip covers parsing changed ones back.
/// </summary>
[LawsSubject(typeof(ParquetFormat<>))]
[TestFixture]
public class ParquetBindingLaws : IBindingLaws<IEnumerable<FlatRow>>
{
  protected override IBinding<IEnumerable<FlatRow>> CreateBinding() =>
    Item.Of<IEnumerable<FlatRow>>("Rows")
      .Bind(b =>
        b.Parquet()
          .WithOptions(new ParquetItemOptions<FlatRow>())
          .AtPath(Path.Combine(Scratch, "missing", "rows.parquet"))
      )
      .Binding!;

  protected override IReadOnlyDictionary<string, string> ChangedValues() =>
    new Dictionary<string, string>
    {
      [BindingKeys.Path] = Path.Combine(Scratch, "elsewhere", "rows.parquet"),
      ["RowGroupSize"] = "500",
      ["CompressionMethod"] = "Zstd",
      ["UseDictionaryEncoding"] = "false",
      ["DictionaryEncodingThreshold"] = "0.25",
    };

  protected override IEnumerable<IEnumerable<FlatRow>> SampleValues() =>
    [
      [
        new FlatRow
        {
          Id = 1,
          Name = "one",
          Value = 1.5,
        },
        new FlatRow
        {
          Id = 2,
          Name = "two, with a comma",
          Value = -2.25,
        },
      ],
      [],
    ];
}
