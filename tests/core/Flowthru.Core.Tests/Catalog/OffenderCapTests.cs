using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;

namespace Flowthru.Core.Tests.Catalog;

/// <summary>
/// A dataset metric's fold keeps its count exact but retains at most
/// <see cref="MetricTally.MaxOffenders"/> offending rows, so a tolerant check
/// over a large stream doesn't hold every counted row in memory.
/// </summary>
[TestFixture]
public class OffenderCapTests
{
  private sealed record Row(int Id, string? Flag);

  private const int Rows = 100_000;

  private static IEnumerable<Row> Stream(Func<int, Row> row)
  {
    for (var i = 0; i < Rows; i++)
      yield return row(i);
  }

  private static DatasetCheck<Row> Check(
    Func<DatasetMetrics<Row>, DatasetCondition<Row>> condition
  ) =>
    new(condition, label: "tolerant", id: null, CheckSeverity.Error, conditionSource: "tolerant");

  [Test]
  public void ATolerantCountFold_KeepsTheCountExact_AndCapsWhatItRetains()
  {
    // Half the rows are invalid; the check tolerates up to 60%.
    var check = Check(r =>
      r.InvalidValues(x => x.Flag, validValues: ["t"])
        .MustBeLessOrEqualTo(60, unit: CheckUnit.Percent)
    );
    var fold = check.Begin();
    foreach (var row in Stream(i => new Row(i, i % 2 == 0 ? "t" : "f")))
      fold.Add(row);

    var tally = fold.Settle();

    Assert.That(tally.Value, Is.EqualTo(Rows / 2));
    Assert.That(tally.Rows, Is.EqualTo(Rows));
    Assert.That(tally.Counted, Has.Count.EqualTo(MetricTally.MaxOffenders));
    Assert.That(check.Settle(fold).Passed, Is.True);
  }

  [Test]
  public void AFailedCountFold_ReportsTheFirstOffenders_InInputOrder()
  {
    var check = Check(r => r.NullValues(x => x.Flag).MustBe(0));
    var fold = check.Begin();
    foreach (var row in Stream(i => new Row(i, i % 3 == 0 ? null : "t")))
      fold.Add(row);

    var result = new CheckResult<Row>(check.Settle(fold));

    Assert.That(result.Failed, Is.True);
    Assert.That(result.Detail, Does.StartWith($"nullValues is {(Rows + 2) / 3};"));
    Assert.That(
      result.Offenders.Select(r => r.Id),
      Is.EqualTo(Enumerable.Range(0, MetricTally.MaxOffenders).Select(i => i * 3))
    );
  }

  [Test]
  public void ATolerantDuplicateFold_KeepsTheCountExact_AndCapsWhatItRetains()
  {
    // Every id appears twice: 50,000 rows repeat an earlier one.
    var check = Check(r =>
      r.DuplicateValues(x => x.Id).MustBeLessOrEqualTo(60, unit: CheckUnit.Percent)
    );
    var fold = check.Begin();
    foreach (var row in Stream(i => new Row(i / 2, "t")))
      fold.Add(row);

    var tally = fold.Settle();

    Assert.That(tally.Value, Is.EqualTo(Rows / 2));
    Assert.That(tally.Counted, Has.Count.EqualTo(MetricTally.MaxOffenders));
    Assert.That(
      tally.Counted.Cast<Row>().Select(r => r.Id),
      Is.EqualTo(Enumerable.Range(0, MetricTally.MaxOffenders / 2).SelectMany(i => new[] { i, i })),
      "every row of a repeating group, in input order"
    );
  }
}
