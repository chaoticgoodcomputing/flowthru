using Flowthru.Data.Catalog;
using Flowthru.Extensions.Excel.Tests.Fixtures;
using Flowthru.Tests.Kits;
using Flowthru.Tests.Kits.Catalog;

namespace Flowthru.Extensions.Excel.Tests.Laws;

/// <summary>
/// Runs <see cref="IBindingLaws{T}"/> against the Excel format (<see cref="ExcelFormat{TRow}"/>),
/// including its <c>Sheet</c> and list-valued <c>NullValues</c> options.
/// </summary>
[LawsSubject(typeof(ExcelFormat<>))]
[TestFixture]
public class ExcelBindingLaws : IBindingLaws<IEnumerable<NullableProductRow>>
{
  protected override IBinding<IEnumerable<NullableProductRow>> CreateBinding() =>
    Item.Of<IEnumerable<NullableProductRow>>("Products")
      .Bind(b =>
        b.Excel().WithSheet("Products").AtPath(Path.Combine(Scratch, "missing", "products.xlsx"))
      )
      .Binding!;

  protected override IReadOnlyDictionary<string, string> ChangedValues() =>
    new Dictionary<string, string>
    {
      [BindingKeys.Path] = Path.Combine(Scratch, "elsewhere", "products.xlsx"),
      [ExcelFormat<NullableProductRow>.SheetKey] = "Second",
      ["NullValues:0"] = "NA",
      ["NullValues:1"] = "-",
    };
}
