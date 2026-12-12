using System.Linq.Expressions;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;

namespace Flowthru.Data.Storage.EFCore;

/// <summary>
/// The fingerprint every EF Core item declared with
/// <c>.WithFingerprintColumn(…)</c> reports: the row count of the item's view
/// and the latest value of one timestamp column, digested. Table, query,
/// entity and PostgreSQL table items all compute it here, and a third-party
/// EF Core binding can too.
/// </summary>
/// <remarks>
/// Two server-side aggregates, <c>COUNT(*)</c> and <c>MAX(column)</c>, run
/// over the item's view: the table through the item's query (<c>WithQuery</c>)
/// and the entity's global query filters. No row is loaded. Rows the view
/// hides neither count nor move the latest value, so they don't change the
/// fingerprint. The digest changes when a row is added or removed, or the
/// column's latest value moves.
/// </remarks>
public static class EFCoreFingerprint
{
  /// <summary>
  /// The fingerprint of <paramref name="view"/> by <paramref name="column"/>:
  /// a lowercase SHA-256 hex digest of its row count and the column's latest
  /// value. The caller owns the context <paramref name="view"/> runs on.
  /// </summary>
  /// <param name="view">The item's rows, as it reads them.</param>
  /// <param name="column">
  /// A <see cref="DateTime"/> or <see cref="Nullable{DateTime}"/> property of
  /// <typeparamref name="T"/> (<see cref="ColumnOf"/>).
  /// </param>
  /// <param name="cancellationToken">Cancels the two queries.</param>
  /// <typeparam name="T">The entity type.</typeparam>
  /// <exception cref="InvalidOperationException"><typeparamref name="T"/> has no property <paramref name="column"/>.</exception>
  public static async Task<string> ComputeAsync<T>(
    IQueryable<T> view,
    string column,
    CancellationToken cancellationToken
  )
    where T : class
  {
    ArgumentNullException.ThrowIfNull(view);
    ArgumentException.ThrowIfNullOrWhiteSpace(column);

    var property =
      typeof(T).GetProperty(
        column,
        BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase
      )
      ?? throw new InvalidOperationException(
        $"Fingerprint column '{column}' not found on entity '{typeof(T).Name}'."
      );

    // COUNT tells an empty view from one whose MAX is null; MAX detects updates.
    var count = await view.CountAsync(cancellationToken).ConfigureAwait(false);

    DateTime? latest = null;
    if (count > 0)
    {
      // One selector shape (DateTime?) covers both column types.
      var entity = Expression.Parameter(typeof(T), "e");
      var selector = Expression.Lambda<Func<T, DateTime?>>(
        Expression.Convert(Expression.Property(entity, property), typeof(DateTime?)),
        entity
      );
      latest = await view.MaxAsync(selector, cancellationToken).ConfigureAwait(false);
    }

    var payload = $"{count}:{(latest?.Ticks.ToString() ?? "null")}";
    return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(payload))).ToLowerInvariant();
  }

  /// <summary>
  /// The property <paramref name="selector"/> names. Only a simple property
  /// access on the lambda's parameter is accepted (<c>e =&gt; e.UpdatedAt</c>),
  /// optionally converted to a nullable type.
  /// </summary>
  /// <exception cref="ArgumentException"><paramref name="selector"/> isn't a simple property access.</exception>
  public static string ColumnOf(LambdaExpression selector)
  {
    ArgumentNullException.ThrowIfNull(selector);

    // Unwrap a Convert (DateTime → DateTime?, etc.) the C# compiler emits in
    // nullable-coercion selectors.
    var body = selector.Body;
    while (body is UnaryExpression unary && body.NodeType == ExpressionType.Convert)
    {
      body = unary.Operand;
    }

    if (
      body is MemberExpression member
      && member.Member is PropertyInfo property
      && member.Expression is ParameterExpression parameter
      && selector.Parameters.Count == 1
      && parameter == selector.Parameters[0]
    )
    {
      return property.Name;
    }

    throw new ArgumentException(
      $"WithFingerprintColumn expects a simple property selector like "
        + $"'e => e.UpdatedAt' but received: {selector}. Nested expressions, "
        + $"method calls, and computed values are not supported.",
      nameof(selector)
    );
  }
}
