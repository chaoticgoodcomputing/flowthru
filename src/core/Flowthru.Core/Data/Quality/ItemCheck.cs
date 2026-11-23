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
  where T : notnull
{
  private protected ItemCheck(
    string label,
    string? id,
    CheckSeverity severity,
    string conditionSource
  )
  {
    ArgumentNullException.ThrowIfNull(label);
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
  /// The condition's source text as written at the call site, captured with
  /// <see cref="System.Runtime.CompilerServices.CallerArgumentExpressionAttribute"/>.
  /// </summary>
  public string ConditionSource { get; }

  /// <summary>
  /// A read-only, materialized copy of <paramref name="value"/> to evaluate
  /// against, or <c>null</c> when this kind of check needs none. Row checks
  /// supply one so the rows are enumerated once and no condition can change
  /// the collection the next check sees.
  /// </summary>
  internal virtual T? Snapshot(T value) => default;

  /// <summary>Evaluate the check against <paramref name="value"/>.</summary>
  internal abstract CheckResult Evaluate(T value);

  /// <summary>Build this check's result from what evaluation found.</summary>
  private protected CheckResult Result(IReadOnlyList<object?> offenders, string? detail) =>
    new(
      Id,
      Label,
      Severity,
      offenders.Count == 0 ? CheckOutcome.Passed : CheckOutcome.Failed,
      offenders.Count == 0 ? null : detail,
      ConditionSource,
      offenders
    );
}

/// <summary>A row check: <c>.CheckEach(condition: row => bool, …)</c>.</summary>
internal sealed class RowCheck<TRow> : ItemCheck<IEnumerable<TRow>>
{
  private readonly Func<TRow, bool> _condition;

  internal RowCheck(
    Func<TRow, bool> condition,
    string label,
    string? id,
    CheckSeverity severity,
    string conditionSource
  )
    : base(label, id, severity, conditionSource)
  {
    _condition = condition ?? throw new ArgumentNullException(nameof(condition));
  }

  internal override IEnumerable<TRow>? Snapshot(IEnumerable<TRow> value) =>
    Array.AsReadOnly(value.ToArray());

  internal override CheckResult Evaluate(IEnumerable<TRow> value)
  {
    var offenders = new List<object?>();
    var rows = 0;
    foreach (var row in value)
    {
      rows++;
      if (!_condition(row))
        offenders.Add(row);
    }
    return Result(offenders, $"{offenders.Count} of {rows} rows fail");
  }
}

/// <summary>A value check: <c>.Check(condition: value => bool, …)</c>.</summary>
internal sealed class ValueCheck<T> : ItemCheck<T>
  where T : notnull
{
  private readonly Func<T, bool> _condition;

  internal ValueCheck(
    Func<T, bool> condition,
    string label,
    string? id,
    CheckSeverity severity,
    string conditionSource
  )
    : base(label, id, severity, conditionSource)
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
}
