using System.Linq.Expressions;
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
/// <c>WithSave</c>) and resolves the
/// <see cref="IDbContextFactory{TContext}"/> from the host's services when
/// the selected environment's adapter is built. Inspecting it performs no
/// I/O and resolves no services.
/// </summary>
/// <remarks>
/// <para>
/// Every EF Core item can be written, and stages its writes as a transaction,
/// so a failed <c>AfterWrite</c> check rolls the write back. A context whose
/// provider can't hold one (not relational, or retrying on failure) saves
/// directly instead, and the write is marked invalid.
/// </para>
/// <para>
/// An item declared <c>.Staged()</c> gets a staging table: the entity's
/// table in a staging schema (<c>{schema}_staging</c>, <c>staging</c> when
/// the model names none, or the schema given to <see cref="WithStagingSchema"/>),
/// or on a provider without schemas (SQLite) a table named
/// <c>{table}_staging</c> in the same database. It has the table's columns,
/// keys and indexes but no foreign keys, and a run creates it when it is
/// missing. On PostgreSQL and SQLite the staging table is published with one
/// <c>INSERT … SELECT</c> inside the database. A context over a provider
/// without tables (InMemory) can't derive one.
/// </para>
/// <para>
/// An item declared <c>.Transient()</c> has its rows deleted after a run that
/// succeeds; the table stays. A <see cref="WithQuery"/> that filters the
/// table can't be cleared (FT3023). <see cref="WithFingerprintColumn(System.Linq.Expressions.Expression{Func{TEntity, DateTime}})"/>
/// lets the cache plan reuse the steps that read the item while it is
/// unchanged.
/// </para>
/// <para>
/// Configurable under <c>Flowthru:Catalog:&lt;Label&gt;</c>:
/// <c>AllowEmpty</c> (<c>true</c>/<c>false</c>) and <c>StagingSchema</c>. The
/// connection itself is the context's business: register the factory with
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
    IStagingMedium,
    IPersistentMedium,
    IStageableBinding,
    INativePublishBinding,
    IDeletableBinding
  where T : notnull
  where TEntity : class
  where TContext : DbContext
  where TSelf : EFCoreBinding<T, TEntity, TContext, TSelf>
{
  /// <summary>Configuration key of <see cref="AllowEmptyData"/>.</summary>
  public const string AllowEmptyKey = "AllowEmpty";

  /// <summary>Configuration key of <see cref="StagingSchema"/>.</summary>
  public const string StagingSchemaKey = "StagingSchema";

  /// <summary>
  /// The value key that reports <see cref="FingerprintColumn"/>. It is
  /// reported, never read: the column is chosen by a selector in code, so
  /// configuration can't change it.
  /// </summary>
  public const string FingerprintColumnKey = "FingerprintColumn";

  /// <summary>
  /// The value key that marks a derived staging binding (<c>"true"</c>). It
  /// is reported, never read: configuration can't turn a staging item into
  /// its item.
  /// </summary>
  public const string StagingKey = "Staging";

  /// <summary>Create a description with the default options.</summary>
  protected EFCoreBinding() { }

  /// <summary>The EF Core context type the item reads and writes through.</summary>
  public Type ContextType => typeof(TContext);

  /// <summary>Whether an empty table passes pre-flight inspection.</summary>
  public bool AllowEmptyData { get; private init; }

  /// <summary>
  /// The schema the item's derived staging table lives in
  /// (<see cref="WithStagingSchema"/>); <c>null</c> derives it from the
  /// table's schema.
  /// </summary>
  public string? StagingSchema { get; private init; }

  /// <summary>
  /// The timestamp column the item is fingerprinted by
  /// (<see cref="WithFingerprintColumn(Expression{Func{TEntity, DateTime}})"/>);
  /// <c>null</c> when the item isn't fingerprinted.
  /// </summary>
  public string? FingerprintColumn { get; private init; }

  /// <summary>
  /// The selector <see cref="FingerprintColumn"/> came from, for the adapter
  /// that fingerprints the item; <c>null</c> when it isn't fingerprinted.
  /// </summary>
  protected LambdaExpression? FingerprintSelector { get; private init; }

  /// <summary>
  /// <c>true</c> for the binding of a staging item, derived from its item's
  /// binding (<c>.Staged()</c>): it reads and writes the staging table.
  /// </summary>
  public bool IsStaging { get; private init; }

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
  /// to <c>WithSave</c>. The default save replaces them
  /// (<see cref="WriteMode.Overwrite"/>).
  /// </summary>
  public WriteMode SaveWriteMode { get; private init; } = WriteMode.Overwrite;

  /// <summary>
  /// The bulk save that replaces the default save (<c>WithBulkSave</c>);
  /// <c>null</c> when the item saves through EF Core or a custom save.
  /// </summary>
  public BulkSave? BulkStrategy { get; private init; }

  /// <summary>The tuning of <see cref="BulkStrategy"/>; <c>null</c> without one.</summary>
  public BulkSaveOptions? BulkOptions { get; private init; }

  /// <inheritdoc/>
  public override IReadOnlyDictionary<string, string> Values
  {
    get
    {
      var values = new Dictionary<string, string>
      {
        [AllowEmptyKey] = AllowEmptyData ? "true" : "false",
      };
      if (StagingSchema is not null)
        values[StagingSchemaKey] = StagingSchema;
      if (FingerprintColumn is not null)
        values[FingerprintColumnKey] = FingerprintColumn;
      if (IsStaging)
        values[StagingKey] = "true";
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
  /// context contributes them, and pre-flight runs them once. A bulk save that
  /// runs a <c>MERGE</c> adds the check that the server has it
  /// (<see cref="EFCoreChecks.ForBulkSave{TContext}"/>).
  /// </summary>
  public override IReadOnlyList<Quality.ResourceCheck> ResourceChecks =>
    BulkStrategy is { } bulk
      ? [.. EFCoreChecks.For<TContext>(), .. EFCoreChecks.ForBulkSave<TContext>(bulk)]
      : EFCoreChecks.For<TContext>();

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
  /// the write mode declared to <c>WithSave</c>, so <c>Auto</c> checks
  /// also run after a write that appends or merges. A
  /// <see cref="WithQuery"/> that filters the table makes the binding
  /// read-only (<see cref="BindingTraits.ReadOnlyReason"/>).
  /// </summary>
  public override BindingTraits Traits =>
    new()
    {
      WriteMode = SaveWriteMode,
      ReadOnlyReason = FilteredQuery.Filters(QueryCustomizer) ? FilteredQuery.ReadOnlyReason : null,
    };

  /// <summary>Allow the table to be empty during pre-flight inspection.</summary>
  public TSelf AllowEmpty() => Self with { AllowEmptyData = true };

  /// <summary>
  /// Let the cache plan reuse what depends on this item while it is
  /// unchanged. Pre-flight fingerprints the item's view (its table, through
  /// <see cref="WithQuery"/> and the entity's query filters) with
  /// <c>SELECT COUNT(*), MAX(<paramref name="column"/>)</c>, so the
  /// fingerprint changes when a row is added or removed or the column's
  /// latest value moves (<see cref="EFCoreFingerprint"/>). Without it the
  /// item has no fingerprint, and the steps that read it always run.
  /// </summary>
  /// <param name="column">
  /// A timestamp property of the entity, such as <c>e =&gt; e.UpdatedAt</c>.
  /// Only a simple property access is accepted.
  /// </param>
  /// <exception cref="ArgumentException">
  /// <paramref name="column"/> isn't a simple property access.
  /// </exception>
  public TSelf WithFingerprintColumn(Expression<Func<TEntity, DateTime>> column) =>
    Fingerprinted(column);

  /// <summary>
  /// <see cref="WithFingerprintColumn(Expression{Func{TEntity, DateTime}})"/>
  /// for a nullable timestamp column. Rows whose value is null don't move
  /// the column's latest value.
  /// </summary>
  public TSelf WithFingerprintColumn(Expression<Func<TEntity, DateTime?>> column) =>
    Fingerprinted(column);

  private TSelf Fingerprinted(LambdaExpression column)
  {
    ArgumentNullException.ThrowIfNull(column);
    return Self with
    {
      FingerprintSelector = column,
      FingerprintColumn = EFCoreFingerprint.ColumnOf(column),
    };
  }

  /// <summary>
  /// Stage the item (<c>.Staged()</c>) in a table in <paramref name="schema"/>
  /// instead of <c>{schema}_staging</c>. A provider without schemas (SQLite)
  /// refuses it when the item binds.
  /// </summary>
  public TSelf WithStagingSchema(string schema)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(schema);
    return Self with { StagingSchema = schema };
  }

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
  /// <c>SaveChanges</c>) with <paramref name="saveFunc"/>. Replaces a bulk
  /// save declared before it.
  /// </summary>
  /// <param name="saveFunc">The write.</param>
  /// <param name="writeMode">
  /// What <paramref name="saveFunc"/> does to the rows already stored:
  /// <see cref="WriteMode.Overwrite"/> (the default) replaces them,
  /// <see cref="WriteMode.Append"/> keeps them and adds the new rows,
  /// <see cref="WriteMode.Merge"/> upserts. A save that appends or merges
  /// stores something other than what the step returned, so the item's
  /// <c>Auto</c> checks also run after the write. A save that already says
  /// what it does (<see cref="EFCoreSave{TContext, T}"/>) goes to the other
  /// overload, without a mode.
  /// </param>
  public TSelf WithSave(
    Func<TContext, T, CancellationToken, Task> saveFunc,
    WriteMode writeMode = WriteMode.Overwrite
  )
  {
    ArgumentNullException.ThrowIfNull(saveFunc);
    return Self with
    {
      SaveFunc = saveFunc,
      SaveWriteMode = writeMode,
      BulkStrategy = null,
      BulkOptions = null,
    };
  }

  /// <summary>
  /// Replace the default save with <paramref name="save"/>, which says what it
  /// does to the rows already stored (<see cref="EFCoreSave{TContext, T}.Mode"/>).
  /// </summary>
  public TSelf WithSave(EFCoreSave<TContext, T> save)
  {
    ArgumentNullException.ThrowIfNull(save);
    return WithSave(save.Write, save.Mode);
  }

  /// <inheritdoc/>
  /// <remarks>
  /// <c>AllowEmpty</c> and <c>StagingSchema</c>, then the derived binding's
  /// own (<see cref="OptionKeys"/>). <c>FingerprintColumn</c> and
  /// <c>Staging</c> are reported in <see cref="StoreBinding{T, TSelf}.Values"/>
  /// but never read, so configuring them fails pre-flight.
  /// </remarks>
  public override IReadOnlyList<string> AcceptedKeys =>
    [AllowEmptyKey, StagingSchemaKey, .. OptionKeys()];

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
    if (values.TryGetValue(StagingSchemaKey, out var stagingSchema))
      self = self with
      {
        StagingSchema = string.IsNullOrWhiteSpace(stagingSchema) ? null : stagingSchema.Trim(),
      };
    return self.WithOptionValues(values);
  }

  /// <summary>
  /// Replace the default save with the bulk save <paramref name="save"/>,
  /// tuned by <paramref name="options"/>. The binding reports the write mode
  /// the save has (<see cref="BulkSave"/>). Replaces a save declared before
  /// it.
  /// </summary>
  protected TSelf WithBulk(BulkSave save, BulkSaveOptions? options)
  {
    if (!Enum.IsDefined(save))
      throw new ArgumentOutOfRangeException(nameof(save), save, "Not a BulkSave.");
    var tuning = options ?? new BulkSaveOptions();
    return Self with
    {
      SaveFunc = (db, data, ct) =>
        EFCoreBulk.Write(db, (IEnumerable<TEntity>)(object)data, save, tuning, ct),
      SaveWriteMode = EFCoreBulk.ModeOf(save),
      BulkStrategy = save,
      BulkOptions = tuning,
    };
  }

  /// <inheritdoc/>
  /// <exception cref="BindingRefusedException">
  /// The context's provider can't run the item's bulk save (FTEF3001).
  /// </exception>
  public override IStorageAdapter<T> CreateAdapter(BindingContext context)
  {
    ArgumentNullException.ThrowIfNull(context);
    var factory = ContextFactory(context);
    if (BulkStrategy is { } bulk)
      RefuseUnsupportedBulkSave(factory, bulk, context.ItemLabel);
    return CreateAdapter(factory, context);
  }

  // The provider comes from the context's options, so this opens no
  // connection: it fails the item when it binds, before any step runs.
  private static void RefuseUnsupportedBulkSave(
    IDbContextFactory<TContext> factory,
    BulkSave bulk,
    string? itemLabel
  )
  {
    using var probe = factory.CreateDbContext();
    if (
      EFCoreBulk.Refusal(probe, typeof(TEntity), bulk, itemLabel ?? typeof(TEntity).Name) is
      { } refusal
    )
      throw new BindingRefusedException(refusal);
  }

  /// <inheritdoc/>
  /// <remarks>
  /// This binding, reading and writing the entity's staging table
  /// (<see cref="IsStaging"/>). Where that table is depends on the
  /// provider, so it is decided when the staging item binds.
  /// </remarks>
  public IBinding<TItem> DeriveStaging<TItem>(StagingRequest<TItem> item)
    where TItem : notnull
  {
    ArgumentNullException.ThrowIfNull(item);
    var binding = item.Binding as TSelf ?? Self;
    return (binding with { IsStaging = true }) as IBinding<TItem>
      ?? throw new InvalidOperationException(
        $"Item '{item.ItemLabel}' holds {typeof(TItem).Name}, but its {Format} binding stores "
          + $"{typeof(T).Name}."
      );
  }

  /// <inheritdoc/>
  public ISupportsNativePublish CreateNativePublish(BindingContext context)
  {
    ArgumentNullException.ThrowIfNull(context);
    var factory = ContextFactory(context);
    return new EFCoreNativePublish(
      () => factory.CreateDbContext(),
      typeof(TEntity),
      writable: !FilteredQuery.Filters(QueryCustomizer)
    );
  }

  /// <inheritdoc/>
  /// <remarks>
  /// Deletes the entity's rows with one <c>DELETE</c> and leaves the table,
  /// which the context's model (and its migrations) own. The entity's global
  /// query filters apply, as they do to a save. A <see cref="WithQuery"/>
  /// that filters the table can't delete (<see cref="ISupportsDelete.CanDelete"/>
  /// is <c>false</c>): it would remove rows the item doesn't show.
  /// </remarks>
  public ISupportsDelete CreateDelete(BindingContext context)
  {
    ArgumentNullException.ThrowIfNull(context);
    var factory = ContextFactory(context);
    return new EFCoreDelete<TEntity>(
      () => factory.CreateDbContext(),
      canDelete: !FilteredQuery.Filters(QueryCustomizer)
    );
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

  /// <summary><see cref="SaveFunc"/>, typed for the adapters' untyped context.</summary>
  protected Func<DbContext, T, CancellationToken, Task>? UntypedSaveFunc =>
    SaveFunc is { } save ? (db, data, ct) => save((TContext)db, data, ct) : null;

  /// <summary>
  /// The context factory the item's adapters use: the host's, or for a
  /// staging item one whose contexts address the staging table.
  /// </summary>
  private IDbContextFactory<TContext> ContextFactory(BindingContext context)
  {
    var factory = context.RequireService<IDbContextFactory<TContext>>(
      $"Register it with services.AddDbContextFactory<{typeof(TContext).Name}>(…)."
    );
    return IsStaging
      ? new EFCoreStagingContextFactory<TContext>(
        factory,
        typeof(TEntity),
        StagingSchema,
        context.Services
      )
      : factory;
  }
}

/// <summary>
/// EF Core table binding: every row of a table, read eagerly. Built with
/// <c>.Bind(b =&gt; b.Using&lt;TContext&gt;().EFCoreTable())</c>.
/// </summary>
/// <typeparam name="TRow">The entity type, configured in <typeparamref name="TContext"/>.</typeparam>
/// <typeparam name="TContext">The EF Core context.</typeparam>
public sealed record EFCoreTableBinding<TRow, TContext>
  : EFCoreBinding<IEnumerable<TRow>, TRow, TContext, EFCoreTableBinding<TRow, TContext>>,
    IEnvironmentInvariantBinding
  where TRow : class
  where TContext : DbContext
{
  internal EFCoreTableBinding() { }

  /// <summary>
  /// The bulk save (<c>WithBulkSave</c>, or none), which every environment's
  /// <c>EFCoreTable()</c> or <c>EFCoreQuery()</c> binding of the item must
  /// share: an item that declares a different one per environment fails
  /// pre-flight (FTEF3003). Its <c>BulkSaveOptions</c> may differ, and a
  /// binding that can't declare a bulk save (<c>NpgsqlTable()</c>) doesn't
  /// take part.
  /// </summary>
  public IReadOnlyList<EnvironmentInvariant> EnvironmentInvariants =>
    [new BulkSaveInvariant(BulkStrategy)];

  /// <inheritdoc/>
  protected override EFCoreTableBinding<TRow, TContext> Self => this;

  /// <inheritdoc/>
  public override string Format => "efcore-table";

  /// <summary>
  /// Save the step's rows with a bulk save instead of EF Core's change
  /// tracker: one bulk copy (binary <c>COPY</c> on PostgreSQL), or a
  /// <c>MERGE</c> from a bulk-copied temporary table for the saves that match
  /// rows by primary key, all in one transaction. Reach for it when a step
  /// writes tens of thousands of rows or more.
  /// </summary>
  /// <remarks>
  /// The binding reports the write mode <paramref name="save"/> has, so
  /// <c>Auto</c> checks also run after <see cref="BulkSave.Insert"/> and
  /// <see cref="BulkSave.InsertOrUpdate"/>. A save the context's provider
  /// can't run fails the item when it binds (FTEF3001), and one its server
  /// can't run fails the database's pre-flight resource check (FTEF3002):
  /// SQLite has no <c>MERGE</c>, and PostgreSQL has it from 15 (with
  /// <c>WHEN NOT MATCHED BY SOURCE</c> from 17). The save bypasses EF Core's
  /// change tracker, so interceptors and values computed by it don't run.
  /// An item bound per environment declares the same save on its
  /// <c>EFCoreTable()</c> or <c>EFCoreQuery()</c> binding in every environment
  /// that has one, or none in any (FTEF3003); an environment bound to
  /// <c>NpgsqlTable()</c> or another medium doesn't count.
  /// </remarks>
  /// <param name="save">What the save does to the rows already stored.</param>
  /// <param name="options">Batch size, timeout and identity handling; the defaults suit most writes.</param>
  /// <example>
  /// <code>
  /// .Bind(b =&gt; b.Using&lt;ShopDbContext&gt;().EFCoreTable().WithBulkSave(BulkSave.InsertOrUpdate))
  /// </code>
  /// </example>
  public EFCoreTableBinding<TRow, TContext> WithBulkSave(
    BulkSave save,
    BulkSaveOptions? options = null
  ) => WithBulk(save, options);

  /// <inheritdoc/>
  protected override IStorageAdapter<IEnumerable<TRow>> CreateAdapter(
    IDbContextFactory<TContext> contextFactory,
    BindingContext context
  )
  {
    var table = new EFCoreStorageAdapter<TRow>(
      () => contextFactory.CreateDbContext(),
      AllowEmptyData,
      QueryCustomizer,
      UntypedSaveFunc
    );
    return FingerprintSelector is { } column
      ? new EFCoreFingerprintingStorageAdapter<TRow>(table, table.ComputeFingerprint, column)
      : table;
  }
}

/// <summary>
/// EF Core query binding: a table read lazily. The step receives a
/// <see cref="DbQuery{T}"/> handle and decides when to read. Built with
/// <c>.Bind(b =&gt; b.Using&lt;TContext&gt;().EFCoreQuery())</c>.
/// </summary>
/// <typeparam name="TRow">The entity type, configured in <typeparamref name="TContext"/>.</typeparam>
/// <typeparam name="TContext">The EF Core context.</typeparam>
public sealed record EFCoreQueryBinding<TRow, TContext>
  : EFCoreBinding<IEnumerable<TRow>, TRow, TContext, EFCoreQueryBinding<TRow, TContext>>,
    IEnvironmentInvariantBinding
  where TRow : class
  where TContext : DbContext
{
  internal EFCoreQueryBinding() { }

  /// <summary>
  /// The bulk save (<c>WithBulkSave</c>, or none), which every environment's
  /// <c>EFCoreTable()</c> or <c>EFCoreQuery()</c> binding of the item must
  /// share: an item that declares a different one per environment fails
  /// pre-flight (FTEF3003). Its <c>BulkSaveOptions</c> may differ, and a
  /// binding that can't declare a bulk save (<c>NpgsqlTable()</c>) doesn't
  /// take part.
  /// </summary>
  public IReadOnlyList<EnvironmentInvariant> EnvironmentInvariants =>
    [new BulkSaveInvariant(BulkStrategy)];

  /// <inheritdoc/>
  protected override EFCoreQueryBinding<TRow, TContext> Self => this;

  /// <inheritdoc/>
  public override string Format => "efcore-query";

  /// <summary>
  /// Save the step's rows with a bulk save instead of EF Core's change
  /// tracker: one bulk copy (binary <c>COPY</c> on PostgreSQL), or a
  /// <c>MERGE</c> from a bulk-copied temporary table for the saves that match
  /// rows by primary key, all in one transaction. Reach for it when a step
  /// writes tens of thousands of rows or more.
  /// </summary>
  /// <remarks>
  /// The binding reports the write mode <paramref name="save"/> has, so
  /// <c>Auto</c> checks also run after <see cref="BulkSave.Insert"/> and
  /// <see cref="BulkSave.InsertOrUpdate"/>. A save the context's provider
  /// can't run fails the item when it binds (FTEF3001), and one its server
  /// can't run fails the database's pre-flight resource check (FTEF3002):
  /// SQLite has no <c>MERGE</c>, and PostgreSQL has it from 15 (with
  /// <c>WHEN NOT MATCHED BY SOURCE</c> from 17). The save bypasses EF Core's
  /// change tracker, so interceptors and values computed by it don't run.
  /// An item bound per environment declares the same save on its
  /// <c>EFCoreTable()</c> or <c>EFCoreQuery()</c> binding in every environment
  /// that has one, or none in any (FTEF3003); an environment bound to
  /// <c>NpgsqlTable()</c> or another medium doesn't count.
  /// </remarks>
  /// <param name="save">What the save does to the rows already stored.</param>
  /// <param name="options">Batch size, timeout and identity handling; the defaults suit most writes.</param>
  /// <example>
  /// <code>
  /// .Bind(b =&gt; b.Using&lt;ShopDbContext&gt;().EFCoreTable().WithBulkSave(BulkSave.InsertOrUpdate))
  /// </code>
  /// </example>
  public EFCoreQueryBinding<TRow, TContext> WithBulkSave(
    BulkSave save,
    BulkSaveOptions? options = null
  ) => WithBulk(save, options);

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
  )
  {
    var query = new EFCoreQueryStorageAdapter<TRow>(
      () => contextFactory.CreateDbContext(),
      AllowEmptyData,
      QueryCustomizer,
      UntypedSaveFunc,
      Scope ?? DbScope.Inferred(contextFactory)
    );
    return FingerprintSelector is { } column
      ? new EFCoreFingerprintingStorageAdapter<TRow>(query, query.ComputeFingerprint, column)
      : query;
  }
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
  )
  {
    var entity = new EFCoreSingleStorageAdapter<T>(
      () => contextFactory.CreateDbContext(),
      AllowEmptyData,
      QueryCustomizer,
      UntypedSaveFunc
    );
    return FingerprintSelector is { } column
      ? new EFCoreFingerprintingEntityAdapter<T>(entity, column)
      : entity;
  }
}
