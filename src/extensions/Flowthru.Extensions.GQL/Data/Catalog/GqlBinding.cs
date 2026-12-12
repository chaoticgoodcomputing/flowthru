using System.Globalization;
using Flowthru.Data.Storage;
using Flowthru.Data.Storage.Gql;
using Flowthru.Validation.Runtime;
using Flowthru.Validation.Runtime.Gql;
using StrawberryShake;

namespace Flowthru.Data.Catalog;

/// <summary>
/// Base record for GraphQL binding descriptions, built after
/// <c>b.Using&lt;TClient&gt;()</c>. The operation delegates receive the
/// client, which is resolved from the host's services only when the selected
/// environment's adapter is built. Inspecting a description performs no I/O
/// and resolves no services.
/// </summary>
/// <remarks>
/// Configurable under <c>Flowthru:Catalog:&lt;Label&gt;</c>:
/// <c>AllowEmpty</c>, <c>Endpoint</c> and <c>MaxConcurrency</c> (see
/// <see cref="WithConcurrency"/>).
/// </remarks>
/// <typeparam name="T">The item's container type.</typeparam>
/// <typeparam name="TClient">The GraphQL client named in <c>Using&lt;TClient&gt;()</c>.</typeparam>
/// <typeparam name="TSelf">The deriving record, so chain methods keep their type.</typeparam>
public abstract record GqlBinding<T, TClient, TSelf> : StoreBinding<T, TSelf>
  where T : notnull
  where TClient : class
  where TSelf : GqlBinding<T, TClient, TSelf>
{
  /// <summary>Configuration key of <see cref="AllowEmptyData"/>.</summary>
  public const string AllowEmptyKey = "AllowEmpty";

  /// <summary>Configuration key of <see cref="Endpoint"/>.</summary>
  public const string EndpointKey = "Endpoint";

  /// <summary>Configuration key of <see cref="MaxConcurrency"/>.</summary>
  public const string MaxConcurrencyKey = "MaxConcurrency";

  /// <summary>Create a description with the default options.</summary>
  protected GqlBinding() { }

  /// <summary>The client type the operations run through.</summary>
  public Type ClientType => typeof(TClient);

  /// <summary>Whether an empty or null result is valid.</summary>
  public bool AllowEmptyData { get; private init; }

  /// <summary>
  /// The endpoint key concurrent calls are throttled under; <c>null</c>
  /// uses the client type's name. Only meaningful with
  /// <see cref="MaxConcurrency"/>.
  /// </summary>
  public string? Endpoint { get; private init; }

  /// <summary>
  /// The cap on concurrent calls to <see cref="Endpoint"/>; <c>null</c>
  /// leaves the item unthrottled.
  /// </summary>
  public int? MaxConcurrency { get; private init; }

  /// <inheritdoc/>
  public override IReadOnlyDictionary<string, string> Values
  {
    get
    {
      var values = new Dictionary<string, string>
      {
        [AllowEmptyKey] = AllowEmptyData ? "true" : "false",
      };
      if (Endpoint is not null)
        values[EndpointKey] = Endpoint;
      if (MaxConcurrency is { } max)
        values[MaxConcurrencyKey] = max.ToString(CultureInfo.InvariantCulture);
      foreach (var (key, value) in OptionValues())
        values[key] = value;
      return values;
    }
  }

  /// <summary>
  /// The client the adapter resolves from DI and, with
  /// <see cref="WithConcurrency"/>, the throttled endpoint the scheduler caps
  /// concurrent calls to.
  /// </summary>
  public override IReadOnlyList<ServiceDependency> ServiceDependencies =>
    EndpointDependency is { } endpoint
      ? [ServiceDependency.Of<TClient>(), endpoint]
      : [ServiceDependency.Of<TClient>()];

  /// <summary>
  /// The throttled endpoint as a conflict resource; <c>null</c> when the item
  /// is unthrottled.
  /// </summary>
  private ServiceDependency? EndpointDependency =>
    MaxConcurrency is { } max
      ? new ServiceDependency.External(
        new GqlEndpointDependency(Endpoint ?? typeof(TClient).FullName ?? typeof(TClient).Name, max)
      )
      : null;

  /// <summary>Treat an empty or null result as valid (default: false).</summary>
  public TSelf AllowEmpty() => (Self with { AllowEmptyData = true });

  /// <summary>
  /// Cap concurrent calls (queries and mutations) to the endpoint at
  /// <paramref name="maxConcurrency"/>. Items with the same
  /// <paramref name="endpoint"/> are throttled together; it defaults to the
  /// client type, so items sharing a client share the cap. The cap is
  /// enforced once the host calls <c>UseGql()</c>.
  /// </summary>
  public TSelf WithConcurrency(int maxConcurrency, string? endpoint = null)
  {
    ArgumentOutOfRangeException.ThrowIfLessThan(maxConcurrency, 1);
    if (endpoint is not null)
      ArgumentException.ThrowIfNullOrWhiteSpace(endpoint);
    return (Self with { MaxConcurrency = maxConcurrency, Endpoint = endpoint });
  }

  /// <inheritdoc/>
  /// <remarks>
  /// <c>AllowEmpty</c>, <c>Endpoint</c> and <c>MaxConcurrency</c>, then the
  /// derived binding's own (<see cref="OptionKeys"/>).
  /// </remarks>
  public override IReadOnlyList<string> AcceptedKeys =>
    [AllowEmptyKey, EndpointKey, MaxConcurrencyKey, .. OptionKeys()];

  /// <inheritdoc/>
  public override TSelf WithValues(IReadOnlyDictionary<string, string> values)
  {
    ArgumentNullException.ThrowIfNull(values);
    var self = Self;
    if (values.TryGetValue(AllowEmptyKey, out var allowEmpty))
    {
      self = (self with { AllowEmptyData = BindingValues.ParseBool(AllowEmptyKey, allowEmpty) });
    }
    if (values.TryGetValue(EndpointKey, out var endpoint) && !string.IsNullOrWhiteSpace(endpoint))
    {
      self = (self with { Endpoint = endpoint });
    }
    if (values.TryGetValue(MaxConcurrencyKey, out var max))
    {
      self = (
        self with
        {
          MaxConcurrency = BindingValues.ParsePositiveInt(MaxConcurrencyKey, max),
        }
      );
    }
    return self.WithOptionValues(values);
  }

  /// <inheritdoc/>
  public override IStorageAdapter<T> CreateAdapter(BindingContext context)
  {
    ArgumentNullException.ThrowIfNull(context);
    var adapter = CreateAdapter(ResolveClient(context), context.ItemLabel ?? Format);
    return EndpointDependency is { } endpoint
      ? new ThrottledGqlAdapter<T>(adapter, endpoint)
      : adapter;
  }

  /// <summary>
  /// Build the live adapter over <paramref name="client"/>, which came from
  /// the host's services. <paramref name="label"/> names the item in errors.
  /// </summary>
  protected abstract IStorageAdapter<T> CreateAdapter(TClient client, string label);

  /// <summary>
  /// The binding's extra options, keyed by configuration key. Only set
  /// options need appear.
  /// </summary>
  protected virtual IEnumerable<KeyValuePair<string, string>> OptionValues() => [];

  /// <summary>
  /// The option keys <see cref="WithOptionValues"/> reads, set or not; none
  /// unless a derived binding reads its own.
  /// </summary>
  protected virtual IEnumerable<string> OptionKeys() => [];

  /// <summary>
  /// A copy with the options found in <paramref name="values"/> applied.
  /// Keys outside <see cref="OptionKeys"/> are ignored; a malformed value
  /// throws, naming its key.
  /// </summary>
  protected virtual TSelf WithOptionValues(IReadOnlyDictionary<string, string> values) => Self;

  /// <summary>
  /// <paramref name="target"/> with this binding's shared options
  /// (<see cref="AllowEmptyData"/>, <see cref="Endpoint"/>,
  /// <see cref="MaxConcurrency"/>), when a chain method changes a binding's type.
  /// </summary>
  private protected TOther WithSharedOptions<TOther>(TOther target)
    where TOther : GqlBinding<T, TClient, TOther> =>
    (TOther)(
      (GqlBinding<T, TClient, TOther>)target with
      {
        AllowEmptyData = AllowEmptyData,
        Endpoint = Endpoint,
        MaxConcurrency = MaxConcurrency,
      }
    );

  private static TClient ResolveClient(BindingContext context) =>
    context.RequireService<TClient>(
      "Register the client in DI (StrawberryShake's generated services.Add…Client())."
    );
}

