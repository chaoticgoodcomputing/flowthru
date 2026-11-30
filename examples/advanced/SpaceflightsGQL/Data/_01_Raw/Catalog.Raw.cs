using Flowthru.Data.Catalog;
using Flowthru.Data.Storage.Gql;
using SpaceflightsGQL.Data._01_Raw.Schemas;
using SpaceflightsGQL.Infra.GqlClient;

namespace SpaceflightsGQL.Data;

public partial class Catalog
{
  // ── Seed entries (CSV / Excel) — consumed by the Ingest flow ────────────

  /// <summary>
  /// Raw company data read from CSV. Used by the Ingest flow to seed the GQL server.
  /// </summary>
  public IItem<IEnumerable<CompanySchema>> SeedCompanies =>
    Declare(
      Item.Of<IEnumerable<CompanySchema>>("SeedCompanies")
        .CheckExists()
        .CheckConformsToSchema()
        .Bind(b => b.Csv().AtPath("_01_Raw/Datasets/companies.csv"))
    );

  /// <summary>
  /// Raw review data read from CSV. Used by the Ingest flow to seed the GQL server.
  /// </summary>
  public IItem<IEnumerable<ReviewSchema>> SeedReviews =>
    Declare(
      Item.Of<IEnumerable<ReviewSchema>>("SeedReviews")
        .CheckExists()
        .CheckConformsToSchema()
        .Bind(b => b.Csv().AtPath("_01_Raw/Datasets/reviews.csv"))
    );

  /// <summary>
  /// Raw shuttle data read from Excel. Used by the Ingest flow to seed the GQL server.
  /// </summary>
  public IItem<IEnumerable<ShuttleSchema>> SeedShuttles =>
    Declare(
      Item.Of<IEnumerable<ShuttleSchema>>("SeedShuttles")
        .CheckExists()
        .CheckConformsToSchema()
        .Bind(b => b.Excel().AtPath("_01_Raw/Datasets/shuttles.xlsx").WithSheet("Sheet1"))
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
        .CheckExists()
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
        .CheckExists()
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
        .CheckExists()
        .CheckConformsToSchema()
        .Bind(b =>
          b.Using<ISpaceflightsClient>()
            .GqlDeferred((client, ct) => client.GetReviews.ExecuteAsync(ct), r => r.Reviews)
            .AllowEmpty()
        )
    );
}
