using Flowthru.Data.Catalog;
using SpaceflightsHybridCatalog.Catalogs._02_Intermediate.Schemas;
using static SpaceflightsHybridCatalog.Catalogs.Deployment;

namespace SpaceflightsHybridCatalog.Catalogs;

/// <summary>
/// Intermediate layer: Parquet in Development, SQLite tables in Staging and
/// Production.
/// </summary>
public partial class Catalog
{
  // "ids should be unique" is a good example of why checks belong to the item,
  // not the binding. In Staging and Production, SpaceflightsDbContext's
  // HasKey(e => e.Id) already enforces uniqueness, and a duplicate fails the
  // insert. A Parquet file in Development enforces nothing. Declaring the
  // check here gives every environment the same guarantee, so a duplicate-id
  // bug shows up locally.
  //
  // `Staging or Production` shares one arm without a `_` discard, so the switch
  // stays exhaustive: adding a fourth Deployment case still forces a decision
  // here. `Using<SpaceflightsDbContext>()` names the context; the row type
  // comes from the item. (A single `EFCoreQuery<SpaceflightsDbContext>()`
  // can't infer the row type.) The DbContextFactory is resolved from DI only
  // when this arm is selected.
  public IItem<IEnumerable<PreprocessedCompanySchema>> PreprocessedCompanies =>
    Declare(
      Item.Of<IEnumerable<PreprocessedCompanySchema>>("PreprocessedCompanies")
        .CheckEach(
          condition: c => c.CompanyRating is >= 0m and <= 1m,
          label: "rating should be between 0 and 1"
        )
        .Check(
          condition: r => r.DuplicateValues(c => c.Id).MustBe(0),
          label: "ids should be unique"
        )
        .Bind(
          (env, b) =>
            env switch
            {
              Development => b.Parquet()
                .OnLocal(LocalRoot.Data)
                .At("02_Intermediate/preprocessed_companies.parquet"),
              Staging or Production => b.Using<SpaceflightsDbContext>().EFCoreQuery(),
            }
        )
    );

  public IItem<IEnumerable<PreprocessedShuttleSchema>> PreprocessedShuttles =>
    Declare(
      Item.Of<IEnumerable<PreprocessedShuttleSchema>>("PreprocessedShuttles")
        .CheckEach(
          condition: s => s.PassengerCapacity > 0,
          label: "passenger capacity should be positive"
        )
        .CheckEach(condition: s => s.Price >= 0m, label: "price should not be negative")
        .Check(
          condition: r => r.DuplicateValues(s => s.Id).MustBe(0),
          label: "ids should be unique"
        )
        .Bind(
          (env, b) =>
            env switch
            {
              Development => b.Parquet()
                .OnLocal(LocalRoot.Data)
                .At("02_Intermediate/preprocessed_shuttles.parquet"),
              Staging or Production => b.Using<SpaceflightsDbContext>().EFCoreQuery(),
            }
        )
    );
}
