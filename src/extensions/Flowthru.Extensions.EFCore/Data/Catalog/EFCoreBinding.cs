using Flowthru.Data.Storage;
using Flowthru.Data.Storage.EFCore;
using Flowthru.Data.Storage.EFCore.Internal;
using Flowthru.Validation.Runtime;
using Microsoft.EntityFrameworkCore;

namespace Flowthru.Data.Catalog;

/// <summary>
/// Base record for EF Core binding descriptions, built after
/// <c>b.Using&lt;TContext&gt;()</c>. It carries the options every EF Core
/// item shares (<see cref="AllowEmpty"/>, <see cref="WithQuery"/>,
/// <see cref="WithSave"/>) and resolves the
/// <see cref="IDbContextFactory{TContext}"/> from the host's services when
/// the selected environment's adapter is built. Inspecting it performs no
/// I/O and resolves no services.
/// </summary>
/// <remarks>
/// <para>
/// Every EF Core item can be written, and stages its writes as a transaction
/// (<c>.Staged()</c>), so a failed <c>AfterWrite</c> check rolls the write
/// back. A context whose provider can't hold one (not relational, or retrying
/// on failure) saves directly instead, and the write is marked invalid.
/// </para>
/// <para>
/// Configurable under <c>Flowthru:Catalog:&lt;Label&gt;</c>:
/// <c>AllowEmpty</c> (<c>true</c>/<c>false</c>). The connection itself is the
/// context's business: register the factory with
/// <c>services.AddDbContextFactory&lt;TContext&gt;(…)</c> and read its
/// connection string from the host's configuration.
/// </para>
/// </remarks>
/// <typeparam name="T">The item's container type.</typeparam>
/// <typeparam name="TEntity">The entity type the table maps.</typeparam>
/// <typeparam name="TContext">The EF Core context named in <c>Using&lt;TContext&gt;()</c>.</typeparam>
/// <typeparam name="TSelf">The deriving record, so chain methods keep their type.</typeparam>
public abstract record EFCoreBinding<T, TEntity, TContext, TSelf>
  : StoreBinding<T, TSelf>,
    IStagedWriteBinding<T>,
    IStagingMedium
  where T : notnull
  where TEntity : class
  where TContext : DbContext
  where TSelf : EFCoreBinding<T, TEntity, TContext, TSelf>
{
  /// <summary>Configuration key of <see cref="AllowEmptyData"/>.</summary>
  public const string AllowEmptyKey = "AllowEmpty";

  /// <summary>Create a description with the default options.</summary>
  protected EFCoreBinding() { }

  /// <summary>The EF Core context type the item reads and writes through.</summary>
  public Type ContextType => typeof(TContext);

  /// <summary>Whether an empty table passes pre-flight inspection.</summary>
  public bool AllowEmptyData { get; private init; }

  /// <summary>
  /// The query transformation applied before reading
  /// (<c>Include</c>, <c>Where</c>, <c>OrderBy</c>, …); <c>null</c> reads the
  /// whole table.
  /// </summary>
  public Func<IQueryable<TEntity>, IQueryable<TEntity>>? QueryCustomizer { get; private init; }

  /// <summary>
  /// The write that replaces the default replace-all save; <c>null</c> keeps
  /// the default.
  /// </summary>
  public Func<TContext, T, CancellationToken, Task>? SaveFunc { get; private init; }

  /// <summary>
  /// How <see cref="SaveFunc"/> treats the rows already stored, as declared
  /// to <see cref="WithSave"/>. The default save replaces them
  /// (<see cref="WriteMode.Overwrite"/>).
  /// </summary>
  public WriteMode SaveWriteMode { get; private init; } = WriteMode.Overwrite;

  /// <inheritdoc/>
  public override IReadOnlyDictionary<string, string> Values
  {
    get
    {
      var values = new Dictionary<string, string>
      {
        [AllowEmptyKey] = AllowEmptyData ? "true" : "false",
      };
      foreach (var (key, value) in OptionValues())
      {
        values[key] = value;
      }
      return values;
    }
  }

  /// <summary>
  /// The context factory the adapter resolves from DI. Every EF Core binding
  /// over the same context reports an equal dependency.
  /// </summary>
  public override IReadOnlyList<ServiceDependency> ServiceDependencies =>
    [ServiceDependency.Of<IDbContextFactory<TContext>>()];

  /// <summary>
  /// The database's resource checks (<see cref="EFCoreChecks.For{TContext}"/>):
  /// reachable, and every entity keyed. Every EF Core binding over the same
  /// context contributes them, and pre-flight runs them once.
  /// </summary>
  public override IReadOnlyList<Quality.ResourceCheck> ResourceChecks =>
    EFCoreChecks.For<TContext>();

  /// <summary>
  /// The built-in checks, with facet-only column-type drift
  /// (<c>numeric(18,6)</c> against <c>numeric</c>) reported as the
  /// <see cref="EFCoreChecks.WriteTargetColumnTypesShouldMatchTheModel"/> and
  /// <see cref="EFCoreChecks.ColumnTypesShouldMatchTheModel"/> warnings
  /// (<see cref="EFCoreChecks.Structural{T}"/>).
  /// </summary>
  public override Quality.StructuralChecks<T> StructuralChecks => EFCoreChecks.Structural<T>();

  /// <summary>
  /// The traits that decide when the item's checks run. The
  /// default save replaces the stored rows, losslessly; a custom save reports
  /// the write mode declared to <see cref="WithSave"/>, so <c>Auto</c> checks
  /// also run after a write that appends or merges. Every save stages as a
  /// transaction, so a failed <c>AfterWrite</c> check rolls it back; a context
  /// whose provider can't hold one (not relational, or retrying on failure)
  /// saves directly instead, and the write is marked invalid. A
  /// <see cref="WithQuery"/> that filters the table makes the binding
  /// read-only (<see cref="BindingTraits.ReadOnlyReason"/>).
  /// </summary>
  public override BindingTraits Traits =>
    new()
    {
      WriteMode = SaveWriteMode,
      StagesWrites = true,
      ReadOnlyReason = FilteredQuery.Filters(QueryCustomizer) ? FilteredQuery.ReadOnlyReason : null,
    };

  /// <summary>Allow the table to be empty during pre-flight inspection.</summary>
  public TSelf AllowEmpty() => Self with { AllowEmptyData = true };

  /// <summary>
  /// Transform the query before reading (<c>Include</c>, <c>Where</c>,
  /// <c>OrderBy</c>, <c>AsNoTracking</c>). Every read sees the transformed
  /// query: loading, existence, counts, probes and fingerprints.
  /// </summary>
  /// <remarks>
  /// A query that filters (<c>Where</c>, <c>Take</c>, anything beyond
  /// ordering, <c>Include</c> and tracking options) makes the item
  /// read-only: a save would replace the whole table, rows the filter hides
  /// included. A step that writes it fails pre-flight (FT3013), and the item
  /// refuses a save. An item whose filter matches no row reports that it
  /// doesn't exist.
  /// </remarks>
  public TSelf WithQuery(Func<IQueryable<TEntity>, IQueryable<TEntity>> queryCustomizer)
  {
    ArgumentNullException.ThrowIfNull(queryCustomizer);
    return Self with { QueryCustomizer = queryCustomizer };
  }

  /// <summary>
  /// Replace the default save (remove the existing rows, add the new ones,
  /// <c>SaveChanges</c>) with <paramref name="saveFunc"/>.
  /// </summary>
  /// <param name="saveFunc">The write.</param>
  /// <param name="writeMode">
  /// What <paramref name="saveFunc"/> does to the rows already stored:
  /// <see cref="WriteMode.Overwrite"/> (the default) replaces them,
  /// <see cref="WriteMode.Append"/> keeps them and adds the new rows
  /// (<c>BulkSave.Insert</c>), <see cref="WriteMode.Merge"/> upserts
  /// (<c>BulkSave.InsertOrUpdate</c>). A save that appends or merges stores
  /// something other than what the step returned, so the item's
  /// <c>Auto</c> checks also run after the write.
  /// </param>
  public TSelf WithSave(
    Func<TContext, T, CancellationToken, Task> saveFunc,
    WriteMode writeMode = WriteMode.Overwrite
  )
  {
    ArgumentNullException.ThrowIfNull(saveFunc);
    return Self with { SaveFunc = saveFunc, SaveWriteMode = writeMode };
  }

  /// <inheritdoc/>
  public override TSelf WithValues(IReadOnlyDictionary<string, string> values)
  {
    ArgumentNullException.ThrowIfNull(values);
    var self = values.TryGetValue(AllowEmptyKey, out var allowEmpty)
      ? Self with
      {
        AllowEmptyData = BindingValues.ParseBool(AllowEmptyKey, allowEmpty),
      }
      : Self;
    return self.WithOptionValues(values);
  }

  /// <inheritdoc/>
  public override IStorageAdapter<T> CreateAdapter(BindingContext context)
  {
    ArgumentNullException.ThrowIfNull(context);
    return CreateAdapter(ResolveContextFactory(context), context);
  }

  /// <inheritdoc/>
  public ISupportsStagedWrite<T> CreateStagedWrite(BindingContext context) =>
    Capability<ISupportsStagedWrite<T>>(context);

  /// <summary>
  /// The live adapter as the capability <typeparamref name="TCapability"/>,
  /// which every adapter of this binding implements.
  /// </summary>
  protected TCapability Capability<TCapability>(BindingContext context)
    where TCapability : class =>
    CreateAdapter(context) as TCapability
    ?? throw new InvalidOperationException(
      $"The {Format} adapter doesn't implement {typeof(TCapability).Name}."
    );

  /// <summary>
  /// Build the live adapter over <paramref name="contextFactory"/>, which
  /// came from the host's services.
  /// </summary>
  protected abstract IStorageAdapter<T> CreateAdapter(
    IDbContextFactory<TContext> contextFactory,
    BindingContext context
  );

  /// <summary>
  /// The binding's extra options, keyed by configuration key. Only set
  /// options need appear.
  /// </summary>
  protected virtual IEnumerable<KeyValuePair<string, string>> OptionValues() => [];

  /// <summary>
  /// A copy with the options found in <paramref name="values"/> applied.
  /// Unknown keys are ignored; a malformed value throws, naming its key.
  /// </summary>
  protected virtual TSelf WithOptionValues(IReadOnlyDictionary<string, string> values) => Self;

  /// <summary><see cref="SaveFunc"/>, typed for the adapters' untyped context.</summary>
  protected Func<DbContext, T, CancellationToken, Task>? UntypedSaveFunc =>
    SaveFunc is { } save ? (db, data, ct) => save((TContext)db, data, ct) : null;

  private static IDbContextFactory<TContext> ResolveContextFactory(BindingContext context) =>
    context.RequireService<IDbContextFactory<TContext>>(
      $"Register it with services.AddDbContextFactory<{typeof(TContext).Name}>(…)."
    );
}

