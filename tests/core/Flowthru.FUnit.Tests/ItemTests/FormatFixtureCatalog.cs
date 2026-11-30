using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;
using Flowthru.Data.Schema;
using Flowthru.Step.Testing;

namespace Flowthru.FUnit.Tests.ItemTests;

[FlowthruSchema]
public partial record RunLimits
{
  public required int BatchSize { get; init; }
}

/// <summary>
/// Item tests whose fixtures are Excel, Parquet and XML files (ADR 0015): each
/// format extension's fixture attribute binds the item to its file for the
/// test, whatever the item is stored as.
/// </summary>
public partial class FormatFixtureCatalog : CatalogAbstract
{
  public const string RatingInRange = "rating should be between 0 and 1";
  public const string IdsUnique = "ids should be unique";
  public const string BatchSizePositive = "batch size should be positive";

  public IItem<IEnumerable<Company>> Companies =>
    Declare(
      Item.Of<IEnumerable<Company>>("Companies")
        .CheckExists()
        .CheckEach(condition: c => c.Rating is >= 0m and <= 1m, label: RatingInRange)
        .Check(condition: r => r.DuplicateValues(c => c.Id).MustBe(0), label: IdsUnique)
        .Bind(b => b.Json().AtPath("/nonexistent/production/companies.json"))
    );

  public IItem<RunLimits> Limits =>
    Declare(
      Item.Of<RunLimits>("Limits")
        .Check(condition: s => s.BatchSize > 0, label: BatchSizePositive)
        .Bind(b => b.Json().AtPath("/nonexistent/production/limits.json"))
    );

#if FUNIT_ENABLED
  [FUnitItemTests(nameof(Companies))]
  public class CompaniesTests : FUnitCatalogContext
  {
    [ExcelFixture("Fixtures/companies_typical.xlsx", Sheet = "Companies")]
    public void Excel_Typical_PassesEveryCheck() { }

    [ExcelFixture("Fixtures/companies_duplicate_id.xlsx", Sheet = "Companies")]
    [Fails(label: IdsUnique)]
    public void Excel_DuplicateId_FailsUniqueness() { }

    [ParquetFixture("Fixtures/companies_typical.parquet")]
    public void Parquet_Typical_PassesEveryCheck() { }

    [ParquetFixture("Fixtures/companies_rating_over_one.parquet")]
    [Fails(label: RatingInRange)]
    public void Parquet_RatingOverOne_FailsTheRangeCheck(ItemReport<Company> report) =>
      Assert.That(
        report[label: RatingInRange].Offenders.Select(c => c.Id),
        Is.EqualTo(new[] { "C2" })
      );

    [ParquetFixture("Fixtures/no_such_fixture.parquet")]
    [Fails(label: BuiltinChecks.ShouldExist)]
    [Skips(label: RatingInRange)]
    [Skips(label: IdsUnique)]
    public void Parquet_MissingFixtureFile_FailsExistence() { }
  }

  [FUnitItemTests(nameof(Limits))]
  public class LimitsTests : FUnitCatalogContext
  {
    [XmlFixture("Fixtures/limits_typical.xml")]
    public void Xml_Typical_PassesTheCheck(ItemReport report) =>
      Assert.That(report.Passed(label: BatchSizePositive), Is.True);

    [XmlFixture("Fixtures/limits_zero_batch.xml")]
    [Fails(label: BatchSizePositive)]
    public void Xml_ZeroBatchSize_FailsTheCheck() { }
  }
#endif
}

/// <summary>
/// Fixture bindings read each format's <see cref="FixtureHoldsAttribute"/>, so
/// an item the format can't hold is refused when the binding is built.
/// </summary>
[TestFixture]
public class FormatFixtureBindingTests
{
  [Test]
  public void AnExcelFixture_HoldsRowsOfAFlatSchema_Only() =>
    Assert.That(
      () => new ExcelFixtureAttribute("one.xlsx").CreateBinding<RunLimits>(),
      Throws
        .TypeOf<NotSupportedException>()
        .With.Message.EndsWith(": it holds rows, and the item holds a single RunLimits.")
    );

  [Test]
  public void AParquetFixture_HoldsRowsOfAFlatSchema_Only() =>
    Assert.That(
      () => new ParquetFixtureAttribute("one.parquet").CreateBinding<RunLimits>(),
      Throws
        .TypeOf<NotSupportedException>()
        .With.Message.EndsWith(": it holds rows, and the item holds a single RunLimits.")
    );

  [Test]
  public void AnXmlFixture_HoldsASingleValue_Only() =>
    Assert.That(
      () => new XmlFixtureAttribute("rows.xml").CreateBinding<IEnumerable<Company>>(),
      Throws
        .TypeOf<NotSupportedException>()
        .With.Message.EndsWith(": it holds a single value, and the item holds rows of Company.")
    );

  [Test]
  public void AnExcelFixture_DefaultsToTheSheetNamedSheet1() =>
    Assert.That(new ExcelFixtureAttribute("a.xlsx").Sheet, Is.EqualTo("Sheet1"));
}
