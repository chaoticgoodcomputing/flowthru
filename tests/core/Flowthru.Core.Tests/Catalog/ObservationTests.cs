using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;
using Flowthru.Data.Storage;

namespace Flowthru.Core.Tests.Catalog;

/// <summary>
/// ADR 0017: an item's observations compute values with plain LINQ over its
/// rows (or its value) and never pass, fail or block anything.
/// </summary>
[TestFixture]
[Category("Catalog")]
public class ObservationTests
{
  public sealed record Company(string Id, decimal Rating, bool Iata, string Location);

  public sealed record Metrics(decimal R2Score);

  private static readonly Company[] Rows =
  [
    new("C1", 0.38m, false, "Mars"),
    new("C2", 1.0m, true, "Moon"),
    new("C3", 0.9m, false, "Mars"),
  ];

  [Test]
  public void RowItem_ObservesPlainLinqOverItsRows()
  {
    var companies = Item.Of<IEnumerable<Company>>("Companies")
      .Observe(metric: rows => rows.Average(c => c.Rating), label: "mean rating")
      .Observe(
        metric: rows => rows.GroupBy(c => c.Iata).ToDictionary(g => g.Key, g => g.Count()),
        label: "rows by iata approval"
      )
      .Observe(metric: rows => rows.CountBy(c => c.Location), label: "rows per location");

    var report = companies.Observations.Evaluate("Companies", Rows);

    Assert.That(report.Observed<decimal>(label: "mean rating"), Is.EqualTo(0.76m));
    Assert.That(
      report.Observed<Dictionary<bool, int>>(label: "rows by iata approval"),
      Is.EquivalentTo(new Dictionary<bool, int> { [false] = 2, [true] = 1 })
    );
    // A deferred LINQ result is materialized when it's observed.
    Assert.That(
      report.Observed<IEnumerable<KeyValuePair<string, int>>>(label: "rows per location"),
      Is.EqualTo(new[] { KeyValuePair.Create("Mars", 2), KeyValuePair.Create("Moon", 1) })
    );
  }

  public sealed class ObservedCatalog : CatalogAbstract
  {
    public IItem<Metrics> ModelMetrics =>
      Declare(Item.Of<Metrics>("ModelMetrics").Observe(metric: m => m.R2Score, label: "r2 score"));
  }

  [Test]
  public void AnInspectionCappedItem_StillHasItsObservations()
  {
    // `flowthru check` skips an item whose wrapper reports no observations.
    var capped = new ObservedCatalog().ModelMetrics.WithMaxInspectionLevel(InspectionLevel.Shallow);

    Assert.That(((ICheckedItem)capped).HasObservations, Is.True);
  }

  [Test]
  public void SingleValueItem_ObservesTheValue()
  {
    var metrics = Item.Of<Metrics>("ModelMetrics")
      .Observe(metric: m => m.R2Score, label: "r2 score");

    var report = metrics.Observations.Evaluate("ModelMetrics", new Metrics(0.4m));

    Assert.That(report.Observed<decimal>(label: "r2 score"), Is.EqualTo(0.4m));
  }

  [Test]
  public void ObservationsAreNotChecks()
  {
    var companies = Item.Of<IEnumerable<Company>>("Companies")
      .CheckEach(condition: c => c.Rating >= 0m, label: "rating should not be negative")
      .Observe(metric: rows => rows.Count(), label: "row count");

    Assert.That(
      companies.Checks.Select(c => c.Label),
      Is.EqualTo(new[] { "rating should not be negative" })
    );
    Assert.That(companies.Observations.Select(o => o.Label), Is.EqualTo(new[] { "row count" }));
  }

  [Test]
  public void AThrowingMetric_RecordsWhyInsteadOfAValue()
  {
    var companies = Item.Of<IEnumerable<Company>>("Companies")
      .Observe(
        metric: rows => rows.Where(c => c.Rating > 5m).Average(c => c.Rating),
        label: "mean high rating"
      )
      .Observe(metric: rows => rows.Count(), label: "row count");

    var report = companies.Observations.Evaluate("Companies", Rows);

    Assert.That(report.Observed<int>(label: "row count"), Is.EqualTo(3));
    Assert.That(report.Observations[0].Error, Does.Contain("Sequence contains no elements"));
    Assert.That(
      () => report.Observed<decimal>(label: "mean high rating"),
      Throws.InvalidOperationException.With.Message.Contains("mean high rating")
    );
  }

  [Test]
  public void AnUnknownLabel_SuggestsTheClosestObservation()
  {
    var report = Item.Of<IEnumerable<Company>>("Companies")
      .Observe(metric: rows => rows.Average(c => c.Rating), label: "mean rating")
      .Observations.Evaluate("Companies", Rows);

    Assert.That(
      () => report.Observed<decimal>(label: "mean ratings"),
      Throws.TypeOf<KeyNotFoundException>().With.Message.Contains("did you mean \"mean rating\"")
    );
  }

