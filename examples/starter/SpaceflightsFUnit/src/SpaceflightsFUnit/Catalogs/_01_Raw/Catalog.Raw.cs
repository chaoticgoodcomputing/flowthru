using System.Text.RegularExpressions;
using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;
using Flowthru.Step.Testing;
using SpaceflightsFUnit.Catalogs._01_Raw.Schemas;

namespace SpaceflightsFUnit.Catalogs;

/// <summary>
/// Raw data layer: immutable inputs exactly as received from upstream.
/// </summary>
public partial class Catalog
{
  private static readonly Regex Percent = new(@"^\d{1,3}%$", RegexOptions.Compiled);
  private static readonly Regex Dollars = new(@"^\$[\d,]+(\.\d+)?$", RegexOptions.Compiled);

  /// <summary>Raw company records.</summary>
  /// <remarks>
  /// Shows check timings. Each check runs at a set of timings (<c>CheckAt</c>
  /// flags). Checks without <c>at:</c> are <c>Auto</c>: the engine derives the
  /// set from the item's role. <c>Auto</c> combines with other timings, so
  /// <c>CheckAt.Auto | CheckAt.OnDemand</c> adds <c>flowthru check</c>. Checks
  /// that share a set can be grouped with <c>.CheckGroup(at, …)</c>, so each
  /// check is still written once.
  /// </remarks>
  public IItem<IEnumerable<CompanySchema>> Companies =>
    Declare(
      Item.Of<IEnumerable<CompanySchema>>("Companies")
        // Raw data is never written by a flow. A step that writes it is a build
        // error. It also rules out BeforeWrite and AfterWrite for every check
        // below; asking for either would be an analyzer error too.
        .ReadOnly()
        // Every item runs the built-in "should exist" check without declaring
        // it, so a missing file fails pre-flight. The other built-ins are
        // opt-in. This one probes the same pre-flight sample: the file's header
        // should carry every column CompanySchema declares. When one fails, the
        // checks after it are skipped rather than failed.
        .CheckConformsToSchema()
        // Row check without at:, so Auto. On an item no flow writes, that's a
        // sample in every pre-flight, and again before a step reads the data if
        // the stored file has changed since (the check cache compares
        // fingerprints, so an unchanged file isn't re-checked).
        // About half of upstream ratings are blank (the step drops those rows), so
        // blank is allowed here, but a non-blank rating has to be a percentage.
        .CheckEach(
          condition: c => c.CompanyRating.Length == 0 || Percent.IsMatch(c.CompanyRating),
          label: "rating should be a percentage or blank"
        )
        // Dataset checks need every row, so Auto runs them on the full
        // pre-flight tier, never a sample (a sample can show duplicates exist,
        // never that none do), plus BeforeRead. Auto is a flag like the others:
        // adding OnDemand also lets `flowthru check --env …` audit the upstream
        // file between runs. These two share that set, so they're grouped.
        .CheckGroup(
          at: CheckAt.Auto | CheckAt.OnDemand,
          group: g =>
            g.Check(
                condition: r => r.DuplicateValues(c => c.Id).MustBe(0),
                label: "ids should be unique"
              )
              // Upstream has two blank iata_approved values in ~10k rows, and the
              // preprocessing step reads blank as `false`. Tolerated, but bounded: if
              // blanks become common, that silent default stops being harmless.
              .Check(
                condition: r =>
                  r.InvalidValues(c => c.IataApproved, validValues: ["t", "f"])
                    .MustBeLessOrEqualTo(0.1, unit: CheckUnit.Percent),
                label: "iata flag should almost always be present"
              )
        )
        // Observations record values, not outcomes: they never pass, fail or
        // block anything. The metric is plain LINQ over the rows. Auto runs them
        // where the value describes stored data during a run: before a step
        // reads this input. OnDemand adds `flowthru check`. An unchanged file
        // reports its cached values.
        .Observe(
          metric: rows => rows.Count(),
          label: "row count",
          at: CheckAt.Auto | CheckAt.OnDemand
        )
        .Observe(
          metric: rows => rows.Count(c => c.CompanyRating.Length == 0),
          label: "blank ratings",
          at: CheckAt.Auto | CheckAt.OnDemand
        )
        .Observe(
          metric: rows =>
            rows.CountBy(c => c.CompanyLocation).OrderByDescending(kv => kv.Value).Take(10),
          label: "rows per location (top 10)",
          at: CheckAt.Auto | CheckAt.OnDemand
        )
        .Bind(b => b.Csv().OnLocal(LocalRoot.Data).At("01_Raw/companies.csv"))
    );

