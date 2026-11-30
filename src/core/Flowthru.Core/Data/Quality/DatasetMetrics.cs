using System.Globalization;
using System.Text.RegularExpressions;

namespace Flowthru.Data.Quality;

/// <summary>What a dataset check's threshold counts.</summary>
public enum CheckUnit
{
  /// <summary>The threshold is a number of rows.</summary>
  Rows = 0,

  /// <summary>
  /// The threshold is a percentage of the dataset's rows, from 0 to 100
  /// (ODCS <c>unit: percent</c>): <c>0.1</c> is one row in a thousand.
  /// </summary>
  Percent = 1,
}

/// <summary>
/// The metric builder a dataset check's condition receives:
/// <c>r =&gt; r.DuplicateValues(c =&gt; c.Id).MustBe(0)</c>. Metric names are the
/// ODCS v3 library metrics, and every metric is a fold over the rows, so a
/// dataset check can run on a stream (ADR 0012).
/// </summary>
/// <typeparam name="TRow">The row type of the item being checked.</typeparam>
public sealed class DatasetMetrics<TRow>
{
  private DatasetMetrics() { }

  /// <summary>The builder every dataset check's condition is called with.</summary>
  internal static DatasetMetrics<TRow> Builder { get; } = new();

  /// <summary>The number of rows (ODCS <c>rowCount</c>).</summary>
  public DatasetMetric<TRow> RowCount() =>
    new("rowCount", () => new CountFold<TRow>(_ => true, keepCounted: false));

  /// <summary>
  /// The number of rows whose <paramref name="property"/> is <c>null</c>
  /// (ODCS <c>nullValues</c>). A failure lists those rows.
  /// </summary>
  /// <param name="property">The column to measure.</param>
  public DatasetMetric<TRow> NullValues<TValue>(Func<TRow, TValue> property)
  {
    ArgumentNullException.ThrowIfNull(property);
    return new("nullValues", () => new CountFold<TRow>(row => property(row) is null));
  }

  /// <summary>
  /// The number of rows whose <paramref name="property"/> is missing: <c>null</c>,
  /// or one of <paramref name="missingValues"/> such as <c>""</c> or <c>"N/A"</c>
  /// (ODCS <c>missingValues</c>). A failure lists those rows.
  /// </summary>
  /// <param name="property">The column to measure.</param>
  /// <param name="missingValues">Values that mean "missing", besides <c>null</c>.</param>
  public DatasetMetric<TRow> MissingValues<TValue>(
    Func<TRow, TValue> property,
    IReadOnlyList<TValue> missingValues
  )
  {
    ArgumentNullException.ThrowIfNull(property);
    ArgumentNullException.ThrowIfNull(missingValues);
    var missing = new HashSet<TValue>(missingValues);
    return new(
      "missingValues",
      () => new CountFold<TRow>(row => property(row) is not { } value || missing.Contains(value))
    );
  }

  /// <summary>
  /// The number of rows whose <paramref name="property"/> is not one of
  /// <paramref name="validValues"/> (ODCS <c>invalidValues</c>). As in ODCS and
  /// Soda, a <c>null</c> is missing rather than invalid, so it isn't counted
  /// unless <paramref name="countNulls"/> asks; <see cref="NullValues{TValue}"/>
  /// counts nulls on their own. A failure lists the counted rows.
  /// </summary>
  /// <param name="property">The column to measure.</param>
  /// <param name="validValues">Every value the column may hold.</param>
  /// <param name="countNulls">Count a <c>null</c> as invalid too.</param>
  public DatasetMetric<TRow> InvalidValues<TValue>(
    Func<TRow, TValue> property,
    IReadOnlyList<TValue> validValues,
    bool countNulls = false
  )
  {
    ArgumentNullException.ThrowIfNull(property);
    ArgumentNullException.ThrowIfNull(validValues);
    var valid = new HashSet<TValue>(validValues);
    return new(
      "invalidValues",
      () =>
        new CountFold<TRow>(row =>
          property(row) is not { } value ? countNulls : !valid.Contains(value)
        )
    );
  }

