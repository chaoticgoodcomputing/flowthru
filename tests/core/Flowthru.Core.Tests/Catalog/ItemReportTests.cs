using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;

namespace Flowthru.Core.Tests.Catalog;

/// <summary>
/// ADR 0012: evaluating an item's checks yields an <see cref="ItemReport{TRow}"/>
/// that exposes each check's outcome and offenders by label.
/// </summary>
[TestFixture]
[Category("Catalog")]
public class ItemReportTests
{
  public sealed record Company(string Id, decimal Rating);

  public sealed record Metrics(decimal R2Score, decimal MeanError, decimal MaxError);

  private static readonly ItemAnchor<IEnumerable<Company>, SingleEnvironment> Companies = Item.Of<
    IEnumerable<Company>
  >("Companies")
    .CheckEach(condition: c => c.Rating >= 0m, label: "rating should not be negative")
    .CheckEach(condition: c => c.Id.Length > 0, label: "id should not be blank");

  [Test]
  public void ANullSingleValue_IsJudgedByItsChecks()
  {
    // A single-value item of a nullable type: null is a value its checks judge.
    var metrics = Item.Of<Metrics>("Metrics")
      .Check(condition: m => m is not null, label: "metrics should be present")
      .Check(condition: m => m is null || m.R2Score <= 1m, label: "r2 score should be at most 1");

    var report = metrics.Checks.Evaluate("Metrics", null!);

    Assert.That(report.Failed("metrics should be present"), Is.True);
    Assert.That(report.Passed("r2 score should be at most 1"), Is.True);
  }

  [Test]
  public void ANullRowValue_HasNoRows()
  {
    var companies = Companies.Check(
      condition: r => r.RowCount().MustBeGreaterThan(0),
      label: "should not be empty"
    );

    var report = companies.Checks.Evaluate("Companies", null!);

    Assert.That(report.Passed("rating should not be negative"), Is.True);
    Assert.That(report.Failed("should not be empty"), Is.True);
  }

  [Test]
  public void RowCheck_ReportsTheOffendingRowsInOrder()
  {
    var rows = new[]
    {
      new Company("C1", 0.5m),
      new Company("C2", -1m),
      new Company("C3", 0.2m),
      new Company("C4", -0.1m),
    };

    var report = Companies.Checks.EvaluateRows("Companies", rows);

    var rating = report[label: "rating should not be negative"];
    Assert.That(rating.Outcome, Is.EqualTo(CheckOutcome.Failed));
    Assert.That(rating.Offenders.Select(c => c.Id), Is.EqualTo(new[] { "C2", "C4" }));
    Assert.That(rating.Detail, Is.EqualTo("2 of 4 rows fail"));
    Assert.That(report.Passed(label: "id should not be blank"), Is.True);
    Assert.That(report.FailedOnly(label: "rating should not be negative"), Is.True);
  }

  [Test]
  public void PassingChecks_HaveNoOffendersOrDetail()
  {
    var report = Companies.Checks.EvaluateRows("Companies", [new Company("C1", 1m)]);

    Assert.That(report.Failures, Is.Empty);
    Assert.That(report[label: "rating should not be negative"].Offenders, Is.Empty);
    Assert.That(report[label: "rating should not be negative"].Detail, Is.Null);
  }

  [Test]
  public void ValueCheck_ReportsTheValueAsTheOffender()
  {
    var metrics = Item.Of<Metrics>("ModelMetrics")
      .Check(condition: m => m.MeanError >= 0m, label: "mean error should not be negative")
      .Check(
        condition: m => m.MaxError >= m.MeanError,
        label: "max error should be at least the mean error"
      )
      .Check(condition: m => m.R2Score <= 1m, label: "r2 score should be at most 1");
    var value = new Metrics(R2Score: 0.4m, MeanError: 10m, MaxError: 2m);

    var report = metrics.Checks.EvaluateValue("ModelMetrics", value);

    Assert.That(report.FailedOnly(label: "max error should be at least the mean error"), Is.True);
    Assert.That(
      report[label: "max error should be at least the mean error"].Offenders,
      Is.EqualTo(new[] { value })
    );
  }

