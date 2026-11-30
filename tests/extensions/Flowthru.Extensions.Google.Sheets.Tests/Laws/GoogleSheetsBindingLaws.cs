using Flowthru.Data.Catalog;
using Flowthru.Data.Storage.Sheets;
using Flowthru.Tests.Kits.Catalog;

namespace Flowthru.Extensions.Google.Sheets.Tests.Laws;

/// <summary>
/// Runs <see cref="IBindingLaws{T}"/> against <see cref="GoogleSheetsBinding{TRow}"/>.
/// </summary>
[TestFixture]
public class GoogleSheetsBindingLaws : IBindingLaws<IEnumerable<GoogleSheetsBindingTests.Widget>>
{
  protected override IBinding<IEnumerable<GoogleSheetsBindingTests.Widget>> CreateBinding() =>
    Item.Of<IEnumerable<GoogleSheetsBindingTests.Widget>>("Widgets")
      .Bind(b => b.Using<ISheetsGateway>().GoogleSheets("ss-laws", "Widgets"))
      .Binding!;

  protected override IReadOnlyDictionary<string, string> ChangedValues() =>
    new Dictionary<string, string> { ["SpreadsheetId"] = "ss-other", ["TableName"] = "Gadgets" };
}