/// <summary>
/// Base record for paginated GraphQL collection bindings: adds
/// <see cref="PageSize"/>, configurable as <c>PageSize</c>.
/// </summary>
/// <typeparam name="TRow">The row type.</typeparam>
/// <typeparam name="TClient">The GraphQL client.</typeparam>
/// <typeparam name="TSelf">The deriving record.</typeparam>
public abstract record GqlPagedBinding<TRow, TClient, TSelf>
  : GqlBinding<IEnumerable<TRow>, TClient, TSelf>
  where TRow : class
  where TClient : class
  where TSelf : GqlPagedBinding<TRow, TClient, TSelf>
{
  /// <summary>Configuration key of <see cref="PageSize"/>.</summary>
  public const string PageSizeKey = "PageSize";

  /// <summary>Create a description with the default page size.</summary>
  protected GqlPagedBinding() { }

  /// <summary>Rows requested per page. Defaults to 100.</summary>
  public int PageSize { get; private init; } = 100;

  /// <summary>Override the default 100-row page size.</summary>
  public TSelf WithPageSize(int pageSize)
  {
    ArgumentOutOfRangeException.ThrowIfLessThan(pageSize, 1);
    return (Self with { PageSize = pageSize });
  }

  /// <inheritdoc/>
  protected override IEnumerable<string> OptionKeys() => [PageSizeKey];

  /// <inheritdoc/>
  protected override IEnumerable<KeyValuePair<string, string>> OptionValues() =>
    [new(PageSizeKey, PageSize.ToString(CultureInfo.InvariantCulture))];

  /// <inheritdoc/>
  protected override TSelf WithOptionValues(IReadOnlyDictionary<string, string> values) =>
    values.TryGetValue(PageSizeKey, out var text)
      ? (Self with { PageSize = BindingValues.ParsePositiveInt(PageSizeKey, text) })
      : Self;
}

