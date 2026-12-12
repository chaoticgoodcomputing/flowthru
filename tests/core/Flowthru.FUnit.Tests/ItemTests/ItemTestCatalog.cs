using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;
using Flowthru.Data.Schema;
using Flowthru.Step.Testing;

namespace Flowthru.FUnit.Tests.ItemTests;

[FlowthruSchema]
public partial record Company
{
  [SerializedLabel("id")]
  public required string Id { get; init; }

  [SerializedLabel("rating")]
  public required decimal Rating { get; init; }
}

[FlowthruSchema]
public partial record Settings
{
  [SerializedLabel("batch_size")]
  public required int BatchSize { get; init; }
}

/// <summary>
/// A catalog whose item tests run through the generated NUnit runners, as a
/// Catalog Developer's would. The production bindings point at
/// files that don't exist: item tests must never read them.
/// </summary>
public partial class ItemTestCatalog : CatalogAbstract
{
  public const string RatingInRange = "rating should be between 0 and 1";
  public const string IdsUnique = "ids should be unique";
  public const string MaxRating = "max rating";

  public IItem<IEnumerable<Company>> Companies =>
    Declare(
      Item.Of<IEnumerable<Company>>("Companies")
        .CheckConformsToSchema()
        .CheckEveryRowDeserializes()
        .CheckEach(condition: c => c.Rating is >= 0m and <= 1m, label: RatingInRange)
        .Check(condition: r => r.DuplicateValues(c => c.Id).MustBe(0), label: IdsUnique)
        .Observe(metric: rows => rows.Max(c => c.Rating), label: MaxRating)
        .Bind(b => b.Json().AtPath("/nonexistent/production/companies.json"))
    );

  /// <summary>
  /// Companies' checks, opted out of the default "should exist": item tests
  /// run no built-in.
  /// </summary>
  public IItem<IEnumerable<Company>> BareCompanies =>
    Declare(
      Item.Of<IEnumerable<Company>>("BareCompanies")
        .WithoutCheckExists()
        .CheckEach(condition: c => c.Rating is >= 0m and <= 1m, label: RatingInRange)
        .Bind(b => b.Json().AtPath("/nonexistent/production/bare_companies.json"))
    );

  public IItem<Settings> RunSettings =>
    Declare(
      Item.Of<Settings>("RunSettings")
        .Check(condition: s => s.BatchSize > 0, label: "batch size should be positive")
        .Observe(metric: s => s.BatchSize, label: "batch size")
        .Bind(b => b.Json().AtPath("/nonexistent/production/settings.json"))
    );

#if FUNIT_ENABLED
  [FUnitItemTests(nameof(Companies))]
  public class CompaniesTests : FUnitCatalogContext
  {
    [JsonFixture("Fixtures/companies_typical.json")]
    public void Typical_PassesEveryCheck() { }

    // Observations are values, asserted in the body by label.
    [JsonFixture("Fixtures/companies_typical.json")]
    public void Typical_MaxRating(ItemReport<Company> report) =>
      Assert.That(report.Observed<decimal>(label: MaxRating), Is.EqualTo(0.9m));

    [JsonFixture("Fixtures/companies_duplicate_id.json")]
    [Fails(label: IdsUnique)]
    public void DuplicateId_FailsUniqueness(ItemReport<Company> report) =>
      Assert.That(
        report[label: IdsUnique].Offenders.Select(c => c.Id).Distinct(),
        Is.EqualTo(new[] { "C2" })
      );

    [JsonFixture("Fixtures/companies_full_rating.json")]
    [Passes(label: RatingInRange)]
    public void FullRating_IsAtTheInclusiveBound() { }

    [JsonFixture("Fixtures/companies_rating_over_one.json")]
    [JsonFixture("Fixtures/companies_negative_rating.json")]
    [Fails(label: RatingInRange)]
    public void OutOfRangeRating_FailsTheRangeCheck(ItemReport<Company> report) =>
      Assert.That(report[label: RatingInRange].Offenders, Has.Count.EqualTo(1));

    [JsonFixture("Fixtures/companies_missing_rating.json")]
    [Fails(label: BuiltinChecks.EveryRowShouldDeserialize)]
    [Skips(label: RatingInRange)]
    [Skips(label: IdsUnique)]
    public void MissingRequiredField_FailsDeserialization() { }

