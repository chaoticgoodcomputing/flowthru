using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;
using RetailDataMultipipeline.Catalogs._08_Reporting.Schemas;

namespace RetailDataMultipipeline.Catalogs;

public partial class CoreCatalog
{
  public IItem<IEnumerable<CountryTransactionSummarySchema>> CountryTransactionSummary =>
    Declare(
      Item.Of<IEnumerable<CountryTransactionSummarySchema>>("CountryTransactionSummary")
        .Check(
          condition: r => r.DuplicateValues(s => s.Country.ToUpperInvariant()).MustBe(0),
          label: "each country should be one row"
        )
        .Bind(b =>
          b.Csv().OnLocal(LocalRoot.Data).At("08_Reporting/country_transaction_summary.csv")
        )
    );

  public IItem<byte[]> DollarsChart =>
    Declare(
      Item.Of<byte[]>("DollarsChart")
        .Check(condition: IsPng, label: "should be a PNG image")
        .Bind(b => b.Binary().OnLocal(LocalRoot.Data).At("08_Reporting/dollars_chart.png"))
    );

  public IItem<byte[]> TransactionsChart =>
    Declare(
      Item.Of<byte[]>("TransactionsChart")
        .Check(condition: IsPng, label: "should be a PNG image")
        .Bind(b => b.Binary().OnLocal(LocalRoot.Data).At("08_Reporting/transactions_chart.png"))
    );

  public IItem<byte[]> UsersChart =>
    Declare(
      Item.Of<byte[]>("UsersChart")
        .Check(condition: IsPng, label: "should be a PNG image")
        .Bind(b => b.Binary().OnLocal(LocalRoot.Data).At("08_Reporting/users_chart.png"))
    );

  private static bool IsPng(byte[] image) =>
    image is [0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A, ..];
}
