using Flowthru.Data.Catalog;
using RetailDataMultipipeline.Data._01_Raw.Schemas;

namespace RetailDataMultipipeline.Data;

public partial class CoreCatalog
{
  #region docs:item-http
  /// <summary>
  /// Full online-retail dataset fetched over HTTP. The host connects with
  /// <c>UseHttp</c> in <c>Program.cs</c>, which also caches the download.
  /// </summary>
  public IItem<IEnumerable<RetailTransactionSchema>> RetailTransactionsRaw =>
    Declare(
      Item.Of<IEnumerable<RetailTransactionSchema>>("RetailTransactionsRaw")
        .CheckExists()
        .CheckConformsToSchema()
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
        .CheckExists()
        .CheckConformsToSchema()
        .Bind(b => b.Json().AtPath("_01_Raw/Datasets/country_currencies.json"))
    );

  public IItem<IEnumerable<OfxRateResponseSchema>> OfxRates =>
    Declare(
      Item.Of<IEnumerable<OfxRateResponseSchema>>("OfxRates")
        .CheckExists()
        .CheckConformsToSchema()
        .Bind(b => b.Json().AtPath("_01_Raw/Datasets/ofx_rates.json"))
    );
}
