using Flowthru.Data.Catalog;
using RetailDataMultipipeline.Data._08_Reporting.Schemas;

namespace RetailDataMultipipeline.Data;

public partial class CoreCatalog
{
  public IItem<IEnumerable<CountryTransactionSummarySchema>> CountryTransactionSummary =>
    Declare(
      Item.Of<IEnumerable<CountryTransactionSummarySchema>>("CountryTransactionSummary")
        .Bind(b =>
          b.Csv()
            .OnLocal(LocalRoot.Data)
            .At("_08_Reporting/Datasets/country_transaction_summary.csv")
        )
    );

  public IItem<byte[]> DollarsChart =>
    Declare(
      Item.Of<byte[]>("DollarsChart")
        .Bind(b => b.Binary().OnLocal(LocalRoot.Data).At("_08_Reporting/Charts/dollars_chart.png"))
    );

  public IItem<byte[]> TransactionsChart =>
    Declare(
      Item.Of<byte[]>("TransactionsChart")
        .Bind(b =>
          b.Binary().OnLocal(LocalRoot.Data).At("_08_Reporting/Charts/transactions_chart.png")
        )
    );

  public IItem<byte[]> UsersChart =>
    Declare(
      Item.Of<byte[]>("UsersChart")
        .Bind(b => b.Binary().OnLocal(LocalRoot.Data).At("_08_Reporting/Charts/users_chart.png"))
    );
}
