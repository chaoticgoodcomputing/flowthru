using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;
using RetailDataMultipipeline.Catalogs._02_Intermediate.Schemas;

namespace RetailDataMultipipeline.Catalogs;

public partial class CoreCatalog
{
  public IItem<IEnumerable<RetailTransactionIntermediateSchema>> AllRetailTransactions =>
    Declare(
      Item.Of<IEnumerable<RetailTransactionIntermediateSchema>>("AllRetailTransactions")
        .Check(condition: r => r.RowCount().MustBeGreaterThan(0), label: "should not be empty")
        // Returns are legitimately negative. A zero would be neither a debit nor
        // a credit, so the country summary would lose the row.
        .CheckEach(condition: t => t.Quantity != 0, label: "quantity should not be zero")
        // Revenue nets cancellations off by their sign.
        .CheckEach(
          condition: t => !t.InvoiceNo.StartsWith('C') || t.Quantity < 0,
          label: "cancelled invoices should have negative quantities"
        )
        // "A" invoices adjust for bad debt: the only negative prices upstream.
        .CheckEach(
          condition: t => t.UnitPrice >= 0 || t.InvoiceNo.StartsWith('A'),
          label: "unit price should not be negative except on adjustments"
        )
        .Bind(b =>
          b.Parquet().OnLocal(LocalRoot.Data).At("02_Intermediate/all_retail_transactions.parquet")
        )
    );
}
