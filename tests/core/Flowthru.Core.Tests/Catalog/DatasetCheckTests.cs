using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;

namespace Flowthru.Core.Tests.Catalog;

/// <summary>
/// ADR 0012: a row item's <c>.Check</c> checks the whole dataset through the
/// ODCS-named metric builder, and every metric is a fold over the rows.
/// </summary>
[TestFixture]
[Category("Catalog")]
public class DatasetCheckTests
{
  public sealed record Company(string Id, string? IataApproved);

  private static ItemReport<Company> Evaluate(
    ItemAnchor<IEnumerable<Company>, SingleEnvironment> anchor,
    params Company[] rows
  ) => anchor.Checks.EvaluateRows("Companies", rows);

  [Test]
  public void DuplicateValues_ReportsEveryRowThatSharesAValue()
  {
    var anchor = Item.Of<IEnumerable<Company>>("Companies")
      .Check(condition: r => r.DuplicateValues(c => c.Id).MustBe(0), label: "ids should be unique");

    var report = Evaluate(
      anchor,
      new Company("C1", "t"),
      new Company("C2", "t"),
      new Company("C1", "f"),
      new Company("C3", "t")
    );

    var unique = report[label: "ids should be unique"];
    Assert.That(unique.Failed, Is.True);
    Assert.That(
      unique.Offenders,
      Is.EqualTo(new[] { new Company("C1", "t"), new Company("C1", "f") })
    );
    Assert.That(unique.ConditionSource, Is.EqualTo("r => r.DuplicateValues(c => c.Id).MustBe(0)"));
  }

  [Test]
  public void InvalidValues_InPercent_ToleratesARareBlank()
  {
    var anchor = Item.Of<IEnumerable<Company>>("Companies")
      .Check(
        condition: r =>
          r.InvalidValues(c => c.IataApproved, validValues: ["t", "f"])
            .MustBeLessOrEqualTo(0.1, unit: CheckUnit.Percent),
        label: "iata flag should almost always be present",
        severity: CheckSeverity.Warn
      );
    var rows = Enumerable
      .Range(0, 2000)
      .Select(i => new Company($"C{i}", i == 7 ? "" : "t"))
      .ToArray();

    var tolerated = anchor.Checks.EvaluateRows("Companies", rows);
    var tooMany = anchor.Checks.EvaluateRows(
      "Companies",
      rows.Take(500).Append(new Company("X", null))
    );

    Assert.That(tolerated.Passed(label: "iata flag should almost always be present"), Is.True);
    var failed = tooMany[label: "iata flag should almost always be present"];
    Assert.That(failed.Failed, Is.True);
    Assert.That(failed.Offenders.Select(c => c.Id), Is.EqualTo(new[] { "C7", "X" }));
    Assert.That(
      failed.Detail,
      Is.EqualTo("invalidValues is 0.3992% (2 of 501 rows); must be at most 0.1%")
    );
  }

  [Test]
  public void InvalidValues_WithAPattern_CountsValuesThatDontMatch()
  {
    var anchor = Item.Of<IEnumerable<Company>>("Companies")
      .Check(
        condition: r => r.InvalidValues(c => c.Id, pattern: "^C[0-9]+$").MustBe(0),
        label: "ids should look like C123"
      );

    var report = Evaluate(anchor, new Company("C1", "t"), new Company("X1", "t"));

    Assert.That(
      report[label: "ids should look like C123"].Offenders.Select(c => c.Id),
      Is.EqualTo(new[] { "X1" })
    );
  }

  [Test]
  public void RowCount_FailsWithNoOffenders()
  {
    var anchor = Item.Of<IEnumerable<Company>>("Companies")
      .Check(condition: r => r.RowCount().MustBeGreaterThan(0), label: "should not be empty");

    var report = Evaluate(anchor);

    var empty = report[label: "should not be empty"];
    Assert.That(empty.Failed, Is.True);
    Assert.That(empty.Offenders, Is.Empty);
    Assert.That(empty.Detail, Is.EqualTo("rowCount is 0; must be greater than 0"));
  }

  [Test]
  public void ToleratedDuplicates_PassWithoutOffenders()
  {
    var anchor = Item.Of<IEnumerable<Company>>("Companies")
      .Check(
        condition: r => r.DuplicateValues(c => c.Id).MustBeLessThan(2),
        label: "ids should rarely repeat"
      );

    var report = Evaluate(anchor, new Company("C1", "t"), new Company("C1", "f"));

    Assert.That(report[label: "ids should rarely repeat"].Passed, Is.True);
    Assert.That(report[label: "ids should rarely repeat"].Offenders, Is.Empty);
  }

