using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;
using Flowthru.Step.Testing;
using SpaceflightsFUnit.Catalogs._02_Intermediate.Schemas;

namespace SpaceflightsFUnit.Catalogs;

/// <summary>
/// Intermediate data layer: cleaned, typed versions of the raw inputs.
/// </summary>
public partial class Catalog
{
  /// <summary>Companies with parsed ratings and IATA flags.</summary>
  /// <remarks>
  /// These checks are <em>promises</em>: PreprocessCompanies writes this item.
  /// Pre-flight can't check them against data the run hasn't produced yet, so
  /// before the run only the declared write-target built-in applies.
  /// </remarks>
  public IItem<IEnumerable<PreprocessedCompanySchema>> PreprocessedCompanies =>
    Declare(
      Item.Of<IEnumerable<PreprocessedCompanySchema>>("PreprocessedCompanies")
        // Built-ins this item opts into. The write-target probe runs at
        // pre-flight, so an unwritable output directory fails before any step
        // runs. (Local file outputs rarely need it; it's here to show it. Its
        // usual home is a database or remote output.) Every stored row reading back is a property of data the run
        // writes, so Auto derives no pre-flight timing for it on this item;
        // adding OnDemand runs it in `flowthru check`.
        .CheckWriteTarget()
        .CheckEveryRowDeserializes(at: CheckAt.Auto | CheckAt.OnDemand)
        // Auto. For an item a flow writes, that means BeforeWrite: the step's
        // returned value is checked before it's saved, so a broken promise never
        // lands. Add AfterWrite only when the binding says it loses information
        // (a property of the format: CSV, for instance, drops decimal precision).
        // Parquet doesn't, so this check runs once per write.
        .CheckEach(
          condition: c => c.CompanyRating is >= 0m and <= 1m,
          label: "rating should be between 0 and 1"
        )
        // Explicit. Uniqueness is only meaningful over what's stored: if a
        // binding appends or upserts (as a warehouse table might), checking the
        // step's output before the write only sees the new rows. So it's checked
        // AfterWrite, at the cost of a re-read with this Parquet binding. OnDemand
        // lets `flowthru check` audit the stored table between runs.
        .Check(
          condition: r => r.DuplicateValues(c => c.Id).MustBe(0),
          label: "ids should be unique",
          at: CheckAt.AfterWrite | CheckAt.OnDemand
        )
        // Values about the data, recorded every run (Auto: after the write,
        // since a flow writes this item) and, with OnDemand, printed by
        // `flowthru check`. Unlike an Info check, an observation is a value
        // ("mean rating: 0.76"), not an outcome.
        .Observe(
          metric: rows => rows.Average(c => c.CompanyRating),
          label: "mean rating",
          at: CheckAt.Auto | CheckAt.OnDemand
        )
        .Observe(
          metric: rows =>
            rows.GroupBy(c => c.IataApproved)
              .ToDictionary(g => g.Key, g => g.Average(c => c.CompanyRating)),
          label: "mean rating by iata approval",
          at: CheckAt.Auto | CheckAt.OnDemand
        )
        .Bind(b =>
          b.Parquet().OnLocal(LocalRoot.Data).At("02_Intermediate/preprocessed_companies.parquet")
        )
    );

  /// <summary>Shuttles with parsed numeric and boolean fields.</summary>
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
        .Bind(b =>
          b.Parquet().OnLocal(LocalRoot.Data).At("02_Intermediate/preprocessed_shuttles.parquet")
        )
    );

#if FUNIT_ENABLED
  // Production writes this item as Parquet; the fixtures are JSON. JSON is
  // hand-editable and, unlike CSV, keeps null distinct from "" and keeps
  // numeric types, so it's the recommended default fixture format.
  [FUnitItemTests(nameof(PreprocessedCompanies))]
  public class PreprocessedCompaniesTests : FUnitCatalogContext
  {
    [JsonFixture("Fixtures/preprocessed_companies_typical.json")]
    public void Typical_PassesEveryCheck() { }

    // Observations are values, so they're asserted in the body, by label. (A
    // `[Observes(label:, value:)]` attribute couldn't carry a decimal.)
    [JsonFixture("Fixtures/preprocessed_companies_typical.json")]
    public void Typical_MeanRating(ItemReport<PreprocessedCompanySchema> report) =>
      Assert.That(report.Observed<decimal>(label: "mean rating"), Is.EqualTo(0.76m));

    // A rating of 100% parses to 1.0, the inclusive upper bound. [Passes] pins
    // that boundary, so nobody "fixes" the check to < 1m.
    [JsonFixture("Fixtures/preprocessed_companies_full_rating.json")]
    [Passes(label: "rating should be between 0 and 1")]
    public void FullRating_IsAtInclusiveBound() { }

    // Stacked fixtures generate one test case per file, each held to the same
    // outcome and body.
    [JsonFixture("Fixtures/preprocessed_companies_rating_over_one.json")]
    [JsonFixture("Fixtures/preprocessed_companies_negative_rating.json")]
    [Fails(label: "rating should be between 0 and 1")]
    public void OutOfRangeRating_FailsRatioCheck(ItemReport<PreprocessedCompanySchema> report) =>
      Assert.That(
        report[label: "rating should be between 0 and 1"].Offenders,
        Has.Count.EqualTo(1)
      );

    // Item tests evaluate every check, whatever its timing: the AfterWrite
    // uniqueness check is tested here like any other. Without a test that
    // fails it, the build warns (FU201).
    [JsonFixture("Fixtures/preprocessed_companies_duplicate_id.json")]
    [Fails(label: "ids should be unique")]
    public void DuplicateId_FailsUniqueness(ItemReport<PreprocessedCompanySchema> report) =>
      Assert.That(
        report[label: "ids should be unique"].Offenders.Select(c => c.Id).Distinct(),
        Is.EqualTo(new[] { "3888" })
      );

    // A required property missing from a JSON row fails the declared
    // deserialization built-in, so the other checks are skipped.
    [JsonFixture("Fixtures/preprocessed_companies_missing_rating.json")]
    [Fails(label: BuiltinChecks.EveryRowShouldDeserialize)]
    public void MissingRequiredField_FailsDeserialization() { }
  }

  [FUnitItemTests(nameof(PreprocessedShuttles))]
  public class PreprocessedShuttlesTests : FUnitCatalogContext
  {
    [JsonFixture("Fixtures/preprocessed_shuttles_typical.json")]
    public void Typical_PassesEveryCheck() { }

    [JsonFixture("Fixtures/preprocessed_shuttles_no_seats.json")]
    [Fails(label: "passenger capacity should be positive")]
    public void NoSeats_FailsCapacityCheck() { }

    [JsonFixture("Fixtures/preprocessed_shuttles_negative_price.json")]
    [Fails(label: "price should not be negative")]
    public void NegativePrice_FailsPriceCheck() { }

    [JsonFixture("Fixtures/preprocessed_shuttles_duplicate_id.json")]
    [Fails(label: "ids should be unique")]
    public void DuplicateId_FailsUniqueness() { }
  }
#endif
}