  [Test]
  public void ObservationLabels_AreUniquePerItem()
  {
    var companies = Item.Of<IEnumerable<Company>>("Companies")
      .Observe(metric: rows => rows.Count(), label: "row count");

    Assert.That(
      () => companies.Observe(metric: rows => rows.LongCount(), label: "row count"),
      Throws.ArgumentException
    );
  }

  [Test]
  public void ObservationsSurviveBind()
  {
    var companies = Item.Of<IEnumerable<Company>>("Companies")
      .Observe(metric: rows => rows.Count(), label: "row count")
      .Bind(b => b.Memory());

    Assert.That(companies.Observations, Has.Count.EqualTo(1));
  }

  [Test]
  public void AutoTimings_DescribeStoredData()
  {
    var traits = BindingTraits.Default;
    Assert.That(
      ObservationTimings.Resolve(CheckAt.Auto, new ItemRole.Unwritten(), traits).At,
      Is.EqualTo(CheckAt.BeforeRead | CheckAt.OnDemand)
    );
    Assert.That(
      ObservationTimings.Resolve(CheckAt.Auto, new ItemRole.Written(), traits).At,
      Is.EqualTo(CheckAt.AfterWrite | CheckAt.OnDemand)
    );
    Assert.That(
      ObservationTimings.Resolve(CheckAt.Auto, new ItemRole.Memory(), BindingTraits.Memory).At,
      Is.EqualTo(CheckAt.BeforeWrite)
    );
    // An explicit set is narrowed like a check's: no sample, since a sample
    // doesn't describe the stored data.
    Assert.That(
      ObservationTimings
        .Resolve(CheckAt.PreFlightSample | CheckAt.OnDemand, new ItemRole.Unwritten(), traits)
        .At,
      Is.EqualTo(CheckAt.OnDemand)
    );
  }

  // ── How a value prints in run logs and flowthru check ────────────────────

  private static string Display(Func<IEnumerable<Company>, object?> metric) =>
    Item.Of<IEnumerable<Company>>("Companies")
      .Observe(metric: metric, label: "value")
      .Observations.Evaluate("Companies", Rows)
      .Observations.Single()
      .Display;

  [Test]
  public void KeyValuePairs_PrintAsKeyThenValue_LikeADR0017()
  {
    Assert.That(Display(rows => rows.CountBy(c => c.Location)), Is.EqualTo("Mars 2, Moon 1"));
  }

  [Test]
  public void ADictionary_PrintsAsKeyThenValue()
  {
    Assert.That(
      Display(rows => rows.GroupBy(c => c.Iata).ToDictionary(g => g.Key, g => g.Count())),
      Is.EqualTo("False 2, True 1")
    );
  }

  [Test]
  public void TwoFieldRows_PrintAsTheirFieldsInOrder()
  {
    Assert.That(
      Display(rows => rows.GroupBy(c => c.Location).Select(g => new { g.Key, Rows = g.Count() })),
      Is.EqualTo("Mars 2, Moon 1")
    );
  }

  [Test]
  public void AListOfScalars_PrintsCommaSeparated_StringsWithoutQuotes()
  {
    Assert.That(Display(rows => rows.Select(c => c.Location).Distinct()), Is.EqualTo("Mars, Moon"));
    Assert.That(Display(rows => rows.Select(c => c.Rating)), Is.EqualTo("0.38, 1.0, 0.9"));
  }

  [Test]
  public void ScalarsAndStrings_PrintAsIs()
  {
    Assert.That(Display(rows => rows.Average(c => c.Rating)), Is.EqualTo("0.76"));
    Assert.That(Display(rows => rows.First().Location), Is.EqualTo("Mars"));
  }

  [Test]
  public void NestedAndEmptyValues_StayCompactJson()
  {
    Assert.That(Display(rows => rows.Where(_ => false).Select(c => c.Id)), Is.EqualTo("[]"));
    Assert.That(
      Display(rows =>
        rows.Take(1)
          .Select(c => new
          {
            c.Id,
            c.Location,
            c.Iata,
          })
      ),
      Is.EqualTo("""[{"Id":"C1","Location":"Mars","Iata":false}]""")
    );
  }

  [Test]
  public void TheCacheStillHoldsJson()
  {
    var result = Item.Of<IEnumerable<Company>>("Companies")
      .Observe(metric: rows => rows.CountBy(c => c.Location), label: "rows per location")
      .Observations.Evaluate("Companies", Rows)
      .Observations.Single();

    Assert.That(result.Json, Is.EqualTo("""[{"Key":"Mars","Value":2},{"Key":"Moon","Value":1}]"""));
  }
}
