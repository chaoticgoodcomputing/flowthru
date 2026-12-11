using Flowthru.Data.Schema;
using Flowthru.Validation.Runtime;

namespace Flowthru.Data.Quality;

/// <summary>How one check came out.</summary>
public enum CheckOutcome
{
  /// <summary>The check ran and its condition held.</summary>
  [SerializedEnum("passed")]
  Passed = 0,

  /// <summary>The check ran and its condition did not hold.</summary>
  [SerializedEnum("failed")]
  Failed = 1,

  /// <summary>
  /// The check did not run because a check it depends on failed: a resource
  /// check, or an earlier built-in check (ADR 0012's prerequisite chain).
  /// </summary>
  [SerializedEnum("skipped")]
  Skipped = 2,
}

/// <summary>
/// The outcome of one check, with the values that broke it. Read through
/// <see cref="ItemReport"/>; <see cref="CheckResult{TRow}"/> types the
/// offenders.
/// </summary>
/// <param name="Id">The check's id.</param>
/// <param name="Label">The check's "should" label.</param>
/// <param name="Severity">What a failure does.</param>
/// <param name="Outcome">Whether the check passed.</param>
/// <param name="Detail">
/// A short account of a failure (<c>"2 of 10 rows fail"</c>); <c>null</c>
/// when the check passed.
/// </param>
/// <param name="ConditionSource">The condition's source text.</param>
/// <param name="OffendingValues">
/// The rows (row checks) or value (value checks) that failed the condition,
/// in input order; empty when the check passed.
/// </param>
public record CheckResult(
  string Id,
  string Label,
  CheckSeverity Severity,
  CheckOutcome Outcome,
  string? Detail,
  string ConditionSource,
  IReadOnlyList<object?> OffendingValues
)
{
  /// <summary>True when the check ran and its condition held.</summary>
  public bool Passed => Outcome == CheckOutcome.Passed;

  /// <summary>True when the check ran and its condition did not hold.</summary>
  public bool Failed => Outcome == CheckOutcome.Failed;

  /// <summary>True when the check did not run because a prerequisite failed.</summary>
  public bool Skipped => Outcome == CheckOutcome.Skipped;

  /// <summary>
  /// <c>true</c> when the check didn't run: a pass the check cache recorded
  /// against the same data and definition stands in for it (ADR 0014).
  /// <c>false</c> when the check was evaluated.
  /// </summary>
  public bool Reused { get; init; }
}

/// <summary>
/// A <see cref="CheckResult"/> whose offenders are typed as
/// <typeparamref name="TRow"/>: the row type of a row item, or the value type
/// of a single-value item.
/// </summary>
public sealed record CheckResult<TRow> : CheckResult
{
  /// <summary>Type the offenders of <paramref name="untyped"/>.</summary>
  public CheckResult(CheckResult untyped)
    : base(untyped)
  {
    Offenders = untyped.OffendingValues.OfType<TRow>().ToArray();
  }

  /// <summary>The rows or value that failed the condition, in input order.</summary>
  public IReadOnlyList<TRow> Offenders { get; }
}

/// <summary>
/// Every declared check's outcome for one item, in declaration order,
/// looked up by label: <c>report[label: "ids should be unique"]</c>.
/// </summary>
/// <remarks>
/// <see cref="ItemReport{TRow}"/> is the typed view test code asserts
/// against. This untyped base is what the engine works with when it doesn't
/// know the item's row type.
/// </remarks>
public class ItemReport
{
  private readonly Dictionary<string, CheckResult> _byLabel;

  /// <summary>Create a report for item <paramref name="itemLabel"/>.</summary>
  /// <param name="itemLabel">The item's catalog label.</param>
  /// <param name="results">Every check's outcome, in order.</param>
  /// <param name="observations">The item's observed values (ADR 0017), if any.</param>
  public ItemReport(
    string itemLabel,
    IReadOnlyList<CheckResult> results,
    IReadOnlyList<ObservationResult>? observations = null
  )
  {
    ItemLabel = itemLabel ?? throw new ArgumentNullException(nameof(itemLabel));
    Results = results ?? throw new ArgumentNullException(nameof(results));
    Observations = observations ?? [];
    _byLabel = new Dictionary<string, CheckResult>(StringComparer.Ordinal);
    foreach (var result in results)
      _byLabel.TryAdd(result.Label, result);
  }

  /// <summary>Copy <paramref name="report"/>.</summary>
  protected ItemReport(ItemReport report)
    : this(
      (report ?? throw new ArgumentNullException(nameof(report))).ItemLabel,
      report.Results,
      report.Observations
    )
  {
    Load = report.Load;
  }

  /// <summary>The catalog label of the item the checks ran on.</summary>
  public string ItemLabel { get; }

  /// <summary>Whether the checks had the stored data to judge.</summary>
  internal ItemLoad Load { get; private init; } = ItemLoad.Loaded.Instance;

  /// <summary>
  /// <c>false</c> when the stored data couldn't be loaded, so the checks that
  /// judge it didn't run (they're reported skipped). See <see cref="LoadError"/>.
  /// </summary>
  public bool Loaded => Load is ItemLoad.Loaded;

  /// <summary>
  /// Why the stored data couldn't be loaded; <c>null</c> when it loaded.
  /// </summary>
  public RuntimeError? LoadError => Load.Match<RuntimeError?>(() => null, error => error);

