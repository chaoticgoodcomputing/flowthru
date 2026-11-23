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
  /// <param name="severity">What a failure does; <see cref="CheckSeverity.Error"/> by default.</param>
  /// <param name="id">
  /// Pins the check's id; by default it's the kebab-case <paramref name="label"/>.
  /// </param>
  /// <param name="conditionSource">Filled in by the compiler.</param>
  public static ItemAnchor<IEnumerable<TRow>, TEnv> CheckEach<TRow, TEnv>(
    this ItemAnchor<IEnumerable<TRow>, TEnv> item,
    Func<TRow, bool> condition,
    string label,
    CheckSeverity severity = CheckSeverity.Error,
    string? id = null,
    [CallerArgumentExpression(nameof(condition))] string conditionSource = ""
  )
  {
    ArgumentNullException.ThrowIfNull(item);
    return item.WithCheck(new RowCheck<TRow>(condition, label, id, severity, conditionSource));
  }
}
