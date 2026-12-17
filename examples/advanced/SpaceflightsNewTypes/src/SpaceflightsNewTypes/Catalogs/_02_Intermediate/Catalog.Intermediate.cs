using Flowthru.Data.Catalog;
using SpaceflightsNewTypes.Catalogs._02_Intermediate.Schemas;

namespace SpaceflightsNewTypes.Catalogs;

public partial class Catalog
{
  // ─────────────────────────────────────────────────────────────────────────
  // NOTE: Intermediate storage is held in memory rather than Parquet for this
  // example. The Parquet serializer's CLR-to-DataField mapping does not yet
  // unwrap IScalar NewTypes (a pre-existing gap, tracked separately) — writing
  // a `ShuttleId`-typed column to Parquet silently drops it. The starter
  // Spaceflights example uses Parquet here because it stores raw `string`s.
  // Once the Parquet IScalar gap is closed, these can be reverted to
  // `.Bind(b => b.Parquet().OnLocal(LocalRoot.Data).At(…))` without changing the schemas.
  // ─────────────────────────────────────────────────────────────────────────

  /// <summary>Preprocessed company data with validated and strongly-typed fields.</summary>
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
        .Bind(b => b.Memory())
    );

  /// <summary>Preprocessed shuttle data with validated and strongly-typed fields.</summary>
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
        .Bind(b => b.Memory())
    );
}