  /// <summary>This report, for stored data that couldn't be loaded because of <paramref name="error"/>.</summary>
  internal ItemReport LoadFailed(RuntimeError error) =>
    new(this) { Load = new ItemLoad.Failed(error) };

  /// <summary>This report with <paramref name="results"/> in place of its results.</summary>
  internal ItemReport WithResults(IReadOnlyList<CheckResult> results) =>
    new(ItemLabel, results, Observations) { Load = Load };

  /// <summary>
  /// Every check's outcome, in order: built-in checks first when the report
  /// comes from pre-flight, then declared checks in declaration order.
  /// </summary>
  public IReadOnlyList<CheckResult> Results { get; }

  /// <summary>
  /// The item's observed values (ADR 0017), in declaration order. They never
  /// pass or fail; read one with <see cref="Observed{T}"/>.
  /// </summary>
  public IReadOnlyList<ObservationResult> Observations { get; }

  /// <summary>
  /// The value of the observation declared with <paramref name="label"/>:
  /// <c>report.Observed&lt;decimal&gt;(label: "mean rating")</c>.
  /// </summary>
  /// <exception cref="KeyNotFoundException">No observation on the item has that label.</exception>
  /// <exception cref="InvalidOperationException">The observation's metric threw, so it has no value.</exception>
  /// <exception cref="InvalidCastException">The value isn't a <typeparamref name="T"/>.</exception>
  public T Observed<T>(string label)
  {
    ArgumentNullException.ThrowIfNull(label);
    if (Observations.FirstOrDefault(o => o.Label == label) is { } observation)
      return observation.Observed<T>();
    var known =
      Observations.Count == 0
        ? "it reports no observations"
        : "its observations are: " + string.Join(", ", Observations.Select(o => $"\"{o.Label}\""));
    var suggestion = LabelSuggestion.Closest(label, Observations.Select(o => o.Label))
      is { } closest
      ? $" did you mean \"{closest}\"?"
      : "";
    throw new KeyNotFoundException(
      $"Item '{ItemLabel}' has no observation labelled \"{label}\";{suggestion} {known}."
    );
  }

  /// <summary>The checks that failed, whatever their severity.</summary>
  public IReadOnlyList<CheckResult> Failures => Results.Where(r => r.Failed).ToArray();

  /// <summary>Failed <see cref="CheckSeverity.Error"/> checks: these stop the run or step.</summary>
  public IReadOnlyList<CheckResult> Errors =>
    Results.Where(r => r.Failed && r.Severity == CheckSeverity.Error).ToArray();

  /// <summary>Failed <see cref="CheckSeverity.Warn"/> checks: reported, nothing stops.</summary>
  public IReadOnlyList<CheckResult> Warnings =>
    Results.Where(r => r.Failed && r.Severity == CheckSeverity.Warn).ToArray();

  /// <summary>
  /// The outcome of the check declared with <paramref name="label"/>.
  /// </summary>
  /// <exception cref="KeyNotFoundException">No check on the item has that label.</exception>
  public CheckResult this[string label] => Find(label);

  /// <summary>True when the check labelled <paramref name="label"/> ran and passed.</summary>
  public bool Passed(string label) => Find(label).Passed;

  /// <summary>True when the check labelled <paramref name="label"/> failed.</summary>
  public bool Failed(string label) => Find(label).Failed;

  /// <summary>
  /// True when the check labelled <paramref name="label"/> did not run
  /// because a prerequisite failed.
  /// </summary>
  public bool Skipped(string label) => Find(label).Skipped;

  /// <summary>
  /// True when the check labelled <paramref name="label"/> failed and no
  /// other check did. Checks it caused to be skipped don't count as failures.
  /// </summary>
  public bool FailedOnly(string label)
  {
    var target = Find(label);
    return target.Failed && Results.All(r => ReferenceEquals(r, target) || !r.Failed);
  }

  /// <summary>Resolve <paramref name="label"/> to its result.</summary>
  protected CheckResult Find(string label)
  {
    ArgumentNullException.ThrowIfNull(label);
    if (_byLabel.TryGetValue(label, out var result))
      return result;
    var known =
      Results.Count == 0
        ? "it declares no checks"
        : "its checks are: " + string.Join(", ", Results.Select(r => $"\"{r.Label}\""));
    var suggestion = LabelSuggestion.Closest(label, Results.Select(r => r.Label)) is { } closest
      ? $" did you mean \"{closest}\"?"
      : "";
    throw new KeyNotFoundException(
      $"Item '{ItemLabel}' has no check labelled \"{label}\";{suggestion} {known}."
    );
  }
}

/// <summary>
/// An <see cref="ItemReport"/> whose offenders are typed as
/// <typeparamref name="TRow"/>: the row type of a row item, or the value type
/// of a single-value item.
/// </summary>
public sealed class ItemReport<TRow> : ItemReport
{
  /// <summary>Type the offenders of <paramref name="report"/>.</summary>
  public ItemReport(ItemReport report)
    : base(report) { }

  /// <summary>
  /// The outcome of the check declared with <paramref name="label"/>, with
  /// typed <see cref="CheckResult{TRow}.Offenders"/>.
  /// </summary>
  /// <exception cref="KeyNotFoundException">No check on the item has that label.</exception>
  public new CheckResult<TRow> this[string label] => new(Find(label));
}