  // ── Every metric is a fold: fed one streamed row at a time ─────────────

  private static IEnumerable<Company> Stream()
  {
    yield return new Company("C1", "t");
    yield return new Company("C2", null);
    yield return new Company("C1", "");
    yield return new Company("C3", "N/A");
    yield return new Company("C2", "f");
  }

  private static readonly (
    string Name,
    Func<DatasetMetrics<Company>, DatasetCondition<Company>> Condition,
    string Detail,
    string[] Offenders
  )[] Metrics =
  [
    ("rowCount", r => r.RowCount().MustBe(0), "rowCount is 5; must be 0", []),
    (
      "nullValues",
      r => r.NullValues(c => c.IataApproved).MustBe(0),
      "nullValues is 1; must be 0",
      ["C2"]
    ),
    (
      "missingValues",
      r => r.MissingValues(c => c.IataApproved, missingValues: ["", "N/A"]).MustBe(0),
      "missingValues is 3; must be 0",
      ["C2", "C1", "C3"]
    ),
    (
      "invalidValues",
      r => r.InvalidValues(c => c.IataApproved, validValues: ["t", "f"]).MustBe(0),
      "invalidValues is 3; must be 0",
      ["C2", "C1", "C3"]
    ),
    (
      "duplicateValues",
      r => r.DuplicateValues(c => c.Id).MustBe(0),
      "duplicateValues is 2; must be 0",
      ["C1", "C2", "C1", "C2"]
    ),
  ];

  [TestCaseSource(nameof(Metrics))]
  public void Metric_SettlesOverAStream(
    (
      string Name,
      Func<DatasetMetrics<Company>, DatasetCondition<Company>> Condition,
      string Detail,
      string[] Offenders
    ) metric
  )
  {
    var check = new DatasetCheck<Company>(
      metric.Condition,
      label: $"{metric.Name} should be zero",
      id: null,
      CheckSeverity.Error,
      conditionSource: metric.Name
    );

    var fold = check.Begin();
    foreach (var row in Stream())
      fold.Add(row);
    var result = new CheckResult<Company>(check.Settle(fold));

    Assert.That(result.Detail, Is.EqualTo(metric.Detail));
    Assert.That(result.Offenders.Select(c => c.Id), Is.EqualTo(metric.Offenders));
  }

  // ── Operators ───────────────────────────────────────────────────────────

  private static readonly (
    Func<DatasetMetric<Company>, DatasetCondition<Company>> Operator,
    bool PassesOnThree
  )[] Operators =
  [
    (m => m.MustBe(3), true),
    (m => m.MustBe(4), false),
    (m => m.MustNotBe(3), false),
    (m => m.MustNotBe(4), true),
    (m => m.MustBeGreaterThan(3), false),
    (m => m.MustBeGreaterThan(2), true),
    (m => m.MustBeGreaterOrEqualTo(3), true),
    (m => m.MustBeGreaterOrEqualTo(4), false),
    (m => m.MustBeLessThan(3), false),
    (m => m.MustBeLessThan(4), true),
    (m => m.MustBeLessOrEqualTo(3), true),
    (m => m.MustBeLessOrEqualTo(2), false),
    (m => m.MustBeBetween(3, 5), true),
    (m => m.MustBeBetween(4, 5), false),
    (m => m.MustNotBeBetween(1, 3), false),
    (m => m.MustNotBeBetween(4, 5), true),
    (m => m.MustBe(75, unit: CheckUnit.Percent), true),
    (m => m.MustBeLessThan(75, unit: CheckUnit.Percent), false),
  ];

  // Three of four rows have no iata flag: the metric is 3 rows, or 75%.
  [TestCaseSource(nameof(Operators))]
  public void Operator_JudgesTheMetric(
    (Func<DatasetMetric<Company>, DatasetCondition<Company>> Operator, bool PassesOnThree) op
  )
  {
    var anchor = Item.Of<IEnumerable<Company>>("Companies")
      .Check(
        condition: r => op.Operator(r.NullValues(c => c.IataApproved)),
        label: "null count should be judged"
      );

    var report = Evaluate(
      anchor,
      new Company("C1", null),
      new Company("C2", null),
      new Company("C3", null),
      new Company("C4", "t")
    );

    Assert.That(report.Results[0].Passed, Is.EqualTo(op.PassesOnThree));
  }
}
