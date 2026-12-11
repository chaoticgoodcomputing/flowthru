using Flowthru.Data.Catalog;
using Flowthru.Data.Schema;
using Flowthru.Data.Storage.Sheets;
using Flowthru.Data.Storage.Sheets.InMemory;
using Flowthru.Hosting;
using Flowthru.Prelude;
using Flowthru.Validation.Runtime;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Flowthru.Extensions.Google.Sheets.Tests;

/// <summary>
/// <c>.Bind(b =&gt; b.Using&lt;ISheetsGateway&gt;().GoogleSheets(id, table))</c>
/// describes a Sheets table item; the gateway registered with
/// <c>AddGoogleSheets(…)</c> is resolved only when the item binds. Driven
/// against the offline <see cref="InMemorySheetsGateway"/>.
/// </summary>
[TestFixture]
public sealed class GoogleSheetsBindingTests
{
  private const string SpreadsheetId = "ss-binding";

  public sealed class Widget : IFlatSchema
  {
    public string Name { get; set; } = string.Empty;
    public int Quantity { get; set; }
  }

  public sealed class SheetsCatalog : CatalogAbstract
  {
    public IItem<IEnumerable<Widget>> Widgets =>
      Declare(
        Item.Of<IEnumerable<Widget>>("Widgets")
          .Bind(b => b.Using<ISheetsGateway>().GoogleSheets(SpreadsheetId, "Widgets"))
      );
  }

  private static async Task<A> Expect<A>(FlowIO<A> io)
  {
    var result = await io.Run();
    if (result is EffResult<A>.Failure failure)
      Assert.Fail($"Expected success, got failure: {failure.Error.Message}");
    return ((EffResult<A>.Success)result).Value;
  }

  private static IBinding<IEnumerable<Widget>> Describe() =>
    Item.Of<IEnumerable<Widget>>("Widgets")
      .Bind(b => b.Using<ISheetsGateway>().GoogleSheets(SpreadsheetId, "Widgets"))
      .Binding!;

  [Test]
  public void Description_NamesTheTableAndTheGateway_WithoutResolvingIt()
  {
    var binding = Describe();

    Assert.That(binding.Format, Is.EqualTo("google-sheets"));
    Assert.That(binding.Values["SpreadsheetId"], Is.EqualTo(SpreadsheetId));
    Assert.That(binding.Values["TableName"], Is.EqualTo("Widgets"));
    Assert.That(
      binding.ServiceDependencies,
      Is.EqualTo(new[] { ServiceDependency.Of<ISheetsGateway>() })
    );
  }

  [Test]
  public void ATable_IsWritable_ButNeitherStagesNorStreams()
  {
    var binding = typeof(GoogleSheetsBinding<Widget>);

    Assert.That(typeof(IWritableMedium).IsAssignableFrom(binding));
    Assert.That(typeof(IStagingMedium).IsAssignableFrom(binding), Is.False);
    Assert.That(
      typeof(IStagedWriteBinding<IEnumerable<Widget>>).IsAssignableFrom(binding),
      Is.False
    );
    Assert.That(typeof(IStreamableBinding<Widget>).IsAssignableFrom(binding), Is.False);
  }

  [Test]
  public async Task Bind_RoundTripsThroughTheGatewayFromDI()
  {
    var gateway = new InMemorySheetsGateway();
    gateway.RegisterSpreadsheet(SpreadsheetId);
    var services = new ServiceCollection();
    services.AddFlowthru(b =>
    {
      b.AddGoogleSheetsWithoutRetry(gateway);
      b.RegisterCatalog<SheetsCatalog>();
    });
    await using var sp = services.BuildServiceProvider();
    var catalog = sp.GetRequiredService<SheetsCatalog>();

    await Expect(
      catalog.Widgets.Save(
        [new Widget { Name = "bolt", Quantity = 12 }, new Widget { Name = "nut", Quantity = 30 }]
      )
    );
    var read = (await Expect(catalog.Widgets.Load())).ToList();

    Assert.That(read.Select(w => w.Name), Is.EquivalentTo(new[] { "bolt", "nut" }));
  }

  [Test]
  public async Task ConfiguredSpreadsheet_RepointsTheItem()
  {
    var gateway = new InMemorySheetsGateway();
    gateway.RegisterSpreadsheet("ss-staging");
    var configuration = new ConfigurationBuilder()
      .AddInMemoryCollection(
        new Dictionary<string, string?>
        {
          ["Flowthru:Catalog:Widgets:SpreadsheetId"] = "ss-staging",
          ["Flowthru:Catalog:Widgets:TableName"] = "StagingWidgets",
        }
      )
      .Build();
    var services = new ServiceCollection()
      .AddSingleton<ISheetsGateway>(gateway)
      .BuildServiceProvider();
    var context = new BindingContext(configuration: configuration, services: services);

    var adapter = context.Resolve("Widgets", Describe()).CreateAdapter(context);
    await Expect(adapter.Save([new Widget { Name = "washer", Quantity = 1 }]));

    Assert.That(
      await gateway.ResolveTable("ss-staging", "StagingWidgets", CancellationToken.None),
      Is.Not.Null
    );
  }

  [Test]
  public async Task WithSave_ReplacesTheDefaultWrite()
  {
    var gateway = new InMemorySheetsGateway();
    var written = new List<string>();
    var binding = Item.Of<IEnumerable<Widget>>("Widgets")
      .Bind(b =>
        b.Using<ISheetsGateway>()
          .GoogleSheets(SpreadsheetId, "Widgets")
          .WithSave(
            (gw, spreadsheet, table, rows, ct) =>
            {
              written.Add($"{spreadsheet}/{table}:{rows.Count}");
              return Task.CompletedTask;
            }
          )
      )
      .Binding!;
    var services = new ServiceCollection()
      .AddSingleton<ISheetsGateway>(gateway)
      .BuildServiceProvider();

    var adapter = binding.CreateAdapter(new BindingContext(services: services));
    await Expect(adapter.Save([new Widget { Name = "bolt", Quantity = 1 }]));

    Assert.That(written, Is.EqualTo(new[] { $"{SpreadsheetId}/Widgets:1" }));
  }

  [TestCase("", "Widgets")]
  [TestCase("ss", " ")]
  public void GoogleSheets_BlankIdentity_Throws(string spreadsheetId, string tableName)
  {
    Assert.That(
      () =>
        Item.Of<IEnumerable<Widget>>("Widgets")
          .Bind(b => b.Using<ISheetsGateway>().GoogleSheets(spreadsheetId, tableName)),
      Throws.ArgumentException
    );
  }

  [Test]
  public void CreateAdapter_WithoutARegisteredGateway_SaysHowToRegisterIt()
  {
    var services = new ServiceCollection().BuildServiceProvider();

    Assert.That(
      () => Describe().CreateAdapter(new BindingContext(services: services).ForItem("Widgets")),
      Throws
        .InvalidOperationException.With.Message.Contain("AddGoogleSheets")
        .And.Message.Contain("Widgets")
    );
  }

  [Test]
  public void TheSheetsStore_CanBeWritten() =>
    Assert.That(
      typeof(GoogleSheetsBinding<Widget>).GetInterfaces(),
      Does.Contain(typeof(IWritableFormat)).And.Contain(typeof(IWritableMedium))
    );
}
