using Flowthru.Data.Catalog;
using RetailDataMultipipeline.Data._02_Intermediate.Schemas;

namespace RetailDataMultipipeline.Data;

public partial class CoreCatalog
{
  public IItem<IEnumerable<RetailTransactionIntermediateSchema>> AllRetailTransactions =>
    Declare(
      Item.Of<IEnumerable<RetailTransactionIntermediateSchema>>("AllRetailTransactions")
        .Bind(b =>
          b.Parquet()
            .OnLocal(LocalRoot.Data)
            .At("_02_Intermediate/Datasets/all_retail_transactions.parquet")
        )
    );
}
