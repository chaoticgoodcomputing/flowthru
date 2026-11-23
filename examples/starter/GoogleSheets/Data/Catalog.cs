using Flowthru.Data.Catalog;
using Flowthru.Data.Storage.Sheets;

namespace GoogleSheets.Data;

/// <summary>
/// Data catalog for the Google Sheets pipeline. Its items bind with
/// <c>b.Using&lt;ISheetsGateway&gt;()</c>, which resolves the gateway the host
/// registered with <c>AddGoogleSheets(…)</c>, so the catalog never sees a
/// credential, never references the Google SDK, and takes no constructor
/// arguments. The host decides which gateway to register: the offline
/// <c>JsonFileSheetsGateway</c> here, or a live <c>SheetsService</c>-backed one
/// in production, with no change to the catalog.
/// </summary>
public partial class Catalog : CatalogAbstract
{
  /// <summary>
  /// The id of the spreadsheet the tables live in. Offline this is just a key
  /// in the JSON store; against the live API it is the id from the sheet's
  /// URL. Operators can repoint an
  /// item without a rebuild through
  /// <c>Flowthru:Catalog:&lt;Label&gt;:SpreadsheetId</c> in configuration.
  /// </summary>
  public const string SpreadsheetId = "example-spreadsheet";
}