/// <summary>
/// A single GraphQL value, read eagerly. It can only be read: a step that
/// writes it is a build error (FT1425). <see cref="WithMutation"/> gives the
/// writable binding, <see cref="GqlWritableSingleBinding{TResult, T, TClient}"/>. Built with
/// <c>b.Using&lt;TClient&gt;().GqlSingle((client, ct) =&gt; …, r =&gt; …)</c>.
/// </summary>
/// <typeparam name="TResult">The operation's result type.</typeparam>
/// <typeparam name="T">The item's value type.</typeparam>
/// <typeparam name="TClient">The GraphQL client.</typeparam>
public sealed record GqlSingleBinding<TResult, T, TClient>
  : GqlBinding<T, TClient, GqlSingleBinding<TResult, T, TClient>>
  where TResult : class
  where T : class
  where TClient : class
{
  internal GqlSingleBinding(
    Func<TClient, CancellationToken, Task<IOperationResult<TResult>>> query,
    Func<TResult, T> selectData
  )
  {
    Query = query ?? throw new ArgumentNullException(nameof(query));
    SelectData = selectData ?? throw new ArgumentNullException(nameof(selectData));
  }

  /// <inheritdoc/>
  protected override GqlSingleBinding<TResult, T, TClient> Self => this;

  /// <inheritdoc/>
  public override string Format => "gql-single";

  /// <summary>The query operation.</summary>
  public Func<TClient, CancellationToken, Task<IOperationResult<TResult>>> Query { get; }

  /// <summary>Selects the value from the result.</summary>
  public Func<TResult, T> SelectData { get; }

  /// <summary>
  /// The writable binding: the same query, saving the value through
  /// <paramref name="mutation"/>. Its type is writable
  /// (<see cref="IWritableFormat"/>, <see cref="IWritableMedium"/>), so a step
  /// may write the item.
  /// </summary>
  public GqlWritableSingleBinding<TResult, T, TClient> WithMutation(
    Func<TClient, T, CancellationToken, Task<IOperationResult>> mutation
  )
  {
    ArgumentNullException.ThrowIfNull(mutation);
    return WithSharedOptions(
      new GqlWritableSingleBinding<TResult, T, TClient>(Query, SelectData, mutation)
    );
  }

  /// <inheritdoc/>
  protected override IStorageAdapter<T> CreateAdapter(TClient client, string label) =>
    new GqlSingleStorageAdapter<TResult, T>(
      label,
      ct => Query(client, ct),
      SelectData,
      null,
      AllowEmptyData
    );
}

