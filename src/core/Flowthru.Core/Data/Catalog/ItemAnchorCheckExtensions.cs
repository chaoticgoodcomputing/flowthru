using System.Runtime.CompilerServices;
using Flowthru.Data.Quality;

namespace Flowthru.Data.Catalog;

/// <summary>
/// Check methods that apply only to row items
/// (<c>ItemAnchor&lt;IEnumerable&lt;TRow&gt;, TEnv&gt;</c>).
/// </summary>
public static class ItemAnchorCheckExtensions
{
  /// <summary>
  /// Check every row independently. A failure lists the offending rows.
  /// </summary>
  /// <example>
  /// <code>
  /// .CheckEach(
  ///   condition: c =&gt; c.CompanyRating.Length == 0 || Percent.IsMatch(c.CompanyRating),
  ///   label: "rating should be a percentage or blank")
  /// </code>
  /// </example>
  /// <param name="item">The row item's anchor.</param>
  /// <param name="condition">True when a row is right.</param>
  /// <param name="label">
  /// What should be true of each row, as a sentence:
  /// <c>"rating should be a percentage or blank"</c>.
  /// </param>
  /// <param name="at">
  /// The timings the check runs at; <see cref="CheckAt.Auto"/> lets the engine
  /// derive them from the item's role and binding (ADR 0013).
  /// </param>
  /// <param name="severity">What a failure does; <see cref="CheckSeverity.Error"/> by default.</param>
  /// <param name="id">
  /// Pins the check's id; by default it's the kebab-case <paramref name="label"/>.
  /// </param>
  /// <param name="ttl">
  /// How long a cached pass stays good when the data is unchanged; by default,
  /// for as long as the data is unchanged (ADR 0014).
  /// </param>
  /// <param name="conditionSource">Filled in by the compiler.</param>
  public static TAnchor CheckEach<TRow, TEnv, TAnchor>(
    this ItemAnchorBase<IEnumerable<TRow>, TEnv, TAnchor> item,
    Func<TRow, bool> condition,
    string label,
    CheckAt at = CheckAt.Auto,
    CheckSeverity severity = CheckSeverity.Error,
    string? id = null,
    TimeSpan? ttl = null,
    [CallerArgumentExpression(nameof(condition))] string conditionSource = ""
  )
    where TAnchor : ItemAnchorBase<IEnumerable<TRow>, TEnv, TAnchor>
  {
    ArgumentNullException.ThrowIfNull(item);
    return item.WithCheck(
      new RowCheck<TRow>(condition, label, id, severity, conditionSource, at).WithTtl(ttl)
    );
  }

  /// <summary>
  /// Check the whole dataset through the ODCS-named metric builder. Every
  /// metric is a fold, so the check can run on a stream (ADR 0012). Failures
  /// of row-counting metrics list the rows counted (duplicates, invalid,
  /// null or missing values).
  /// </summary>
  /// <example>
  /// <code>
  /// .Check(condition: r =&gt; r.DuplicateValues(c =&gt; c.Id).MustBe(0), label: "ids should be unique")
  /// .Check(
  ///   condition: r =&gt; r.InvalidValues(c =&gt; c.IataApproved, validValues: ["t", "f"])
  ///     .MustBeLessOrEqualTo(0.1, unit: CheckUnit.Percent),
  ///   label: "iata flag should almost always be present")
  /// </code>
  /// </example>
  /// <param name="item">The row item's anchor.</param>
  /// <param name="condition">A metric and an ODCS operator, built from <c>r</c>.</param>
  /// <param name="label">What should be true of the dataset, as a sentence.</param>
  /// <param name="at">
  /// The timings the check runs at; <see cref="CheckAt.Auto"/> lets the engine
  /// derive them from the item's role and binding (ADR 0013).
  /// </param>
  /// <param name="severity">What a failure does; <see cref="CheckSeverity.Error"/> by default.</param>
  /// <param name="id">
  /// Pins the check's id; by default it's the kebab-case <paramref name="label"/>.
  /// </param>
  /// <param name="ttl">
  /// How long a cached pass stays good when the data is unchanged; by default,
  /// for as long as the data is unchanged (ADR 0014).
  /// </param>
  /// <param name="conditionSource">Filled in by the compiler.</param>
  public static TAnchor Check<TRow, TEnv, TAnchor>(
    this ItemAnchorBase<IEnumerable<TRow>, TEnv, TAnchor> item,
    Func<DatasetMetrics<TRow>, DatasetCondition<TRow>> condition,
    string label,
    CheckAt at = CheckAt.Auto,
    CheckSeverity severity = CheckSeverity.Error,
    string? id = null,
    TimeSpan? ttl = null,
    [CallerArgumentExpression(nameof(condition))] string conditionSource = ""
  )
    where TAnchor : ItemAnchorBase<IEnumerable<TRow>, TEnv, TAnchor>
  {
    ArgumentNullException.ThrowIfNull(item);
    return item.WithCheck(
      new DatasetCheck<TRow>(condition, label, id, severity, conditionSource, at).WithTtl(ttl)
    );
  }
}
