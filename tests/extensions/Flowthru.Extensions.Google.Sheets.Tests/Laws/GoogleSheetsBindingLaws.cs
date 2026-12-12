using Flowthru.Data.Catalog;
using Flowthru.Data.Storage.Sheets;
using Flowthru.Data.Storage.Sheets.Local;
using Flowthru.Tests.Kits;
using Flowthru.Tests.Kits.Catalog;
using Microsoft.Extensions.DependencyInjection;

namespace Flowthru.Extensions.Google.Sheets.Tests.Laws;

/// <summary>
/// Runs <see cref="IBindingLaws{T}"/> against <see cref="GoogleSheetsBinding{TRow}"/>.
/// </summary>
[LawsSubject(typeof(GoogleSheetsBinding<>))]
[TestFixture]
public class GoogleSheetsBindingLaws : IBindingLaws<IEnumerable<GoogleSheetsBindingTests.Widget>>
{
  protected override IBinding<IEnumerable<GoogleSheetsBindingTests.Widget>> CreateBinding() =>
    Item.Of<IEnumerable<GoogleSheetsBindingTests.Widget>>("Widgets")
      .Bind(b => b.Using<ISheetsGateway>().GoogleSheets("ss-laws", "Widgets"))
      .Binding!;

  protected override IReadOnlyDictionary<string, string> ChangedValues() =>
    new Dictionary<string, string> { ["SpreadsheetId"] = "ss-other", ["TableName"] = "Gadgets" };

  /// <summary>A host whose gateway is the offline JSON-file stand-in, beside the scratch directory.</summary>
  protected override BindingContext Context
  {
    get
    {
      var gateway = new JsonFileSheetsGateway(Scratch + "-sheets.json");
      gateway.RegisterSpreadsheet("ss-laws");
      return new BindingContext(
        services: new ServiceCollection()
          .AddSingleton<ISheetsGateway>(gateway)
          .BuildServiceProvider()
      ).ForItem("Widgets");
    }
  }

  [TearDown]
  public void DeleteGatewayFile() => File.Delete(Scratch + "-sheets.json");

  protected override IEnumerable<IEnumerable<GoogleSheetsBindingTests.Widget>> SampleValues() =>
    [
      [
        new GoogleSheetsBindingTests.Widget { Name = "bolt", Quantity = 3 },
        new GoogleSheetsBindingTests.Widget { Name = "nut", Quantity = 0 },
      ],
    ];

  protected override void AssertSameValue(
    IEnumerable<GoogleSheetsBindingTests.Widget> expected,
    IEnumerable<GoogleSheetsBindingTests.Widget> actual
  ) =>
    Assert.That(
      actual.Select(w => (w.Name, w.Quantity)),
      Is.EqualTo(expected.Select(w => (w.Name, w.Quantity)))
    );
}
