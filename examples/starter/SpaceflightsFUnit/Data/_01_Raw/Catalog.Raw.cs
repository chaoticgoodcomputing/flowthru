using System.Text.RegularExpressions;
using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;
using Flowthru.Step.Testing;
using SpaceflightsFUnit.Data._01_Raw.Schemas;

namespace SpaceflightsFUnit.Data;

// PROTOTYPE — see /examples/starter/SpaceflightsFUnit/PROTOTYPE.md. Bindings and
// checks compile; the rest is behind FLOWTHRU_PROTOTYPE_ILLUSTRATION.

/// <summary>
/// Raw data layer: immutable inputs exactly as received from upstream.
/// </summary>
public partial class Catalog
{
  private static readonly Regex Percent = new(@"^\d{1,3}%$", RegexOptions.Compiled);

#if FLOWTHRU_PROTOTYPE_ILLUSTRATION
  // Target shape. Not yet available: .Constrain on the anchor and check
  // timings (`at:`, `.Checks(at:, group:)`; ticket 14).
  /// <summary>Raw company records.</summary>
  /// <remarks>
  /// Shows explicit check timings. Each check runs at a set of timings
  /// (<c>CheckAt</c> flags). Checks that share a set can be grouped with
  /// <c>.Checks(at, …)</c>, so each check is still written once. Checks without
  /// <c>at:</c> are <c>Auto</c> (see Reviews and Shuttles below).
  /// </remarks>
  public IItem<IEnumerable<CompanySchema>> Companies =>
    Declare(Item.Of<IEnumerable<CompanySchema>>("Companies")
      // Raw data is never written by a flow. The constraint is checked against
      // the binding at hermetic pre-flight. It also rules out BeforeWrite and
      // AfterWrite for every check below; asking for either would be an
      // analyzer error.
      .Constrain(t => t with { CanWrite = false })

      // Row check: cheap, so it's worth running on a sample in every pre-flight,
      // and again before a step reads the data if the stored file has changed
      // since (the check cache compares fingerprints, so an unchanged file
      // isn't re-checked).
      // About half of upstream ratings are blank (the step drops those rows), so
      // blank is allowed here, but a non-blank rating has to be a percentage.
      .CheckEach(condition: c => c.CompanyRating.Length == 0 || Percent.IsMatch(c.CompanyRating),
        label: "rating should be a percentage or blank",
        at: CheckAt.PreFlightSample | CheckAt.BeforeRead)

      // Dataset checks need every row, so they can't run on a pre-flight sample
      // (a sample can show duplicates exist, never that none do). These two
      // share a timing set, so they're grouped. OnDemand also lets
      // `flowthru check --env …` audit the upstream file between runs.
      .Checks(at: CheckAt.PreFlightFull | CheckAt.BeforeRead | CheckAt.OnDemand, group: g => g
        .Check(condition: r => r.DuplicateValues(c => c.Id).MustBe(0), label: "ids should be unique")

        // Upstream has two blank iata_approved values in ~10k rows, and the
        // preprocessing step reads blank as `false`. Tolerated, but bounded: if
        // blanks become common, that silent default stops being harmless.
        .Check(
          condition: r => r.InvalidValues(c => c.IataApproved, validValues: ["t", "f"])
            .MustBeLessOrEqualTo(0.1, unit: CheckUnit.Percent),
          label: "iata flag should almost always be present"))
      .Bind(b => b.Csv().AtPath("_01_Raw/Datasets/companies.csv")));
#else
  // What compiles today: the same checks, each at its Auto timing.
  /// <summary>Raw company records.</summary>
  public IItem<IEnumerable<CompanySchema>> Companies =>
    Declare(Item.Of<IEnumerable<CompanySchema>>("Companies")
      .CheckEach(condition: c => c.CompanyRating.Length == 0 || Percent.IsMatch(c.CompanyRating),
        label: "rating should be a percentage or blank")
      .Check(condition: r => r.DuplicateValues(c => c.Id).MustBe(0), label: "ids should be unique")
      .Check(
        condition: r => r.InvalidValues(c => c.IataApproved, validValues: ["t", "f"])
          .MustBeLessOrEqualTo(0.1, unit: CheckUnit.Percent),
        label: "iata flag should almost always be present")
      .Bind(b => b.Csv().AtPath("_01_Raw/Datasets/companies.csv")));
#endif

  // Reviews and Shuttles leave timing to Auto. For an item no flow writes,
  // Auto means pre-flight (sample for row checks, full for dataset checks)
  // plus BeforeRead.
  /// <summary>Raw shuttle review records.</summary>
  public IItem<IEnumerable<ReviewSchema>> Reviews =>
    Declare(Item.Of<IEnumerable<ReviewSchema>>("Reviews")
#if FLOWTHRU_PROTOTYPE_ILLUSTRATION // .Constrain on the anchor: no ticket yet
      .Constrain(t => t with { CanWrite = false })
#endif
      .Check(condition: r => r.RowCount().MustBeGreaterThan(0), label: "should not be empty")
      .Bind(b => b.Csv().AtPath("_01_Raw/Datasets/reviews.csv")));

  /// <summary>Raw shuttle records. Stored as Excel, but tested with CSV fixtures.</summary>
  public IItem<IEnumerable<ShuttleSchema>> Shuttles =>
    Declare(Item.Of<IEnumerable<ShuttleSchema>>("Shuttles")
#if FLOWTHRU_PROTOTYPE_ILLUSTRATION // .Constrain on the anchor: no ticket yet
      .Constrain(t => t with { CanWrite = false })
#endif
      .Check(condition: r => r.DuplicateValues(s => s.Id).MustBe(0), label: "ids should be unique")
      .Bind(b => b.Excel().AtPath("_01_Raw/Datasets/shuttles.xlsx").WithSheet("Sheet1")));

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
  //
  // Checks are named by their exact message. There are no generated symbols.
  //   - Test run: FUnit knows every check registered on the item, so a message
  //     that matches none fails the test with "did you mean …?".
  //   - Build (planned): an analyzer flags unknown messages earlier. Attribute arguments
  //     are constants, so it also finds checks that no test ever fails.
  //   - Rewording (planned): when a check's message changes, a code fix updates the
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
        Is.EqualTo(new[] { "3888" }));

    [CsvFixture("Fixtures/companies_malformed_rating.csv")]
    [Fails(label: "rating should be a percentage or blank")]
    public void MalformedRating_FailsPercentCheck() { }

    [CsvFixture("Fixtures/companies_blank_iata.csv")]
    [Fails(label: "iata flag should almost always be present")]
    public void ManyBlankIataFlags_FailsTolerance() { }

    // Built-in checks are named the same way, through framework constants. With
    // a missing column, the schema check fails, and every check that depends on
    // loading rows is skipped rather than failed.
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
      var report = Evaluate(Samples.Of(new CompanySchema
      {
        Id = "C1", CompanyRating = "", IataApproved = "t", CompanyLocation = "Mars",
      }));

      Assert.That(report.Passed(label: "rating should be a percentage or blank"));
    }
  }

  // Shuttles is bound to an Excel workbook, but its checks
  // don't care about format. A CSV fixture tests them just as well and stays
  // diffable in review. An analyzer (planned) checks that CSV can represent
  // ShuttleSchema (flat row type: yes); a nested schema would be a build error.
  [FUnitItemTests(nameof(Shuttles))]
  public class ShuttlesTests : FUnitCatalogContext
  {
    [CsvFixture("Fixtures/shuttles_duplicate_id.csv")]
    [Fails(label: "ids should be unique")]
    public void DuplicateId_FailsUniqueness() { }
  }
#endif
}