/// <summary>
/// EF Core table binding: every row of a table, read eagerly. Built with
/// <c>.Bind(b =&gt; b.Using&lt;TContext&gt;().EFCoreTable())</c>.
/// </summary>
/// <typeparam name="TRow">The entity type, configured in <typeparamref name="TContext"/>.</typeparam>
/// <typeparam name="TContext">The EF Core context.</typeparam>
public sealed record EFCoreTableBinding<TRow, TContext>
  : EFCoreBinding<IEnumerable<TRow>, TRow, TContext, EFCoreTableBinding<TRow, TContext>>
  where TRow : class
  where TContext : DbContext
{
  internal EFCoreTableBinding() { }

  /// <inheritdoc/>
  protected override EFCoreTableBinding<TRow, TContext> Self => this;

  /// <inheritdoc/>
  public override string Format => "efcore-table";

  /// <inheritdoc/>
  protected override IStorageAdapter<IEnumerable<TRow>> CreateAdapter(
    IDbContextFactory<TContext> contextFactory,
    BindingContext context
  ) =>
    new EFCoreStorageAdapter<TRow>(
      () => contextFactory.CreateDbContext(),
      AllowEmptyData,
      QueryCustomizer,
      UntypedSaveFunc
    );
}

/// <summary>
/// EF Core query binding: a table read lazily. The step receives a
/// <see cref="DbQuery{T}"/> handle and decides when to read. Built with
/// <c>.Bind(b =&gt; b.Using&lt;TContext&gt;().EFCoreQuery())</c>.
/// </summary>
/// <typeparam name="TRow">The entity type, configured in <typeparamref name="TContext"/>.</typeparam>
/// <typeparam name="TContext">The EF Core context.</typeparam>
public sealed record EFCoreQueryBinding<TRow, TContext>
  : EFCoreBinding<IEnumerable<TRow>, TRow, TContext, EFCoreQueryBinding<TRow, TContext>>
  where TRow : class
  where TContext : DbContext
{
  internal EFCoreQueryBinding() { }

  /// <inheritdoc/>
  protected override EFCoreQueryBinding<TRow, TContext> Self => this;

  /// <inheritdoc/>
  public override string Format => "efcore-query";

  /// <summary>
  /// The database the query runs against, for routing a query across
  /// contexts; <c>null</c> infers it from the context factory.
  /// </summary>
  public DbScope? Scope { get; private init; }

  /// <summary>
  /// Name the database the query runs against. Two items whose scopes match
  /// are treated as one database; the default infers it from the context
  /// factory.
  /// </summary>
  public EFCoreQueryBinding<TRow, TContext> WithScope(DbScope scope)
  {
    ArgumentNullException.ThrowIfNull(scope);
    return this with { Scope = scope };
  }

  /// <inheritdoc/>
  protected override IStorageAdapter<IEnumerable<TRow>> CreateAdapter(
    IDbContextFactory<TContext> contextFactory,
    BindingContext context
  ) =>
    new EFCoreQueryStorageAdapter<TRow>(
      () => contextFactory.CreateDbContext(),
      AllowEmptyData,
      QueryCustomizer,
      UntypedSaveFunc,
      Scope ?? DbScope.Inferred(contextFactory)
    );
}

/// <summary>
/// EF Core entity binding: a table that holds exactly one row (a trained
/// model, a configuration snapshot). Built with
/// <c>.Bind(b =&gt; b.Using&lt;TContext&gt;().EFCoreEntity())</c>.
/// </summary>
/// <typeparam name="T">The entity type, configured in <typeparamref name="TContext"/>.</typeparam>
/// <typeparam name="TContext">The EF Core context.</typeparam>
public sealed record EFCoreEntityBinding<T, TContext>
  : EFCoreBinding<T, T, TContext, EFCoreEntityBinding<T, TContext>>
  where T : class
  where TContext : DbContext
{
  internal EFCoreEntityBinding() { }

  /// <inheritdoc/>
  protected override EFCoreEntityBinding<T, TContext> Self => this;

  /// <inheritdoc/>
  public override string Format => "efcore-entity";

  /// <inheritdoc/>
  protected override IStorageAdapter<T> CreateAdapter(
    IDbContextFactory<TContext> contextFactory,
    BindingContext context
  ) =>
    new EFCoreSingleStorageAdapter<T>(
      () => contextFactory.CreateDbContext(),
      AllowEmptyData,
      QueryCustomizer,
      UntypedSaveFunc
    );
}