  /// <summary>
  /// The number of rows whose <paramref name="property"/> doesn't match
  /// <paramref name="pattern"/> (ODCS <c>invalidValues</c> with a pattern).
  /// The pattern isn't anchored; write <c>^…$</c> to match the whole value.
  /// A <c>null</c> isn't counted unless <paramref name="countNulls"/> asks.
  /// A failure lists the counted rows.
  /// </summary>
  /// <param name="property">The column to measure.</param>
  /// <param name="pattern">A .NET regular expression valid values match.</param>
  /// <param name="countNulls">Count a <c>null</c> as invalid too.</param>
  public DatasetMetric<TRow> InvalidValues(
    Func<TRow, string?> property,
    string pattern,
    bool countNulls = false
  )
  {
    ArgumentNullException.ThrowIfNull(property);
    var regex = new Regex(pattern ?? throw new ArgumentNullException(nameof(pattern)));
    return new(
      "invalidValues",
      () =>
        new CountFold<TRow>(row =>
          property(row) is not { } value ? countNulls : !regex.IsMatch(value)
        )
    );
  }

  /// <summary>
  /// The number of rows whose <paramref name="property"/> repeats a value an
  /// earlier row has (ODCS <c>duplicateValues</c>): rows minus distinct values.
  /// <c>null</c> values are not compared. Select several columns with a
  /// tuple: <c>c =&gt; (c.Region, c.Code)</c>. A failure lists every row that
  /// shares its value with another.
  /// </summary>
  /// <param name="property">The column (or tuple of columns) to measure.</param>
  public DatasetMetric<TRow> DuplicateValues<TValue>(Func<TRow, TValue> property)
  {
    ArgumentNullException.ThrowIfNull(property);
    return new("duplicateValues", () => new DuplicateFold<TRow, TValue>(property));
  }
}

/// <summary>
/// A metric over a dataset, waiting for an ODCS operator:
/// <c>.MustBe(0)</c>, <c>.MustBeLessOrEqualTo(0.1, unit: CheckUnit.Percent)</c>.
/// </summary>
/// <typeparam name="TRow">The row type of the item being checked.</typeparam>
public sealed class DatasetMetric<TRow>
{
  private readonly Func<IMetricFold<TRow>> _start;

  internal DatasetMetric(string name, Func<IMetricFold<TRow>> start)
  {
    Name = name;
    _start = start;
  }

  /// <summary>The ODCS metric name, e.g. <c>duplicateValues</c>.</summary>
  public string Name { get; }

  /// <summary>A fresh fold that measures this metric.</summary>
  internal IMetricFold<TRow> Start() => _start();

  /// <summary>
  /// The metric must equal <paramref name="value"/> (ODCS <c>mustBe</c>). In
  /// <see cref="CheckUnit.Percent"/>, equal means within
  /// <see cref="PercentTolerance"/>: the precision a failure shows, so 1 of 3
  /// rows (33.333…%) is 33.3333%.
  /// </summary>
  public DatasetCondition<TRow> MustBe(double value, CheckUnit unit = CheckUnit.Rows) =>
    new(this, unit, m => AreEqual(m, value, unit), $"must be {Format(value, unit)}");

  /// <summary>
  /// The metric must not equal <paramref name="value"/> (ODCS <c>mustNotBe</c>),
  /// with <see cref="MustBe"/>'s tolerance in <see cref="CheckUnit.Percent"/>.
  /// </summary>
  public DatasetCondition<TRow> MustNotBe(double value, CheckUnit unit = CheckUnit.Rows) =>
    new(this, unit, m => !AreEqual(m, value, unit), $"must not be {Format(value, unit)}");

  /// <summary>
  /// How far apart, in percentage points, two percentages can be and still be
  /// equal: half the last digit <see cref="Format"/> shows. A row count is a
  /// whole number and compares exactly.
  /// </summary>
  public const double PercentTolerance = 0.00005;

