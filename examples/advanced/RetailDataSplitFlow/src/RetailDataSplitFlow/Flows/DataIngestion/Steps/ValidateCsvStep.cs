using System.Globalization;
using Flowthru.Step;
using RetailDataMultipipeline.Catalogs._01_Raw.Schemas;
using RetailDataMultipipeline.Catalogs._02_Intermediate.Schemas;

namespace RetailDataMultipipeline.Flows.DataIngestion.Steps;

/// <summary>
/// Parses raw all-string transaction records into the fully-typed intermediate
/// schema. The raw source is the full online-retail CSV fetched over HTTP;
/// this node's job is type coercion.
/// </summary>
/// <remarks>
/// Parsing rules:
/// <list type="bullet">
/// <item><c>Quantity</c> — <c>int.Parse</c>; negative values represent returns.</item>
/// <item><c>InvoiceDate</c> — parsed with <c>InvariantCulture</c>,
///   month first: <c>"12/1/2010 8:26"</c> is 1 December.</item>
/// <item><c>UnitPrice</c> — <c>decimal.Parse</c> with <c>InvariantCulture</c>.</item>
/// <item><c>CustomerId</c> — nullable; blank for guest sales. Parsed as <c>double</c> then
///   cast to <c>int</c>, so a float string such as <c>"17850.0"</c> also reads.</item>
/// <item><c>Description</c> — nullable; empty strings are stored as <c>null</c>.</item>
/// </list>
/// </remarks>
[FlowthruStep]
public static class ValidateCsvStep
{
  public static Func<
    IEnumerable<RetailTransactionSchema>,
    IEnumerable<RetailTransactionIntermediateSchema>
  > Create()
  {
    return transactions => transactions.Select(Parse);
  }

  private static RetailTransactionIntermediateSchema Parse(RetailTransactionSchema raw)
  {
    return new RetailTransactionIntermediateSchema
    {
      InvoiceNo = raw.InvoiceNo,
      StockCode = raw.StockCode,
      Description = string.IsNullOrWhiteSpace(raw.Description) ? null : raw.Description,
      Quantity = int.Parse(raw.Quantity, CultureInfo.InvariantCulture),
      InvoiceDate = DateTime.Parse(raw.InvoiceDate, CultureInfo.InvariantCulture),
      UnitPrice = decimal.Parse(raw.UnitPrice, CultureInfo.InvariantCulture),
      CustomerId = string.IsNullOrWhiteSpace(raw.CustomerID)
        ? null
        : (int)double.Parse(raw.CustomerID, CultureInfo.InvariantCulture),
      Country = raw.Country,
    };
  }
}
