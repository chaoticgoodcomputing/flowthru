using Flowthru.Data.Catalog;
using RetailDataMultipipeline.Data._03_Primary.Schemas;

namespace RetailDataMultipipeline.Data;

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
        .Bind(b =>
          b.Parquet()
            .OnLocal(LocalRoot.Data)
            .At($"_03_Primary/Datasets/weekly_dtu_{Slugify(Country)}.parquet")
        )
    );

  private static string ToPascalCase(string country) =>
    string.Concat(
      country.Split(' ', '.').Select(w => w.Length > 0 ? char.ToUpper(w[0]) + w[1..].ToLower() : w)
    );

  private static string Slugify(string country) =>
    country.ToLowerInvariant().Replace(' ', '_').Replace('.', '_');
}
