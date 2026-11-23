using Flowthru.Data.Storage.Gql;
using StrawberryShake;

namespace Flowthru.Data.Catalog;

/// <summary>
/// GraphQL binding entry points after <c>b.Using&lt;TClient&gt;()</c>. Three
/// shapes are supported, each with distinct method names because GQL's
/// <c>where T : class</c> constraint can't disambiguate singleton vs
/// collection vs deferred-handle via receiver-type pattern alone:
/// <list type="bullet">
///   <item><c>.GqlSingle(...)</c> — single-item query, eager.</item>
///   <item><c>.Gql(...)</c> — collection query, eager (optionally paginated).</item>
///   <item><c>.GqlDeferred(...)</c> — deferred handle (the catalog item carries a <see cref="GqlQuery{TResult, T}"/>), optionally with a typed filter.</item>
/// </list>
/// </summary>
public static class GqlExtensions
{
  /// <summary>
  /// Bind the item to a single-value GraphQL query whose operation takes the
  /// client from DI:
  /// <c>.Bind(b =&gt; b.Using&lt;TClient&gt;().GqlSingle((c, ct) =&gt; c.GetUser.ExecuteAsync(ct), r =&gt; r.User))</c>.
  /// </summary>
  public static GqlSingleBinding<TResult, T, TClient> GqlSingle<TResult, T, TClient>(
    this ServiceBinding<T, TClient> service,
    Func<TClient, CancellationToken, Task<IOperationResult<TResult>>> query,
    Func<TResult, T> selectData
  )
    where TResult : class
    where T : class
    where TClient : class => new(query, selectData);

  /// <summary>
  /// Bind the item to a (non-paginated) GraphQL collection query whose
  /// operation takes the client from DI:
  /// <c>.Bind(b =&gt; b.Using&lt;TClient&gt;().Gql((c, ct) =&gt; c.GetUsers.ExecuteAsync(ct), r =&gt; r.Users))</c>.
  /// </summary>
  public static GqlCollectionBinding<TResult, TRow, TClient> Gql<TResult, TRow, TClient>(
    this ServiceBinding<IEnumerable<TRow>, TClient> service,
    Func<TClient, CancellationToken, Task<IOperationResult<TResult>>> query,
    Func<TResult, IEnumerable<TRow>?> selectData
  )
    where TResult : class
    where TRow : class
    where TClient : class => new(query, selectData);

  /// <summary>
  /// Bind the item to a Relay-paginated GraphQL collection query:
  /// <c>b.Using&lt;TClient&gt;().Gql((c, after, first, ct) =&gt; …, Pagination.Relay(…))</c>.
  /// </summary>
  public static GqlRelayBinding<TResult, TRow, TClient> Gql<TResult, TRow, TClient>(
    this ServiceBinding<IEnumerable<TRow>, TClient> service,
    Func<TClient, string?, int, CancellationToken, Task<IOperationResult<TResult>>> pagedQuery,
    RelayPaginationStrategy<TResult, TRow> pagination
  )
    where TResult : class
    where TRow : class
    where TClient : class => new(pagedQuery, pagination);

  /// <summary>
  /// Bind the item to an offset-paginated GraphQL collection query:
  /// <c>b.Using&lt;TClient&gt;().Gql((c, skip, take, ct) =&gt; …, Pagination.Offset(…))</c>.
  /// </summary>
  public static GqlOffsetBinding<TResult, TRow, TClient> Gql<TResult, TRow, TClient>(
    this ServiceBinding<IEnumerable<TRow>, TClient> service,
    Func<TClient, int, int, CancellationToken, Task<IOperationResult<TResult>>> pagedQuery,
    OffsetPaginationStrategy<TResult, TRow> pagination
  )
    where TResult : class
    where TRow : class
    where TClient : class => new(pagedQuery, pagination);

  /// <summary>
  /// Bind the item to a deferred GraphQL query: the step receives a
  /// <see cref="GqlQuery{TResult, TRow}"/> handle.
  /// <c>b.Using&lt;TClient&gt;().GqlDeferred((c, ct) =&gt; …, r =&gt; …)</c>.
  /// </summary>
  public static GqlDeferredBinding<TResult, TRow, TClient> GqlDeferred<TResult, TRow, TClient>(
    this ServiceBinding<GqlQuery<TResult, TRow>, TClient> service,
    Func<TClient, CancellationToken, Task<IOperationResult<TResult>>> query,
    Func<TResult, IEnumerable<TRow>?> selectData
  )
    where TResult : class
    where TRow : class
    where TClient : class => new(query, selectData);

  /// <summary>
  /// Bind the item to a deferred GraphQL query that takes a typed filter: the
  /// step receives a <see cref="GqlQuery{TFilter, TResult, TRow}"/> handle and
  /// applies a filter with <c>.WithFilter(…)</c> before running it.
  /// <c>b.Using&lt;TClient&gt;().GqlDeferred((c, filter, ct) =&gt; …, r =&gt; …)</c>.
  /// </summary>
  public static GqlFilteredDeferredBinding<TFilter, TResult, TRow, TClient> GqlDeferred<
    TFilter,
    TResult,
    TRow,
    TClient
  >(
    this ServiceBinding<GqlQuery<TFilter, TResult, TRow>, TClient> service,
    Func<TClient, TFilter?, CancellationToken, Task<IOperationResult<TResult>>> query,
    Func<TResult, IEnumerable<TRow>?> selectData
  )
    where TFilter : class
    where TResult : class
    where TRow : class
    where TClient : class => new(query, selectData);
}
