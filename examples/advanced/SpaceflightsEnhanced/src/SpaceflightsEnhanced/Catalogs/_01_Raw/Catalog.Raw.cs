using System.Text.RegularExpressions;
using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;
using SpaceflightsEnhanced.Catalogs._01_Raw.Schemas;
using SpaceflightsEnhanced.Catalogs._03_Primary.Schemas;

namespace SpaceflightsEnhanced.Catalogs;

public partial class Catalog
{
  private static readonly Regex Percent = new(@"^\d{1,3}%$", RegexOptions.Compiled);
  private static readonly Regex Dollars = new(@"^\$[\d,]+(\.\d+)?$", RegexOptions.Compiled);

  /// <summary>Raw company data from CSV file.</summary>
  public IItem<IEnumerable<CompanyRawSchema>> Companies =>
    Declare(
      Item.Of<IEnumerable<CompanyRawSchema>>("RawCompanies")
        .CheckConformsToSchema()
        // About half of upstream ratings are blank; the preprocessing step drops those rows.
        .CheckEach(
          condition: c => string.IsNullOrEmpty(c.CompanyRating) || Percent.IsMatch(c.CompanyRating),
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

  /// <summary>Raw review data from CSV file.</summary>
  public IItem<IEnumerable<ReviewRawSchema>> Reviews =>
    Declare(
      Item.Of<IEnumerable<ReviewRawSchema>>("RawReviews")
        .CheckConformsToSchema()
        .Check(condition: r => r.RowCount().MustBeGreaterThan(0), label: "should not be empty")
        .CheckEach(
          condition: r =>
            string.IsNullOrEmpty(r.ReviewScoresRating)
            || decimal.TryParse(r.ReviewScoresRating, out _),
          label: "review score should be a number or blank"
        )
        // The join gives a shuttle one model input row per review.
        .Check(
          condition: r => r.DuplicateValues(review => review.ShuttleId).MustBe(0),
          label: "shuttle ids should be unique"
        )
        .Bind(b => b.Csv().OnLocal(LocalRoot.Data).At("01_Raw/reviews.csv"))
    );

  /// <summary>Raw shuttle data from Excel file (read-only).</summary>
  public IItem<IEnumerable<ShuttleRawSchema>> Shuttles =>
    Declare(
      Item.Of<IEnumerable<ShuttleRawSchema>>("RawShuttles")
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
        .Bind(b => b.Excel().WithSheet("Sheet1").OnLocal(LocalRoot.Data).At("01_Raw/shuttles.xlsx"))
    );

  /// <summary>Reference model input table from Kedro pipeline (for validation).</summary>
  public IItem<IEnumerable<KedroModelInputSchema>> KedroModelInputTable =>
    Declare(
      Item.Of<IEnumerable<KedroModelInputSchema>>("KedroModelInputTable")
        .CheckConformsToSchema()
        .Check(condition: r => r.RowCount().MustBeGreaterThan(0), label: "should not be empty")
        .Check(
          condition: r => r.DuplicateValues(m => m.ShuttleId).MustBe(0),
          label: "shuttle ids should be unique"
        )
        .Bind(b => b.Csv().OnLocal(LocalRoot.Data).At("01_Raw/kedro_model_input_table.csv"))
    );
}