  [Test]
  public void ValueCheck_OnAValueTypeItem_JudgesTheValueItself()
  {
    var count = Item.Of<int>("Count")
      .Check(condition: n => n == 42, label: "count should be the answer");

    var report = count.Checks.EvaluateValue("Count", 42);

    Assert.That(report.Passed(label: "count should be the answer"), Is.True);
  }

  [Test]
  public void Report_GroupsFailuresBySeverity()
  {
    var metrics = Item.Of<Metrics>("ModelMetrics")
      .Check(condition: m => false, label: "an error should fail")
      .Check(condition: m => false, label: "a warning should fail", severity: CheckSeverity.Warn)
      .Check(condition: m => false, label: "info should fail", severity: CheckSeverity.Info);

    var report = metrics.Checks.EvaluateValue("ModelMetrics", new Metrics(0m, 0m, 0m));

    Assert.That(report.Failures, Has.Count.EqualTo(3));
    Assert.That(report.Errors.Select(r => r.Label), Is.EqualTo(new[] { "an error should fail" }));
    Assert.That(
      report.Warnings.Select(r => r.Label),
      Is.EqualTo(new[] { "a warning should fail" })
    );
  }

  [Test]
  public void UnknownLabel_NamesTheItemsChecks()
  {
    var report = Companies.Checks.EvaluateRows("Companies", []);

    var error = Assert.Throws<KeyNotFoundException>(
      () => _ = report[label: "ids should be unique"]
    );
    Assert.That(
      error!.Message,
      Does.Contain("Companies").And.Contain("\"rating should not be negative\"")
    );
  }

  [Test]
  public void MistypedLabel_SuggestsTheClosestCheck()
  {
    var report = Companies.Checks.EvaluateRows("Companies", []);

    var error = Assert.Throws<KeyNotFoundException>(
      () => _ = report[label: "rating shuold not be negative"]
    );
    Assert.That(error!.Message, Does.Contain("did you mean \"rating should not be negative\"?"));
  }

  [Test]
  public void UnrelatedLabel_SuggestsNothing()
  {
    var report = Companies.Checks.EvaluateRows("Companies", []);

    var error = Assert.Throws<KeyNotFoundException>(
      () => _ = report[label: "passenger capacity should be positive"]
    );
    Assert.That(error!.Message, Does.Not.Contain("did you mean"));
  }

  [Test]
  public void Conditions_CannotChangeWhatLaterChecksSee()
  {
    // A condition can only derive new records with `with`; the rows the next
    // check reads are the rows that were loaded, in a read-only snapshot.
    var anchor = Item.Of<IEnumerable<Company>>("Companies")
      .CheckEach(
        condition: c => (c with { Rating = -1m }).Rating < 0m,
        label: "a derived copy should be negative"
      )
      .CheckEach(condition: c => c.Rating >= 0m, label: "rating should not be negative")
      .Check(condition: r => r.RowCount().MustBe(1), label: "should hold one row");

    var report = anchor.Checks.Evaluate(
      "Companies",
      new List<Company> { new("C1", 0.5m) },
      out var checkedRows
    );

    Assert.That(report.Failures, Is.Empty);
    Assert.That(checkedRows, Is.InstanceOf<IList<Company>>());
    Assert.That(((IList<Company>)checkedRows).IsReadOnly, Is.True);
  }

  [Test]
  public void LazyRows_AreEnumeratedOnce()
  {
    var enumerations = 0;
    IEnumerable<Company> Rows()
    {
      enumerations++;
      yield return new Company("C1", 1m);
    }

    Companies.Checks.EvaluateRows("Companies", Rows());

    Assert.That(enumerations, Is.EqualTo(1));
  }

  [Test]
  public void EveryCheck_IsFedFromOnePassOverTheRows()
  {
    var seen = new List<string>();
    var anchor = Item.Of<IEnumerable<Company>>("Companies")
      .CheckEach(
        condition: c =>
        {
          seen.Add($"a:{c.Id}");
          return true;
        },
        label: "first should hold"
      )
      .CheckEach(
        condition: c =>
        {
          seen.Add($"b:{c.Id}");
          return true;
        },
        label: "second should hold"
      );

    anchor.Checks.EvaluateRows("Companies", [new Company("C1", 1m), new Company("C2", 1m)]);

    Assert.That(seen, Is.EqualTo(new[] { "a:C1", "b:C1", "a:C2", "b:C2" }));
  }
}
