using System.Text;

namespace Flowthru.Data.Quality;

/// <summary>
/// One declared check on an item whose container type is
/// <typeparamref name="T"/>: its label, id, severity and condition. Declared
/// with <c>.CheckEach(…)</c> or <c>.Check(…)</c> on an item anchor; read by
/// reports, the check cache and test tooling.
/// </summary>
/// <remarks>
/// Instances are immutable. Kinds of check (row, value, and later dataset
/// checks) derive from this type inside Core.
/// </remarks>
/// <typeparam name="T">The item's container type.</typeparam>
public abstract class ItemCheck<T>
{
  private protected ItemCheck(
    string label,
    string? id,
    CheckSeverity severity,
    string conditionSource,
    CheckAt at
  )
  {
    ArgumentNullException.ThrowIfNull(label);
    At = at;
    Label = label;
    Id = id is null ? CheckIds.FromLabel(label) : CheckIds.Pinned(id);
    Severity = severity;
    ConditionSource = conditionSource ?? string.Empty;
  }

  /// <summary>
  /// The "should" sentence the check was declared with, e.g.
  /// <c>"ids should be unique"</c>.
  /// </summary>
  public string Label { get; }

  /// <summary>
  /// The stable id: the kebab-case label (<c>ids-should-be-unique</c>), or
  /// the <c>id:</c> the declaration pinned.
  /// </summary>
  public string Id { get; }

  /// <summary>What a failure of this check does.</summary>
  public CheckSeverity Severity { get; }

  /// <summary>
  /// The timings the check asked for with <c>at:</c>;
  /// <see cref="CheckAt.Auto"/> when it asked for none (ADR 0013).
  /// </summary>
  public CheckAt At { get; private set; }

  /// <summary>What the check judges: a row, the dataset, or a value.</summary>
  public abstract CheckKind Kind { get; }

  /// <summary>
  /// This check with <paramref name="at"/> as its timings: a group's set,
  /// narrowed by the check's own <c>at:</c> when it declared one. An
  /// <see cref="CheckAt.Auto"/> group leaves the check's own set alone.
  /// </summary>
  /// <exception cref="ArgumentException">
  /// The check's own set and the group's share no timing. The intersection
  /// would be empty, and an empty <see cref="CheckAt"/> reads as
  /// <see cref="CheckAt.Auto"/>, which would widen an explicit set (ADR 0013).
  /// </exception>
  internal ItemCheck<T> InGroup(CheckAt at)
  {
    var narrowed =
      At == CheckAt.Auto ? at
      : at == CheckAt.Auto ? At
      : At & at;
    if (At != CheckAt.Auto && at != CheckAt.Auto && narrowed == CheckAt.Auto)
      throw new ArgumentException(
        $"Check '{Label}' declares at: {At}, which shares no timing with its group's at: {at}; "
          + "it would run nowhere. Drop one of the two sets or move the check out of the group.",
        nameof(at)
      );
    var copy = (ItemCheck<T>)MemberwiseClone();
    copy.At = narrowed;
    return copy;
  }

  /// <summary>
  /// The condition's source text as written at the call site, captured with
  /// <see cref="System.Runtime.CompilerServices.CallerArgumentExpressionAttribute"/>.
  /// </summary>
  public string ConditionSource { get; }

  /// <summary>
  /// What a cached outcome of this check is keyed by, with the item's
  /// fingerprint (ADR 0014): a hash of <see cref="Label"/> plus
  /// <see cref="ConditionSource"/>. Code the condition calls (a regex defined
  /// elsewhere, a helper method) isn't part of it; <c>flowthru check --force</c>
  /// re-runs every check after editing such code.
  /// </summary>
  public string DefinitionHash => CheckIds.DefinitionHash(Label, ConditionSource);

  /// <summary>
  /// How long a cached pass stays good even when the data hasn't changed, for
  /// a check whose result depends on more than the data (such as
  /// <c>c =&gt; c.LaunchDate &lt;= today</c>); <c>null</c> keeps a pass for as
  /// long as the item's fingerprint is unchanged (ADR 0014).
  /// </summary>
  public TimeSpan? Ttl { get; private set; }

  /// <summary>This check with <paramref name="ttl"/> as its <see cref="Ttl"/>.</summary>
  internal ItemCheck<T> WithTtl(TimeSpan? ttl)
  {
    if (ttl == Ttl)
      return this;
    var copy = (ItemCheck<T>)MemberwiseClone();
    copy.Ttl = CheckIds.Ttl(ttl, Label);
    return copy;
  }