  private static bool AreEqual(double measured, double value, CheckUnit unit) =>
    unit == CheckUnit.Percent ? Math.Abs(measured - value) <= PercentTolerance : measured == value;

  /// <summary>The metric must exceed <paramref name="value"/> (ODCS <c>mustBeGreaterThan</c>).</summary>
  public DatasetCondition<TRow> MustBeGreaterThan(double value, CheckUnit unit = CheckUnit.Rows) =>
    new(this, unit, m => m > value, $"must be greater than {Format(value, unit)}");

  /// <summary>
  /// The metric must be at least <paramref name="value"/> (ODCS <c>mustBeGreaterOrEqualTo</c>).
  /// </summary>
  public DatasetCondition<TRow> MustBeGreaterOrEqualTo(
    double value,
    CheckUnit unit = CheckUnit.Rows
  ) => new(this, unit, m => m >= value, $"must be at least {Format(value, unit)}");

  /// <summary>The metric must be below <paramref name="value"/> (ODCS <c>mustBeLessThan</c>).</summary>
  public DatasetCondition<TRow> MustBeLessThan(double value, CheckUnit unit = CheckUnit.Rows) =>
    new(this, unit, m => m < value, $"must be less than {Format(value, unit)}");

  /// <summary>
  /// The metric must be at most <paramref name="value"/> (ODCS <c>mustBeLessOrEqualTo</c>).
  /// </summary>
  public DatasetCondition<TRow> MustBeLessOrEqualTo(
    double value,
    CheckUnit unit = CheckUnit.Rows
  ) => new(this, unit, m => m <= value, $"must be at most {Format(value, unit)}");

  /// <summary>
  /// The metric must lie in [<paramref name="min"/>, <paramref name="max"/>],
  /// bounds included (ODCS <c>mustBeBetween</c>).
  /// </summary>
  public DatasetCondition<TRow> MustBeBetween(
    double min,
    double max,
    CheckUnit unit = CheckUnit.Rows
  ) =>
    new(
      this,
      unit,
      m => m >= min && m <= max,
      $"must be between {Format(min, unit)} and {Format(max, unit)}"
    );

  /// <summary>
  /// The metric must lie outside [<paramref name="min"/>, <paramref name="max"/>]
  /// (ODCS <c>mustNotBeBetween</c>).
  /// </summary>
  public DatasetCondition<TRow> MustNotBeBetween(
    double min,
    double max,
    CheckUnit unit = CheckUnit.Rows
  ) =>
    new(
      this,
      unit,
      m => m < min || m > max,
      $"must not be between {Format(min, unit)} and {Format(max, unit)}"
    );

  internal static string Format(double value, CheckUnit unit) =>
    unit == CheckUnit.Percent
      ? value.ToString("0.####", CultureInfo.InvariantCulture) + "%"
      : value.ToString("0.####", CultureInfo.InvariantCulture);
}

/// <summary>
/// A dataset check's condition: a metric, an ODCS operator and a threshold.
/// Built only through <see cref="DatasetMetrics{TRow}"/>.
/// </summary>
/// <typeparam name="TRow">The row type of the item being checked.</typeparam>
public sealed class DatasetCondition<TRow>
{
  private readonly Func<double, bool> _holds;

  internal DatasetCondition(
    DatasetMetric<TRow> metric,
    CheckUnit unit,
    Func<double, bool> holds,
    string requirement
  )
  {
    Metric = metric;
    Unit = unit;
    _holds = holds;
    Requirement = requirement;
  }

  /// <summary>The metric the condition measures.</summary>
  public DatasetMetric<TRow> Metric { get; }

  /// <summary>What the threshold counts.</summary>
  public CheckUnit Unit { get; }

  /// <summary>The operator and threshold as words, e.g. <c>must be at most 0.1%</c>.</summary>
  public string Requirement { get; }