    [JsonFixture("Fixtures/no_such_fixture.json")]
    [Fails(label: BuiltinChecks.ShouldExist)]
    [Skips(label: BuiltinChecks.ShouldConformToSchema)]
    public void MissingFixtureFile_FailsExistence() { }

    // The item is stored as JSON; a CSV fixture tests its checks just as well.
    [CsvFixture("Fixtures/companies_duplicate_id.csv")]
    [Fails(label: IdsUnique)]
    public void CsvFixture_DuplicateId_FailsUniqueness() { }

    [CsvFixture("Fixtures/companies_missing_rating_column.csv")]
    [Fails(label: BuiltinChecks.ShouldConformToSchema)]
    [Skips(label: BuiltinChecks.EveryRowShouldDeserialize)]
    [Skips(label: IdsUnique)]
    public void CsvFixture_MissingColumn_FailsSchemaConformance() { }

    [FUnitItemTest]
    public void InMemoryRows_AreEvaluated()
    {
      var report = Evaluate(Samples.Of(new Company { Id = "C1", Rating = 2m }));

      Assert.That(report.FailedOnly(label: RatingInRange), Is.True);
      Assert.That(report.Observed<decimal>(label: MaxRating), Is.EqualTo(2m));
    }

    [FUnitItemTest]
    public void FixtureRows_CanBeAppendedToAndChanged()
    {
      var rows = Samples
        .FromFixture<Company>(new JsonFixtureAttribute("Fixtures/companies_typical.json"))
        .Append(new Company { Id = "C9", Rating = 0.1m })
        .Change(c => c.Id == "C2", c => c with { Id = "C1" });

      var report = Evaluate(rows);

      Assert.That(rows.Select(c => c.Id), Is.EqualTo(new[] { "C1", "C1", "C3", "C9" }));
      Assert.That(report.FailedOnly(label: IdsUnique), Is.True);
    }

    [FUnitItemTest]
    public void GeneratedRows_TestVolume()
    {
      var report = Evaluate(
        Samples.Generate(500, i => new Company { Id = $"C{i}", Rating = 0.5m })
      );

      Assert.That(report.Failures, Is.Empty);
      Assert.That(report.Passed(label: IdsUnique), Is.True);
    }
  }

  [FUnitItemTests(nameof(BareCompanies))]
  public class BareCompaniesTests : FUnitCatalogContext
  {
    [JsonFixture("Fixtures/companies_typical.json")]
    public void Typical_ReportsOnlyTheDeclaredCheck(ItemReport<Company> report) =>
      Assert.That(report.Results.Select(r => r.Label), Is.EqualTo(new[] { RatingInRange }));

    // No built-in to fail: a fixture that doesn't load fails the test unless
    // it declares [FailsToLoad]. Its checks didn't run, so they're skipped.
    [JsonFixture("Fixtures/no_such_fixture.json")]
    [FailsToLoad]
    public void MissingFixtureFile_FailsToLoad(ItemReport<Company> report) =>
      Assert.That(report.Skipped(label: RatingInRange), Is.True);

    [JsonFixture("Fixtures/companies_malformed.json")]
    [FailsToLoad]
    public void MalformedFixture_FailsToLoad(ItemReport<Company> report) =>
      Assert.That(report.LoadError, Is.Not.Null);

    [CsvFixture("Fixtures/companies_missing_rating_column.csv")]
    [FailsToLoad(messageContaining: "rating")]
    public void MissingColumn_FailsToLoad() { }
  }

  [FUnitItemTests(nameof(RunSettings))]
  public class RunSettingsTests : FUnitCatalogContext
  {
    [FUnitItemTest]
    public void ZeroBatchSize_FailsTheCheck() =>
      Assert.That(
        EvaluateValue(new Settings { BatchSize = 0 })
          .Failed(label: "batch size should be positive"),
        Is.True
      );

    [FUnitItemTest]
    public void TheValue_IsObserved() =>
      Assert.That(
        EvaluateValue(new Settings { BatchSize = 64 }).Observed<int>(label: "batch size"),
        Is.EqualTo(64)
      );
  }
#endif
}
