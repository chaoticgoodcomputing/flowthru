using System.Text.RegularExpressions;
using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;
using Flowthru.Data.Storage.Gql;
using SpaceflightsGQL.Catalogs._01_Raw.Schemas;
using SpaceflightsGQL.Infra.GqlClient;

namespace SpaceflightsGQL.Catalogs;

public partial class Catalog
{
  private static readonly Regex Percent = new(@"^\d{1,3}%$", RegexOptions.Compiled);
  private static readonly Regex Dollars = new(@"^\$[\d,]+(\.\d+)?$", RegexOptions.Compiled);

  // ── Seed entries (CSV / Excel) — consumed by the Ingest flow ────────────

  /// <summary>
  /// Raw company data read from CSV. Used by the Ingest flow to seed the GQL server.
  /// </summary>
  public IItem<IEnumerable<CompanySchema>> SeedCompanies =>
    Declare(
      Item.Of<IEnumerable<CompanySchema>>("SeedCompanies")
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

  /// <summary>
  /// Raw review data read from CSV. Used by the Ingest flow to seed the GQL server.
  /// </summary>
  public IItem<IEnumerable<ReviewSchema>> SeedReviews =>
    Declare(
      Item.Of<IEnumerable<ReviewSchema>>("SeedReviews")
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

  /// <summary>
  /// Raw shuttle data read from Excel. Used by the Ingest flow to seed the GQL server.
  /// </summary>
  public IItem<IEnumerable<ShuttleSchema>> SeedShuttles =>
    Declare(
      Item.Of<IEnumerable<ShuttleSchema>>("SeedShuttles")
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

  /// <summary>
  /// In-memory flag written by the Ingest flow after all mutations succeed.
  /// Downstream flows depend on this via the DAG.
  /// </summary>
  public IItem<bool> GqlDatabaseSeeded =>
    Declare(Item.Of<bool>("GqlDatabaseSeeded").Bind(b => b.Memory()));

  // ── Raw GQL entries — consumed by the DataProcessing flow ───────────────
  //
  // These are DEFERRED query handles, not materialized collections. No network I/O happens
  // when the catalog is constructed or during pre-flight (beyond a lightweight connectivity
  // probe). The step that consumes these entries calls .ToList() to trigger the actual
  // GQL fetch — see CreateModelInputTableStep for the materialization point.
  //
  // `b.Using<ISpaceflightsClient>()` names the StrawberryShake-generated client; Flowthru
  // resolves it from DI when the item binds. Swap in a real endpoint by pointing the named
  // `HttpClient` in `Program.ConfigureServices` at your GQL server.

  /// <summary>
  /// Deferred GQL query handle for company data. The consuming step materializes this
  /// via <c>ToList()</c>, which fires the <c>GetCompanies</c> query against the server.
  /// </summary>
  #region docs:gql-usage
  public IItem<GqlQuery<IGetCompaniesResult, IGetCompanies_Companies>> Companies =>
    Declare(
      Item.Of<GqlQuery<IGetCompaniesResult, IGetCompanies_Companies>>("GQLCompanies")
        .CheckConformsToSchema()
        .Bind(b =>
          b.Using<ISpaceflightsClient>()
            .GqlDeferred((client, ct) => client.GetCompanies.ExecuteAsync(ct), r => r.Companies)
            .AllowEmpty()
        )
    );
  #endregion

  /// <summary>
  /// Deferred GQL query handle for shuttle data. The consuming step materializes this
  /// via <c>ToList()</c>, which fires the <c>GetShuttles</c> query against the server.
  /// </summary>
  public IItem<GqlQuery<IGetShuttlesResult, IGetShuttles_Shuttles>> Shuttles =>
    Declare(
      Item.Of<GqlQuery<IGetShuttlesResult, IGetShuttles_Shuttles>>("GQLShuttles")
        .CheckConformsToSchema()
        .Bind(b =>
          b.Using<ISpaceflightsClient>()
            .GqlDeferred((client, ct) => client.GetShuttles.ExecuteAsync(ct), r => r.Shuttles)
            .AllowEmpty()
        )
    );

  /// <summary>
  /// Deferred GQL query handle for review data. The consuming step materializes this
  /// via <c>ToList()</c>, which fires the <c>GetReviews</c> query against the server.
  /// </summary>
  public IItem<GqlQuery<IGetReviewsResult, IGetReviews_Reviews>> Reviews =>
    Declare(
      Item.Of<GqlQuery<IGetReviewsResult, IGetReviews_Reviews>>("GQLReviews")
        .CheckConformsToSchema()
        .Bind(b =>
          b.Using<ISpaceflightsClient>()
            .GqlDeferred((client, ct) => client.GetReviews.ExecuteAsync(ct), r => r.Reviews)
            .AllowEmpty()
        )
    );
}