  /// <summary>
  /// Judge a settled metric: whether the condition holds, and a sentence
  /// saying what was measured (<c>duplicateValues is 2; must be 0</c>).
  /// </summary>
  internal bool Holds(MetricTally tally, out string detail)
  {
    double measured;
    string shown;
    if (Unit == CheckUnit.Percent)
    {
      measured = tally.Rows == 0 ? 0 : tally.Value * 100.0 / tally.Rows;
      shown =
        $"{DatasetMetric<TRow>.Format(measured, CheckUnit.Percent)} ({tally.Value} of {tally.Rows} rows)";
    }
    else
    {
      measured = tally.Value;
      shown = tally.Value.ToString(CultureInfo.InvariantCulture);
    }
    detail = $"{Metric.Name} is {shown}; {Requirement}";
    return _holds(measured);
  }
}

/// <summary>
/// An accumulator for one metric: fed one row at a time, then settled. What
/// makes every dataset check streamable.
/// </summary>
internal interface IMetricFold<in TRow>
{
  /// <summary>Take one more row into the metric.</summary>
  void Add(TRow row);

  /// <summary>The metric over every row added so far.</summary>
  MetricTally Settle();
}

/// <summary>
/// A settled metric: its value, how many rows were seen, and the first rows
/// found to count towards it (at most <see cref="MaxOffenders"/>, in input
/// order), which a failure reports. The value counts every row.
/// </summary>
internal readonly record struct MetricTally(long Value, long Rows, IReadOnlyList<object?> Counted)
{
  /// <summary>
  /// How many counted rows a fold keeps, so a tolerant check over a large
  /// stream doesn't hold every one it counts.
  /// </summary>
  public const int MaxOffenders = 100;
}

/// <summary>
/// Counts the rows a predicate selects, keeping the first
/// <see cref="MetricTally.MaxOffenders"/> as offenders.
/// </summary>
internal sealed class CountFold<TRow>(Func<TRow, bool> counts, bool keepCounted = true)
  : IMetricFold<TRow>
{
  private readonly List<object?> _counted = [];
  private long _value;
  private long _rows;

  public void Add(TRow row)
  {
    _rows++;
    if (!counts(row))
      return;
    _value++;
    if (keepCounted && _counted.Count < MetricTally.MaxOffenders)
      _counted.Add(row);
  }

  public MetricTally Settle() => new(_value, _rows, _counted);
}

/// <summary>
/// Counts rows that repeat an earlier row's value; every row in a group that
/// repeats is an offender. The count is exact, so one entry per distinct value
/// is kept, but the first row of each value only until
/// <see cref="MetricTally.MaxOffenders"/> offenders are found: after that no
/// row is retained.
/// </summary>
internal sealed class DuplicateFold<TRow, TValue>(Func<TRow, TValue> property) : IMetricFold<TRow>
{
  // Keyed by the boxed value: TValue may be nullable, and nulls never get here.
  private readonly Dictionary<object, (long Index, TRow? Row, bool Counted)> _firsts = new();
  private readonly List<(long Index, TRow Row)> _counted = [];
  private long _value;
  private long _rows;

  private bool Full => _counted.Count >= MetricTally.MaxOffenders;

  public void Add(TRow row)
  {
    var index = _rows++;
    if (property(row) is not { } value)
      return;
    if (!_firsts.TryGetValue(value, out var first))
    {
      _firsts[value] = (index, Full ? default : row, false);
      return;
    }
    _value++;
    if (Full)
      return;
    if (!first.Counted)
    {
      _counted.Add((first.Index, first.Row!));
      _firsts[value] = first with { Row = default, Counted = true };
    }
    if (!Full)
      _counted.Add((index, row));
    if (Full)
      ForgetFirstRows();
  }

  // Once the offenders are full, no first row can become one.
  private void ForgetFirstRows()
  {
    foreach (var key in _firsts.Keys.ToArray())
      _firsts[key] = _firsts[key] with { Row = default };
  }

  public MetricTally Settle() =>
    new(_value, _rows, _counted.OrderBy(c => c.Index).Select(c => (object?)c.Row).ToArray());
}
