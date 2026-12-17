using System.Text.RegularExpressions;
using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;
using Flowthru.Step.Testing;
using SpaceflightsDuckDB.Catalogs._01_Raw.Schemas;

namespace SpaceflightsDuckDB.Catalogs;

public partial class Catalog
{
  private static readonly Regex Percent = new(@"^\d{1,3}%$", RegexOptions.Compiled);
  private static readonly Regex Dollars = new(@"^\$[\d,]+(\.\d+)?$", RegexOptions.Compiled);

  /// <summary>Raw company data imported from external sources.</summary>
  public IItem<IEnumerable<CompanySchema>> Companies =>
    Declare(
      Item.Of<IEnumerable<CompanySchema>>("Companies")
        .CheckConformsToSchema()
        // About half of upstream ratings are blank; the preprocessing step drops those rows.
        .CheckEach(
          condition: c => c.CompanyRating.Length == 0 || Percent.IsMatch(c.CompanyRating),
          label: "rating should be a percentage or blank"
        )
        .Check(
          condition: r => r.DuplicateValues(c => c.Id).MustBe(0),
          label: "ids should be unique"
        )
        // Two of about 10,000 rows are blank, and preprocessing reads blank as false, so the
        // blanks are tolerated but bounded.
        .Check(
          condition: r =>
            r.InvalidValues(c => c.IataApproved, validValues: ["t", "f"])
              .MustBeLessOrEqualTo(0.1, unit: CheckUnit.Percent),
          label: "iata flag should almost always be present"
        )
        .Bind(b => b.Csv().OnLocal(LocalRoot.Data).At("01_Raw/companies.csv"))
    );

  /// <summary>Raw review data imported from external sources.</summary>
  public IItem<IEnumerable<ReviewSchema>> Reviews =>
    Declare(
      Item.Of<IEnumerable<ReviewSchema>>("Reviews")
        .CheckConformsToSchema()
        .Check(condition: r => r.RowCount().MustBeGreaterThan(0), label: "should not be empty")
        .CheckEach(
          condition: r =>
            r.ReviewScoresRating.Length == 0 || decimal.TryParse(r.ReviewScoresRating, out _),
          label: "review score should be a number or blank"
        )
        // The join gives a shuttle one model input row per review.
        .Check(
          condition: r => r.DuplicateValues(review => review.ShuttleId).MustBe(0),
          label: "shuttle ids should be unique"
        )
        .Bind(b => b.Csv().OnLocal(LocalRoot.Data).At("01_Raw/reviews.csv"))
    );

  /// <summary>Raw shuttle data imported from external sources.</summary>
  public IItem<IEnumerable<ShuttleSchema>> Shuttles =>
    Declare(
      Item.Of<IEnumerable<ShuttleSchema>>("Shuttles")
        .CheckConformsToSchema()
        .Check(
          condition: r => r.DuplicateValues(s => s.Id).MustBe(0),
          label: "ids should be unique"
        )
        .CheckEach(
          condition: s => Dollars.IsMatch(s.Price),
          label: "price should be a dollar amount"
        )
        // Preprocessing reads anything but "t" as incomplete.
        .CheckEach(
          condition: s =>
            (s.DCheckComplete is "t" or "f") && (s.MoonClearanceComplete is "t" or "f"),
          label: "completion flags should be t or f"
        )
        .Bind(b => b.Csv().OnLocal(LocalRoot.Data).At("01_Raw/shuttles.csv"))
    );

#if FUNIT_ENABLED
  [FUnitItemTests(nameof(Companies))]
  public class CompaniesTests : FUnitCatalogContext
  {
    [CsvFixture("Fixtures/companies_typical.csv")]
    public void Typical_PassesEveryCheck() { }

    [CsvFixture("Fixtures/companies_malformed_rating.csv")]
    [Fails(label: "rating should be a percentage or blank")]
    public void MalformedRating_FailsPercentCheck() { }

    [CsvFixture("Fixtures/companies_duplicate_id.csv")]
    [Fails(label: "ids should be unique")]
    public void DuplicateId_FailsUniqueness() { }

    [CsvFixture("Fixtures/companies_blank_iata.csv")]
    [Fails(label: "iata flag should almost always be present")]
    public void ManyBlankIataFlags_FailsTolerance() { }
  }

  [FUnitItemTests(nameof(Reviews))]
  public class ReviewsTests : FUnitCatalogContext
  {
    [CsvFixture("Fixtures/reviews_typical.csv")]
    public void Typical_PassesEveryCheck() { }

    [CsvFixture("Fixtures/reviews_empty.csv")]
    [Fails(label: "should not be empty")]
    public void NoRows_FailsNotEmpty() { }

    [CsvFixture("Fixtures/reviews_malformed_score.csv")]
    [Fails(label: "review score should be a number or blank")]
    public void MalformedScore_FailsNumberCheck() { }

    [CsvFixture("Fixtures/reviews_duplicate_shuttle.csv")]
    [Fails(label: "shuttle ids should be unique")]
    public void DuplicateShuttle_FailsUniqueness() { }
  }

  [FUnitItemTests(nameof(Shuttles))]
  public class ShuttlesTests : FUnitCatalogContext
  {
    [CsvFixture("Fixtures/shuttles_typical.csv")]
    public void Typical_PassesEveryCheck() { }

    [CsvFixture("Fixtures/shuttles_duplicate_id.csv")]
    [Fails(label: "ids should be unique")]
    public void DuplicateId_FailsUniqueness() { }

    [CsvFixture("Fixtures/shuttles_malformed_price.csv")]
    [Fails(label: "price should be a dollar amount")]
    public void MalformedPrice_FailsDollarCheck() { }

    [CsvFixture("Fixtures/shuttles_unknown_flag.csv")]
    [Fails(label: "completion flags should be t or f")]
    public void UnknownFlag_FailsFlagCheck() { }
  }
#endif
}