/// <summary>
/// A single GraphQL value, read eagerly and saved through a mutation. Built
/// with <c>b.Using&lt;TClient&gt;().GqlSingle(…).WithMutation(…)</c>.
/// </summary>
/// <typeparam name="TResult">The query's result type.</typeparam>
/// <typeparam name="T">The item's value type.</typeparam>
/// <typeparam name="TClient">The GraphQL client.</typeparam>
public sealed record GqlWritableSingleBinding<TResult, T, TClient>
  : GqlBinding<T, TClient, GqlWritableSingleBinding<TResult, T, TClient>>,
    IWritableFormat,
    IWritableMedium
  where TResult : class
  where T : class
  where TClient : class
{
  internal GqlWritableSingleBinding(
    Func<TClient, CancellationToken, Task<IOperationResult<TResult>>> query,
    Func<TResult, T> selectData,
    Func<TClient, T, CancellationToken, Task<IOperationResult>> mutation
  )
  {
    Query = query ?? throw new ArgumentNullException(nameof(query));
    SelectData = selectData ?? throw new ArgumentNullException(nameof(selectData));
    Mutation = mutation ?? throw new ArgumentNullException(nameof(mutation));
  }

  /// <inheritdoc/>
  protected override GqlWritableSingleBinding<TResult, T, TClient> Self => this;

  /// <inheritdoc/>
  public override string Format => "gql-single";

  /// <summary>The query operation.</summary>
  public Func<TClient, CancellationToken, Task<IOperationResult<TResult>>> Query { get; }

  /// <summary>Selects the value from the result.</summary>
  public Func<TResult, T> SelectData { get; }

  /// <summary>The mutation that saves the value.</summary>
  public Func<TClient, T, CancellationToken, Task<IOperationResult>> Mutation { get; }

  /// <inheritdoc/>
  protected override IStorageAdapter<T> CreateAdapter(TClient client, string label)
  {
    var mutation = Mutation;
    return new GqlSingleStorageAdapter<TResult, T>(
      label,
      ct => Query(client, ct),
      SelectData,
      (value, ct) => mutation(client, value, ct),
      AllowEmptyData
    );
  }
}

/// <summary>
/// A GraphQL collection from one (non-paginated) query, read eagerly. Built
/// with <c>b.Using&lt;TClient&gt;().Gql((client, ct) =&gt; …, r =&gt; …)</c>.
/// </summary>
/// <typeparam name="TResult">The operation's result type.</typeparam>
/// <typeparam name="TRow">The row type.</typeparam>
/// <typeparam name="TClient">The GraphQL client.</typeparam>
public sealed record GqlCollectionBinding<TResult, TRow, TClient>
  : GqlBinding<IEnumerable<TRow>, TClient, GqlCollectionBinding<TResult, TRow, TClient>>
  where TResult : class
  where TRow : class
  where TClient : class
{
  internal GqlCollectionBinding(
    Func<TClient, CancellationToken, Task<IOperationResult<TResult>>> query,
    Func<TResult, IEnumerable<TRow>?> selectData
  )
  {
    Query = query ?? throw new ArgumentNullException(nameof(query));
    SelectData = selectData ?? throw new ArgumentNullException(nameof(selectData));
  }

  /// <inheritdoc/>
  protected override GqlCollectionBinding<TResult, TRow, TClient> Self => this;

  /// <inheritdoc/>
  public override string Format => "gql";

  /// <summary>The query operation.</summary>
  public Func<TClient, CancellationToken, Task<IOperationResult<TResult>>> Query { get; }

  /// <summary>Selects the rows from the result.</summary>
  public Func<TResult, IEnumerable<TRow>?> SelectData { get; }

  /// <inheritdoc/>
  protected override IStorageAdapter<IEnumerable<TRow>> CreateAdapter(
    TClient client,
    string label
  ) =>
    new GqlEnumerableStorageAdapter<TResult, TRow>(
      label,
      ct => Query(client, ct),
      SelectData,
      AllowEmptyData
    );
}

