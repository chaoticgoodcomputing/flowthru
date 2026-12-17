using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;
using RetailDataMultipipeline.Catalogs._03_Primary.Schemas;

namespace RetailDataMultipipeline.Catalogs;

/// <summary>
/// Per-country catalog for weekly DTU analysis shards. Each instance is
/// labelled <c>{PascalCase(country)}ShardCatalog</c> so its entries
/// receive distinct qualified identifiers in DAG metadata
/// (e.g., <c>UnitedKingdomShardCatalog.WeeklyDtu</c>).
/// </summary>
/// <remarks>
/// Shards are constructed in <c>Program.cs</c> rather than resolved from DI,
/// which gives each the host's <c>LocalRoot.Data</c> directory and configuration
/// with <c>WithBindingContext(…)</c>, so their items sit on the same root as
/// <see cref="CoreCatalog"/>'s.
/// </remarks>
public class CountryShardCatalog : CatalogAbstract
{
  public string Country { get; }

  public CountryShardCatalog(string country)
    : base($"{ToPascalCase(country)}ShardCatalog")
  {
    Country = country;
  }

  public IItem<IEnumerable<WeeklyDtuSchema>> WeeklyDtu =>
    Declare(
      Item.Of<IEnumerable<WeeklyDtuSchema>>($"WeeklyDtu_{Slugify(Country)}")
        // Declared once, checked on every shard. A country in appsettings.json
        // that matches no transaction gives an empty shard, not an error.
        .Check(
          condition: r => r.RowCount().MustBeGreaterThan(0),
          label: "country should have transactions"
        )
        .CheckEach(
          condition: w => w.Country == Country,
          label: "every row should be for the shard's country"
        )
        .CheckEach(
          condition: w =>
            w.WeekStartDate.DayOfWeek == DayOfWeek.Monday
            && w.WeekStartDate == w.WeekStartDate.Date,
          label: "weeks should start on a Monday"
        )
        .CheckEach(
          condition: w => w.UniqueCustomers <= w.TransactionCount,
          label: "customers should not outnumber transactions"
        )
        .Bind(b =>
          b.Parquet()
            .OnLocal(LocalRoot.Data)
            .At($"03_Primary/weekly_dtu_{Slugify(Country)}.parquet")
        )
    );

  private static string ToPascalCase(string country) =>
    string.Concat(
      country.Split(' ', '.').Select(w => w.Length > 0 ? char.ToUpper(w[0]) + w[1..].ToLower() : w)
    );

  private static string Slugify(string country) =>
    country.ToLowerInvariant().Replace(' ', '_').Replace('.', '_');
}
