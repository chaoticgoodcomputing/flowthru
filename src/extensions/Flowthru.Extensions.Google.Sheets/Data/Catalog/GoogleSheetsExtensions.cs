using Flowthru.Data.Schema;
using Flowthru.Data.Storage.Sheets;

namespace Flowthru.Data.Catalog;

/// <summary>
/// The Google Sheets entry on a gateway step,
/// <c>b.Using&lt;ISheetsGateway&gt;().GoogleSheets(spreadsheetId, tableName)</c>.
/// </summary>
public static class GoogleSheetsExtensions
{
  /// <summary>
  /// Bind the item to a Google Sheets table:
  /// <c>.Bind(b =&gt; b.Using&lt;ISheetsGateway&gt;().GoogleSheets(spreadsheetId, tableName))</c>.
  /// The table is addressed by <c>(spreadsheetId, tableName)</c>, a stable
  /// native-table name rather than a cell range, and the item reads and writes
  /// that one tab, leaving sibling tabs untouched. The gateway registered with
  /// <c>builder.AddGoogleSheets(…)</c> is resolved when the item binds, so the
  /// catalog takes no constructor arguments.
  /// </summary>
  /// <param name="service">The gateway step, <c>b.Using&lt;ISheetsGateway&gt;()</c>.</param>
  /// <param name="spreadsheetId">The id of the spreadsheet the table lives in.</param>
  /// <param name="tableName">
  /// The native table name. Flowthru creates the table under this name on
  /// first write if it is absent.
  /// </param>
  public static GoogleSheetsBinding<TRow> GoogleSheets<TRow>(
    this ServiceBinding<IEnumerable<TRow>, ISheetsGateway> service,
    string spreadsheetId,
    string tableName
  )
    where TRow : notnull, IFlatSchema => new(spreadsheetId, tableName);
}