/// <summary>
/// A GraphQL collection read page by page with Relay cursors. Built with
/// <c>b.Using&lt;TClient&gt;().Gql((client, after, first, ct) =&gt; …, Pagination.Relay(…))</c>.
/// </summary>
/// <typeparam name="TResult">The operation's result type.</typeparam>
/// <typeparam name="TRow">The row type.</typeparam>
/// <typeparam name="TClient">The GraphQL client.</typeparam>
public sealed record GqlRelayBinding<TResult, TRow, TClient>
  : GqlPagedBinding<TRow, TClient, GqlRelayBinding<TResult, TRow, TClient>>
  where TResult : class
  where TRow : class
  where TClient : class
{
  internal GqlRelayBinding(
    Func<TClient, string?, int, CancellationToken, Task<IOperationResult<TResult>>> query,
    RelayPaginationStrategy<TResult, TRow> pagination
  )
  {
    Query = query ?? throw new ArgumentNullException(nameof(query));
    Pagination = pagination ?? throw new ArgumentNullException(nameof(pagination));
  }

  /// <inheritdoc/>
  protected override GqlRelayBinding<TResult, TRow, TClient> Self => this;

  /// <inheritdoc/>
  public override string Format => "gql-relay";

  /// <summary>The paged query: (client, cursor, page size, token).</summary>
  public Func<
    TClient,
    string?,
    int,
    CancellationToken,
    Task<IOperationResult<TResult>>
  > Query { get; }

  /// <summary>How rows and page info are read from a result.</summary>
  public RelayPaginationStrategy<TResult, TRow> Pagination { get; }

  /// <inheritdoc/>
  protected override IStorageAdapter<IEnumerable<TRow>> CreateAdapter(
    TClient client,
    string label
  ) =>
    new GqlEnumerableStorageAdapter<TResult, TRow>(
      label,
      (after, first, ct) => Query(client, after, first, ct),
      Pagination,
      PageSize,
      AllowEmptyData
    );
}

/// <summary>
/// A GraphQL collection read page by page with offsets. Built with
/// <c>b.Using&lt;TClient&gt;().Gql((client, skip, take, ct) =&gt; …, Pagination.Offset(…))</c>.
/// </summary>
/// <typeparam name="TResult">The operation's result type.</typeparam>
/// <typeparam name="TRow">The row type.</typeparam>
/// <typeparam name="TClient">The GraphQL client.</typeparam>
public sealed record GqlOffsetBinding<TResult, TRow, TClient>
  : GqlPagedBinding<TRow, TClient, GqlOffsetBinding<TResult, TRow, TClient>>
  where TResult : class
  where TRow : class
  where TClient : class
{
  internal GqlOffsetBinding(
    Func<TClient, int, int, CancellationToken, Task<IOperationResult<TResult>>> query,
    OffsetPaginationStrategy<TResult, TRow> pagination
  )
  {
    Query = query ?? throw new ArgumentNullException(nameof(query));
    Pagination = pagination ?? throw new ArgumentNullException(nameof(pagination));
  }

  /// <inheritdoc/>
  protected override GqlOffsetBinding<TResult, TRow, TClient> Self => this;

  /// <inheritdoc/>
  public override string Format => "gql-offset";

  /// <summary>The paged query: (client, skip, take, token).</summary>
  public Func<TClient, int, int, CancellationToken, Task<IOperationResult<TResult>>> Query { get; }

  /// <summary>How rows and the total are read from a result.</summary>
  public OffsetPaginationStrategy<TResult, TRow> Pagination { get; }

  /// <inheritdoc/>
  protected override IStorageAdapter<IEnumerable<TRow>> CreateAdapter(
    TClient client,
    string label
  ) =>
    new GqlEnumerableStorageAdapter<TResult, TRow>(
      label,
      (skip, take, ct) => Query(client, skip, take, ct),
      Pagination,
      PageSize,
      AllowEmptyData
    );
}

