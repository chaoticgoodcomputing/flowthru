using Flowthru.Data.Catalog;
using RetailDataMultipipeline.Catalogs._08_Reporting.Schemas;

namespace RetailDataMultipipeline.Catalogs;

public partial class CoreCatalog
{
  public IItem<IEnumerable<CountryTransactionSummarySchema>> CountryTransactionSummary =>
    Declare(
      Item.Of<IEnumerable<CountryTransactionSummarySchema>>("CountryTransactionSummary")
        .Bind(b =>
          b.Csv().OnLocal(LocalRoot.Data).At("08_Reporting/country_transaction_summary.csv")
        )
    );

  public IItem<byte[]> DollarsChart =>
    Declare(
      Item.Of<byte[]>("DollarsChart")
        .Bind(b => b.Binary().OnLocal(LocalRoot.Data).At("08_Reporting/dollars_chart.png"))
    );

  public IItem<byte[]> TransactionsChart =>
    Declare(
      Item.Of<byte[]>("TransactionsChart")
        .Bind(b => b.Binary().OnLocal(LocalRoot.Data).At("08_Reporting/transactions_chart.png"))
    );

  public IItem<byte[]> UsersChart =>
    Declare(
      Item.Of<byte[]>("UsersChart")
        .Bind(b => b.Binary().OnLocal(LocalRoot.Data).At("08_Reporting/users_chart.png"))
    );
}
