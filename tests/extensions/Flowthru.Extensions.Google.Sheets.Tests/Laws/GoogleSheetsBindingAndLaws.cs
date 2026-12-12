using Flowthru.Data.Catalog;
using Flowthru.Data.Storage.Sheets;
using Flowthru.Tests.Kits;
using Flowthru.Tests.Kits.Prelude;

namespace Flowthru.Extensions.Google.Sheets.Tests.Laws;

/// <summary>Runs <see cref="IAndLaws"/> against <see cref="GoogleSheetsBinding{TRow}"/>.</summary>
[LawsSubject(typeof(GoogleSheetsBinding<>))]
[TestFixture]
public class GoogleSheetsBindingAndLaws : IAndLaws
{
  protected override object CreateSubject() =>
    Item.Of<IEnumerable<GoogleSheetsBindingTests.Widget>>("Widgets")
      .Bind(b => b.Using<ISheetsGateway>().GoogleSheets("ss-laws", "Widgets"))
      .Binding!;
}