/// <summary>
/// A deferred GraphQL collection: the step receives a
/// <see cref="GqlQuery{TResult, TRow}"/> handle and decides when to run it.
/// Built with <c>b.Using&lt;TClient&gt;().GqlDeferred((client, ct) =&gt; …, r =&gt; …)</c>.
/// </summary>
/// <typeparam name="TResult">The operation's result type.</typeparam>
/// <typeparam name="TRow">The row type.</typeparam>
/// <typeparam name="TClient">The GraphQL client.</typeparam>
public sealed record GqlDeferredBinding<TResult, TRow, TClient>
  : GqlBinding<GqlQuery<TResult, TRow>, TClient, GqlDeferredBinding<TResult, TRow, TClient>>
  where TResult : class
  where TRow : class
  where TClient : class
{
  internal GqlDeferredBinding(
    Func<TClient, CancellationToken, Task<IOperationResult<TResult>>> query,
    Func<TResult, IEnumerable<TRow>?> selectData
  )
  {
    Query = query ?? throw new ArgumentNullException(nameof(query));
    SelectData = selectData ?? throw new ArgumentNullException(nameof(selectData));
  }

  /// <inheritdoc/>
  protected override GqlDeferredBinding<TResult, TRow, TClient> Self => this;

  /// <inheritdoc/>
  public override string Format => "gql-deferred";

  /// <summary>The query operation.</summary>
  public Func<TClient, CancellationToken, Task<IOperationResult<TResult>>> Query { get; }

  /// <summary>Selects the rows from the result.</summary>
  public Func<TResult, IEnumerable<TRow>?> SelectData { get; }

  /// <inheritdoc/>
  protected override IStorageAdapter<GqlQuery<TResult, TRow>> CreateAdapter(
    TClient client,
    string label
  ) =>
    new GqlQueryStorageAdapter<TResult, TRow>(
      new GqlQuery<TResult, TRow>(label, ct => Query(client, ct), SelectData, AllowEmptyData)
    );
}

/// <summary>
/// A deferred GraphQL collection that takes a typed filter: the step receives
/// a <see cref="GqlQuery{TFilter, TResult, TRow}"/> handle, applies a filter
/// with <see cref="GqlQuery{TFilter, TResult, TRow}.WithFilter"/>, and decides
/// when to run it. Built with
/// <c>b.Using&lt;TClient&gt;().GqlDeferred((client, filter, ct) =&gt; …, r =&gt; …)</c>.
/// </summary>
/// <typeparam name="TFilter">The filter input.</typeparam>
/// <typeparam name="TResult">The operation's result type.</typeparam>
/// <typeparam name="TRow">The row type.</typeparam>
/// <typeparam name="TClient">The GraphQL client.</typeparam>
public sealed record GqlFilteredDeferredBinding<TFilter, TResult, TRow, TClient>
  : GqlBinding<
    GqlQuery<TFilter, TResult, TRow>,
    TClient,
    GqlFilteredDeferredBinding<TFilter, TResult, TRow, TClient>
  >
  where TFilter : class
  where TResult : class
  where TRow : class
  where TClient : class
{
  internal GqlFilteredDeferredBinding(
    Func<TClient, TFilter?, CancellationToken, Task<IOperationResult<TResult>>> query,
    Func<TResult, IEnumerable<TRow>?> selectData
  )
  {
    Query = query ?? throw new ArgumentNullException(nameof(query));
    SelectData = selectData ?? throw new ArgumentNullException(nameof(selectData));
  }

  /// <inheritdoc/>
  protected override GqlFilteredDeferredBinding<TFilter, TResult, TRow, TClient> Self => this;

  /// <inheritdoc/>
  public override string Format => "gql-deferred";

  /// <summary>The query operation; the filter is <c>null</c> until a step sets one.</summary>
  public Func<TClient, TFilter?, CancellationToken, Task<IOperationResult<TResult>>> Query { get; }

  /// <summary>Selects the rows from the result.</summary>
  public Func<TResult, IEnumerable<TRow>?> SelectData { get; }

  /// <inheritdoc/>
  protected override IStorageAdapter<GqlQuery<TFilter, TResult, TRow>> CreateAdapter(
    TClient client,
    string label
  ) =>
    new GqlQueryStorageAdapter<TFilter, TResult, TRow>(
      new GqlQuery<TFilter, TResult, TRow>(
        label,
        (filter, ct) => Query(client, filter, ct),
        SelectData,
        AllowEmptyData
      )
    );
}
