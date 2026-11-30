using Flowthru.Data.Catalog;
using Flowthru.Data.Storage.Sheets;
using GoogleSheets.Data._01_Raw.Schemas;

namespace GoogleSheets.Data;

public partial class Catalog
{
  /// <summary>
  /// The raw sales table — the Sheets input. Addressed by
  /// <c>(spreadsheetId, table name)</c>: a stable native-table name, not a
  /// fragile cell range. The binding matches the table's columns to
  /// <see cref="RawSaleSchema"/>'s properties by name and coerces each cell to the
  /// property's declared type on read.
  /// </summary>
  #region docs:item-google-sheets
  public IItem<IEnumerable<RawSaleSchema>> RawSales =>
    Declare(
      Item.Of<IEnumerable<RawSaleSchema>>("RawSales")
        .CheckExists()
        .CheckConformsToSchema()
        .Bind(b => b.Using<ISheetsGateway>().GoogleSheets(SpreadsheetId, tableName: "RawSales"))
    );
  #endregion
}
