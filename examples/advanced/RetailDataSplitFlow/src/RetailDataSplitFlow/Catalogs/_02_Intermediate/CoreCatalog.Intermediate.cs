using Flowthru.Data.Catalog;
using RetailDataMultipipeline.Catalogs._02_Intermediate.Schemas;

namespace RetailDataMultipipeline.Catalogs;

public partial class CoreCatalog
{
  public IItem<IEnumerable<RetailTransactionIntermediateSchema>> AllRetailTransactions =>
    Declare(
      Item.Of<IEnumerable<RetailTransactionIntermediateSchema>>("AllRetailTransactions")
        .Bind(b =>
          b.Parquet().OnLocal(LocalRoot.Data).At("02_Intermediate/all_retail_transactions.parquet")
        )
    );
}
