using System.Globalization;
using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;
using RetailDataMultipipeline.Catalogs._01_Raw.Schemas;

namespace RetailDataMultipipeline.Catalogs;

public partial class CoreCatalog
{
  // Every column of the CSV is text. These checks hold the ones the first step
  // parses to what it can parse, so a bad value fails a named rule, often
  // before the run, rather than as a FormatException halfway through the step.
  #region docs:item-http
  /// <summary>
  /// Full online-retail dataset fetched over HTTP. The host connects with
  /// <c>UseHttp</c> in <c>Program.cs</c>, which also caches the download.
  /// </summary>
  public IItem<IEnumerable<RetailTransactionSchema>> RetailTransactionsRaw =>
    Declare(
      Item.Of<IEnumerable<RetailTransactionSchema>>("RetailTransactionsRaw")
        .CheckConformsToSchema()
        .CheckEach(
          condition: t => int.TryParse(t.Quantity, CultureInfo.InvariantCulture, out _),
          label: "quantity should be a whole number"
        )
        .CheckEach(
          condition: t => DateTime.TryParse(t.InvoiceDate, CultureInfo.InvariantCulture, out _),
          label: "invoice date should be a date"
        )
        .CheckEach(
          condition: t => decimal.TryParse(t.UnitPrice, CultureInfo.InvariantCulture, out _),
          label: "unit price should be a number"
        )
        // A quarter of the rows are guest sales, which have no customer.
        .CheckEach(
          condition: t =>
            string.IsNullOrWhiteSpace(t.CustomerID)
            || double.TryParse(t.CustomerID, CultureInfo.InvariantCulture, out _),
          label: "customer id should be a number or blank"
        )
        .Bind(b =>
          b.Csv()
            .OnHttp(
              "https://raw.githubusercontent.com/databricks/Spark-The-Definitive-Guide/refs/heads/master/data/retail-data/all/"
            )
            .At("online-retail-dataset.csv")
        )
    );
  #endregion

  public IItem<IEnumerable<CountryCurrencySchema>> CountryCurrencies =>
    Declare(
      Item.Of<IEnumerable<CountryCurrencySchema>>("CountryCurrencies")
        .CheckConformsToSchema()
        // The analysis steps look countries up ignoring case.
        .Check(
          condition: r => r.DuplicateValues(c => c.Country.ToUpperInvariant()).MustBe(0),
          label: "each country should have one currency"
        )
        .Check(
          condition: r => r.InvalidValues(c => c.Currency, pattern: "^[A-Z]{3}$").MustBe(0),
          label: "currency should be an ISO 4217 code"
        )
        .Bind(b => b.Json().OnLocal(LocalRoot.Data).At("01_Raw/country_currencies.json"))
    );

  public IItem<IEnumerable<OfxRateResponseSchema>> OfxRates =>
    Declare(
      Item.Of<IEnumerable<OfxRateResponseSchema>>("OfxRates")
        .CheckConformsToSchema()
        .Check(
          condition: r => r.DuplicateValues(x => x.Currency.ToUpperInvariant()).MustBe(0),
          label: "each currency should have one rate"
        )
        .CheckEach(condition: x => x.ofxRate > 0, label: "rate should be positive")
        // The steps convert every country's sales, GBP ones included.
        .CheckEach(
          condition: x => x.Currency != "GBP" || x.ofxRate == 1,
          label: "GBP should convert to itself at 1"
        )
        // Catches a feed quoted the other way round (GBP to the currency).
        .CheckEach(
          condition: x => x.convertedAmount == 1000 * x.ofxRate,
          label: "converted amount should be 1000 units at the rate"
        )
        .Bind(b => b.Json().OnLocal(LocalRoot.Data).At("01_Raw/ofx_rates.json"))
    );
}
