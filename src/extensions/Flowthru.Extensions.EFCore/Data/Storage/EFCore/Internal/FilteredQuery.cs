using System.Linq.Expressions;
using System.Reflection;
using Flowthru.Prelude;
using Flowthru.Validation.Runtime;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Query.Internal;

namespace Flowthru.Data.Storage.EFCore.Internal;

/// <summary>
/// Whether a query customizer (<c>WithQuery</c>) filters the table, so the
/// item reads a subset of its rows. Every save an EF Core item can make
/// replaces the whole table, so a filtering customizer makes the item
/// read-only. A customizer that only orders the rows, loads navigations or
/// sets tracking options still reads every row, and stays writable.
/// </summary>
internal static class FilteredQuery
{
  /// <summary>
  /// The reason a filtered binding reports in
  /// <see cref="Flowthru.Data.Catalog.BindingTraits.ReadOnlyReason"/>.
  /// </summary>
  public const string ReadOnlyReason =
    "its EF Core binding filters the table with WithQuery(…), so it reads a subset of the "
    + "rows, and a save would replace the whole table, rows the filter hides included";

  // Operators that keep every row: ordering, and EF Core's loading and
  // tracking options. Anything else (Where, Take, Skip, Distinct, a
  // projection, IgnoreQueryFilters, a custom operator) counts as a filter.
  private static readonly HashSet<string> RowPreserving =
    new(StringComparer.Ordinal)
    {
      nameof(Queryable.OrderBy),
      nameof(Queryable.OrderByDescending),
      nameof(Queryable.ThenBy),
      nameof(Queryable.ThenByDescending),
      nameof(EntityFrameworkQueryableExtensions.Include),
      nameof(EntityFrameworkQueryableExtensions.ThenInclude),
      nameof(EntityFrameworkQueryableExtensions.AsNoTracking),
      nameof(EntityFrameworkQueryableExtensions.AsNoTrackingWithIdentityResolution),
      nameof(EntityFrameworkQueryableExtensions.AsTracking),
      nameof(RelationalQueryableExtensions.AsSplitQuery),
      nameof(RelationalQueryableExtensions.AsSingleQuery),
      nameof(EntityFrameworkQueryableExtensions.TagWith),
      nameof(EntityFrameworkQueryableExtensions.TagWithCallSite),
      nameof(EntityFrameworkQueryableExtensions.IgnoreAutoIncludes),
    };

  /// <summary>
  /// <c>true</c> when <paramref name="customizer"/> may leave rows out. Runs
  /// the customizer over an EF Core query that can't reach a database, so it
  /// performs no I/O; a customizer that throws there, or tries to run the
  /// query, counts as a filter.
  /// </summary>
  /// <remarks>
  /// The probe needs EF Core's own query provider: EF Core's operators
  /// (<c>IgnoreQueryFilters</c>, <c>Include</c>, <c>AsNoTracking</c>) return
  /// any other source unchanged, so over an in-memory query they leave no
  /// trace to inspect.
  /// </remarks>
  public static bool Filters<T>(Func<IQueryable<T>, IQueryable<T>>? customizer)
    where T : class
  {
    if (customizer is null)
      return false;
    var placeholder = Array.Empty<T>().AsQueryable();
    var root = ProbeRoot(placeholder);
    Expression expression;
    try
    {
      expression = customizer(root).Expression;
    }
    catch (Exception)
    {
      return true;
    }
    while (
      expression is MethodCallExpression call
      && IsRowPreserving(call.Method)
      && call.Arguments.Count > 0
    )
    {
      expression = call.Arguments[0];
    }
    return expression is not ConstantExpression { Value: var value }
      || !ReferenceEquals(value, placeholder);
  }

#pragma warning disable EF1001 // EF Core's query provider is the only one its operators act on.
  private static IQueryable<T> ProbeRoot<T>(IQueryable<T> placeholder) =>
    new EntityQueryable<T>(
      new EntityQueryProvider(DispatchProxy.Create<IQueryCompiler, UnreachableQueryCompiler>()),
      Expression.Constant(placeholder, typeof(IQueryable<T>))
    );
#pragma warning restore EF1001

  /// <summary>
  /// The failure a filtered item's save returns: nothing is written.
  /// </summary>
  public static FlowIO<A> RefuseWrite<A>(string source, Type entity) =>
    FlowIO.Fail<A>(
      new RuntimeError.External(
        source,
        new InvalidOperationException(
          $"'{entity.Name}' is read-only: {ReadOnlyReason}. Nothing was written. Bind a "
            + "separate item without the filter to write the table."
        )
      )
    );

  private static bool IsRowPreserving(MethodInfo method) =>
    (
      method.DeclaringType == typeof(Queryable)
      || method.DeclaringType == typeof(EntityFrameworkQueryableExtensions)
      || method.DeclaringType == typeof(RelationalQueryableExtensions)
    ) && RowPreserving.Contains(method.Name);
}

/// <summary>
/// The query compiler behind <see cref="FilteredQuery"/>'s probe: it has no
/// database, so running the probe's query fails instead of reaching one.
/// </summary>
internal class UnreachableQueryCompiler : DispatchProxy
{
  /// <inheritdoc/>
  protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) =>
    throw new InvalidOperationException(
      "A WithQuery(…) customizer ran its query while Flowthru inspected it."
    );
}