  // Reviews and Shuttles leave timing to Auto. For an item no flow writes,
  // Auto means pre-flight (sample for row checks, full for dataset checks)
  // plus BeforeRead.
  /// <summary>Raw shuttle review records.</summary>
  public IItem<IEnumerable<ReviewSchema>> Reviews =>
    Declare(
      Item.Of<IEnumerable<ReviewSchema>>("Reviews")
        .ReadOnly()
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

  /// <summary>Raw shuttle records. Stored as Excel, but tested with CSV fixtures.</summary>
  public IItem<IEnumerable<ShuttleSchema>> Shuttles =>
    Declare(
      Item.Of<IEnumerable<ShuttleSchema>>("Shuttles")
        .ReadOnly()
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

#if FUNIT_ENABLED
  // ── Item tests ──────────────────────────────────────────────────────────
  //
  // One test class per item. The item is named once, on the class; each test
  // names the fixture file it loads and the format it's in. The fixture
  // attribute *is* the binding injection: for that test, Companies is bound to
  // the given CSV instead of the item's own `.Bind`.
  //
  // Tests are scenarios, written Gherkin-style in plain text. Given this
  // fixture, these checks fail:
  //
  //   [Fails(label: "…")]   this check fails. Together, the [Fails] attributes are the
  //                  *exact* set of failures; every other check must pass or be
  //                  skipped. A test with no [Fails] asserts nothing fails.
  //   [Passes(label: "…")]  this check ran and passed (not merely skipped). Use it to
  //                  pin a boundary.
  //   [Skips(label: "…")]   this check was skipped because a prerequisite failed.
  //   [FailsToLoad]         the fixture itself doesn't load. Only for an item that
  //                  opted out of "should exist" (.WithoutCheckExists()): on every
  //                  other item a missing or malformed fixture fails "should
  //                  exist", so the test declares [Fails(label: BuiltinChecks.ShouldExist)].
  //                  Either way a mistyped path can't pass for "nothing fails".
  //
  // Checks are named by their exact message. There are no generated symbols.
  //   - Test run: FUnit knows every check registered on the item, so a message
  //     that matches none fails the test with "did you mean …?".
  //   - Build: an analyzer flags unknown messages earlier (FU200, an error).
  //     Attribute arguments are constants, so it also finds checks that no test
  //     ever fails (FU201, a warning). It stays quiet for an item whose checks
  //     come from a helper method; the test run is the backstop there.
  //   - Rewording: when a check's message changes, FU200's code fix updates the
  //     tests that name it.
  //
  // The method body is optional. Write one only for assertions the attributes
  // can't express, like which rows offended. It receives the evaluated
  // ItemReport<TRow>. Relative fixture paths resolve against this source file.

  [FUnitItemTests(nameof(Companies))]
  public class CompaniesTests : FUnitCatalogContext
  {
    [CsvFixture("Fixtures/companies_typical.csv")]
    public void Typical_PassesEveryCheck() { }

    [CsvFixture("Fixtures/companies_duplicate_id.csv")]
    [Fails(label: "ids should be unique")]
    public void DuplicateId_FailsUniqueness(ItemReport<CompanySchema> report) =>
      Assert.That(
        report[label: "ids should be unique"].Offenders.Select(c => c.Id).Distinct(),
        Is.EqualTo(new[] { "3888" })
      );

    [CsvFixture("Fixtures/companies_malformed_rating.csv")]
    [Fails(label: "rating should be a percentage or blank")]
    public void MalformedRating_FailsPercentCheck() { }

    [CsvFixture("Fixtures/companies_blank_iata.csv")]
    [Fails(label: "iata flag should almost always be present")]
    public void ManyBlankIataFlags_FailsTolerance() { }

    // Built-in checks are named the same way, through framework constants. With
    // a missing column, the declared schema check fails, and every check that
    // depends on loading rows is skipped rather than failed.
    [CsvFixture("Fixtures/companies_missing_iata_column.csv")]
    [Fails(label: BuiltinChecks.ShouldConformToSchema)]
    [Skips(label: "ids should be unique")]
    public void MissingColumn_FailsSchemaConformance() { }

    // No file at all: the inline form binds the item to in-memory rows. Good
    // for one-row edge cases that aren't worth a fixture file. Attributes can't
    // hold rows, so the outcome is asserted in the body, still by message.
    [FUnitItemTest]
    public void BlankRating_IsAllowed()
    {
      var report = Evaluate(
        Samples.Of(
          new CompanySchema
          {
            Id = "C1",
            CompanyRating = "",
            IataApproved = "t",
            CompanyLocation = "Mars",
          }
        )
      );

      Assert.That(report.Passed(label: "rating should be a percentage or blank"));
    }
  }

  // Shuttles is bound to an Excel workbook, but its checks
  // don't care about format. A CSV fixture tests them just as well and stays
  // diffable in review. An analyzer checks that CSV can represent ShuttleSchema
  // (flat row type: yes); a nested schema would be a build error (FU202).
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
#endif
}