  /// <summary>
  /// A read-only, materialized copy of <paramref name="value"/> to evaluate
  /// against, when this kind of check needs one. Row checks supply one so the
  /// rows are enumerated once and no condition can change the collection the
  /// next check sees. A <c>bool</c> rather than a nullable result, because on
  /// a value-type item <c>default(T)</c> is a real value, not "none".
  /// </summary>
  internal virtual bool TrySnapshot(T value, out T snapshot)
  {
    snapshot = value;
    return false;
  }

  /// <summary>Evaluate the check against <paramref name="value"/>.</summary>
  internal abstract CheckResult Evaluate(T value);

  /// <summary>
  /// Start judging rows one at a time, for checks that read rows (row and
  /// dataset checks); <c>null</c> for a check that needs the whole value.
  /// Lets one pass over the rows (or a stream) feed every check.
  /// </summary>
  internal virtual RowRun? BeginRows() => null;

  /// <summary>Build this check's result from what evaluation found.</summary>
  internal CheckResult Result(IReadOnlyList<object?> offenders, string? detail) =>
    new(
      Id,
      Label,
      Severity,
      offenders.Count == 0 ? CheckOutcome.Passed : CheckOutcome.Failed,
      offenders.Count == 0 ? null : detail,
      ConditionSource,
      offenders
    );

  /// <summary>
  /// Build this check's result when passing isn't decided by the offenders
  /// alone (a dataset check can fail with none, or tolerate some). A passing
  /// result carries no detail or offenders.
  /// </summary>
  internal CheckResult Result(bool passed, IReadOnlyList<object?> offenders, string detail) =>
    new(
      Id,
      Label,
      Severity,
      passed ? CheckOutcome.Passed : CheckOutcome.Failed,
      passed ? null : detail,
      ConditionSource,
      passed ? Array.Empty<object?>() : offenders
    );
}

/// <summary>A row check: <c>.CheckEach(condition: row => bool, …)</c>.</summary>
internal sealed class RowCheck<TRow> : ItemCheck<IEnumerable<TRow>>
{
  private readonly Func<TRow, bool> _condition;

  public override CheckKind Kind => CheckKind.Row;

  internal RowCheck(
    Func<TRow, bool> condition,
    string label,
    string? id,
    CheckSeverity severity,
    string conditionSource,
    CheckAt at = CheckAt.Auto
  )
    : base(label, id, severity, conditionSource, at)
  {
    _condition = condition ?? throw new ArgumentNullException(nameof(condition));
  }

  internal override bool TrySnapshot(IEnumerable<TRow> value, out IEnumerable<TRow> snapshot)
  {
    snapshot = Array.AsReadOnly(value.ToArray());
    return true;
  }

  internal override CheckResult Evaluate(IEnumerable<TRow> value)
  {
    var run = new Run(this);
    foreach (var row in value)
      run.Add(row);
    return run.Settle();
  }

  internal override RowRun BeginRows() => new Run(this);

  private sealed class Run(RowCheck<TRow> check) : RowRun
  {
    private readonly List<object?> _offenders = [];
    private int _rows;

    public override bool Failing => _offenders.Count > 0;

    public override void Add(object? row)
    {
      _rows++;
      if (!check._condition((TRow)row!))
        _offenders.Add(row);
    }

    public override CheckResult Settle() =>
      check.Result(_offenders, $"{_offenders.Count} of {_rows} rows fail");
  }
}

/// <summary>
/// A dataset check: <c>.Check(condition: r =&gt; r.DuplicateValues(…).MustBe(0), …)</c>
/// on a row item. Its metric is a fold: <see cref="Begin"/> starts one, rows
/// are added one at a time, and <see cref="Settle"/> judges it.
/// </summary>
internal sealed class DatasetCheck<TRow> : ItemCheck<IEnumerable<TRow>>
{
  private readonly DatasetCondition<TRow> _condition;

  public override CheckKind Kind => CheckKind.Dataset;

  internal DatasetCheck(
    Func<DatasetMetrics<TRow>, DatasetCondition<TRow>> condition,
    string label,
    string? id,
    CheckSeverity severity,
    string conditionSource,
    CheckAt at = CheckAt.Auto
  )
    : base(label, id, severity, conditionSource, at)
  {
    ArgumentNullException.ThrowIfNull(condition);
    _condition =
      condition(DatasetMetrics<TRow>.Builder)
      ?? throw new ArgumentException(
        "A dataset check's condition must return a metric condition, e.g. "
          + "r => r.RowCount().MustBeGreaterThan(0).",
        nameof(condition)
      );
  }

  internal override bool TrySnapshot(IEnumerable<TRow> value, out IEnumerable<TRow> snapshot)
  {
    snapshot = Array.AsReadOnly(value.ToArray());
    return true;
  }

  /// <summary>Start measuring this check's metric.</summary>
  internal IMetricFold<TRow> Begin() => _condition.Metric.Start();

  /// <summary>Judge the metric <paramref name="fold"/> has measured.</summary>
  internal CheckResult Settle(IMetricFold<TRow> fold)
  {
    ArgumentNullException.ThrowIfNull(fold);
    var tally = fold.Settle();
    var passed = _condition.Holds(tally, out var detail);
    return Result(passed, tally.Counted, detail);
  }

  internal override CheckResult Evaluate(IEnumerable<TRow> value)
  {
    var fold = Begin();
    foreach (var row in value)
      fold.Add(row);
    return Settle(fold);
  }

  internal override RowRun BeginRows() => new Run(this, Begin());

  private sealed class Run(DatasetCheck<TRow> check, IMetricFold<TRow> fold) : RowRun
  {
    // A fold is only judged once every row is in.
    public override bool Failing => false;

    public override void Add(object? row) => fold.Add((TRow)row!);

    public override CheckResult Settle() => check.Settle(fold);
  }
}

/// <summary>
/// One check being fed rows one at a time: by one pass over a materialized
/// value, or by a stream (ADR 0013).
/// </summary>
internal abstract class RowRun
{
  /// <summary>
  /// <c>true</c> once a row has already failed the check, so a stream can stop
  /// early. Dataset checks only know at <see cref="Settle"/>.
  /// </summary>
  public abstract bool Failing { get; }

  /// <summary>Judge or count one more row.</summary>
  public abstract void Add(object? row);

  /// <summary>The check's result over every row added.</summary>
  public abstract CheckResult Settle();
}

/// <summary>A value check: <c>.Check(condition: value => bool, …)</c>.</summary>
internal sealed class ValueCheck<T> : ItemCheck<T>
{
  private readonly Func<T, bool> _condition;

  public override CheckKind Kind => CheckKind.Value;

  internal ValueCheck(
    Func<T, bool> condition,
    string label,
    string? id,
    CheckSeverity severity,
    string conditionSource,
    CheckAt at = CheckAt.Auto
  )
    : base(label, id, severity, conditionSource, at)
  {
    _condition = condition ?? throw new ArgumentNullException(nameof(condition));
  }

  internal override CheckResult Evaluate(T value) =>
    Result(_condition(value) ? Array.Empty<object?>() : new object?[] { value }, "the value fails");
}

/// <summary>Check ids: kebab-case labels, or pinned values.</summary>
internal static class CheckIds
{
  /// <summary>
  /// The kebab-case form of <paramref name="label"/>: letters and digits
  /// lower-cased, every other run of characters collapsed to one hyphen.
  /// </summary>
  internal static string FromLabel(string label)
  {
    var id = new StringBuilder(label.Length);
    var pendingHyphen = false;
    foreach (var c in label)
    {
      if (char.IsLetterOrDigit(c))
      {
        if (pendingHyphen && id.Length > 0)
          id.Append('-');
        pendingHyphen = false;
        id.Append(char.ToLowerInvariant(c));
      }
      else
      {
        pendingHyphen = true;
      }
    }
    if (id.Length == 0)
    {
      throw new ArgumentException(
        $"Check label '{label}' has no letters or digits to derive an id from. "
          + "Write a \"should\" sentence, or pin the id with id:.",
        nameof(label)
      );
    }
    return id.ToString();
  }

  internal static string Pinned(string id) =>
    string.IsNullOrWhiteSpace(id)
      ? throw new ArgumentException("A pinned check id must not be blank.", nameof(id))
      : id;

  /// <summary>
  /// A check's definition hash (ADR 0014): the label plus the condition's
  /// source text as written at the call site. Code the condition calls isn't
  /// part of it.
  /// </summary>
  internal static string DefinitionHash(string label, string conditionSource)
  {
    var bytes = System.Security.Cryptography.SHA256.HashData(
      Encoding.UTF8.GetBytes($"{label}\n{conditionSource}")
    );
    return Convert.ToHexString(bytes)[..16];
  }

  /// <summary>A check's <c>ttl:</c>, which must be positive when given.</summary>
  internal static TimeSpan? Ttl(TimeSpan? ttl, string label) =>
    ttl is { } t && t <= TimeSpan.Zero
      ? throw new ArgumentOutOfRangeException(
        nameof(ttl),
        t,
        $"Check \"{label}\" has ttl: {t}; a ttl must be positive. Leave it out to reuse a "
          + "pass for as long as the data is unchanged."
      )
      : ttl;
}
