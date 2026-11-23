using System.Globalization;
using Flowthru.Data.Storage;
using Flowthru.Data.Storage.EFCore;
using Flowthru.Validation.Runtime;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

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
/// Configurable under <c>Flowthru:Catalog:&lt;Label&gt;</c>:
/// <c>AllowEmpty</c> (<c>true</c>/<c>false</c>). The connection itself is the
/// context's business: register the factory with
/// <c>services.AddDbContextFactory&lt;TContext&gt;(…)</c> and read its
/// connection string from the host's configuration.
/// </remarks>
/// <typeparam name="T">The item's container type.</typeparam>
/// <typeparam name="TEntity">The entity type the table maps.</typeparam>
/// <typeparam name="TContext">The EF Core context named in <c>Using&lt;TContext&gt;()</c>.</typeparam>
/// <typeparam name="TSelf">The deriving record, so chain methods keep their type.</typeparam>
public abstract record EFCoreBinding<T, TEntity, TContext, TSelf> : IBinding<T>
  where T : notnull
  where TEntity : class
  where TContext : DbContext
  where TSelf : EFCoreBinding<T, TEntity, TContext, TSelf>
{
  /// <summary>Configuration key of <see cref="AllowEmptyData"/>.</summary>
  public const string AllowEmptyKey = "AllowEmpty";

  /// <summary>Create a description with the default options.</summary>
  protected EFCoreBinding() { }

  /// <inheritdoc/>
  public abstract string Format { get; }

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

  /// <inheritdoc/>
  public IReadOnlyDictionary<string, string> Values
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
  public IReadOnlyList<ServiceDependency> ServiceDependencies =>
    [ServiceDependency.Of<IDbContextFactory<TContext>>()];

  /// <summary>
  /// The database's resource checks (<see cref="EFCoreChecks.For{TContext}"/>):
  /// reachable, and every entity keyed. Every EF Core binding over the same
  /// context contributes them, and pre-flight runs them once.
  /// </summary>
  public IReadOnlyList<Quality.ResourceCheck> ResourceChecks => EFCoreChecks.For<TContext>();

  /// <summary>
  /// The built-in checks, with facet-only column-type drift on a write target
  /// (<c>numeric(18,6)</c> against <c>numeric</c>) reported as the
  /// <see cref="EFCoreChecks.WriteTargetColumnTypesShouldMatchTheModel"/> warning (<see cref="EFCoreChecks.Structural{T}"/>).
  /// </summary>
  public Quality.StructuralChecks<T> StructuralChecks => EFCoreChecks.Structural<T>();

  /// <summary>
  /// The traits that decide when the item's checks run (ADR 0013). The
  /// default save replaces the stored rows, losslessly, without staging. A
  /// custom save function that merges rows isn't visible here.
  /// </summary>
  public virtual BindingTraits Traits => BindingTraits.Default;

  /// <summary>Allow the table to be empty during pre-flight inspection.</summary>
  public TSelf AllowEmpty() => (TSelf)(this with { AllowEmptyData = true });

  /// <summary>
  /// Transform the query before reading (<c>Include</c>, <c>Where</c>,
  /// <c>OrderBy</c>, <c>AsNoTracking</c>).
  /// </summary>
  public TSelf WithQuery(Func<IQueryable<TEntity>, IQueryable<TEntity>> queryCustomizer)
  {
    ArgumentNullException.ThrowIfNull(queryCustomizer);
    return (TSelf)(this with { QueryCustomizer = queryCustomizer });
  }

  /// <summary>
  /// Replace the default save (remove the existing rows, add the new ones,
  /// <c>SaveChanges</c>) with <paramref name="saveFunc"/>.
  /// </summary>
  public TSelf WithSave(Func<TContext, T, CancellationToken, Task> saveFunc)
  {
    ArgumentNullException.ThrowIfNull(saveFunc);
    return (TSelf)(this with { SaveFunc = saveFunc });
  }

  /// <inheritdoc/>
  public IBinding<T> WithValues(IReadOnlyDictionary<string, string> values)
  {
    ArgumentNullException.ThrowIfNull(values);
    var self = values.TryGetValue(AllowEmptyKey, out var allowEmpty)
      ? (TSelf)(this with { AllowEmptyData = ParseBool(AllowEmptyKey, allowEmpty) })
      : (TSelf)this;
    return self.WithOptionValues(values);
  }

  /// <inheritdoc/>
  public IStorageAdapter<T> CreateAdapter(BindingContext context)
  {
    ArgumentNullException.ThrowIfNull(context);
    return CreateAdapter(ResolveContextFactory(context), context);
  }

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
  protected virtual TSelf WithOptionValues(IReadOnlyDictionary<string, string> values) =>
    (TSelf)this;

  /// <summary><see cref="SaveFunc"/>, typed for the adapters' untyped context.</summary>
  protected Func<DbContext, T, CancellationToken, Task>? UntypedSaveFunc =>
    SaveFunc is { } save ? (db, data, ct) => save((TContext)db, data, ct) : null;

  /// <summary>Parse a boolean option, naming <paramref name="key"/> when malformed.</summary>
  protected static bool ParseBool(string key, string text) =>
    bool.TryParse(text.Trim(), out var value)
      ? value
      : throw new InvalidOperationException(
        $"EF Core option '{key}' has the value '{text}', which isn't true or false."
      );

  /// <summary>Parse an integer option, naming <paramref name="key"/> when malformed.</summary>
  protected static int ParseInt(string key, string text) =>
    int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
      ? value
      : throw new InvalidOperationException(
        $"EF Core option '{key}' has the value '{text}', which isn't an integer."
      );

  private static IDbContextFactory<TContext> ResolveContextFactory(BindingContext context)
  {
    var contextName = typeof(TContext).Name;
    var item = context.ItemLabel is { } label ? $"Item '{label}'" : "An EF Core item";
    if (context.Services is null)
    {
      throw new InvalidOperationException(
        $"{item} binds to {contextName}, which needs the host's services to resolve "
          + $"IDbContextFactory<{contextName}>. Declare it in a catalog registered with "
          + "RegisterCatalog<TCatalog>()."
      );
    }
    return context.Services.GetService<IDbContextFactory<TContext>>()
      ?? throw new InvalidOperationException(
        $"{item} binds to {contextName}, but no IDbContextFactory<{contextName}> is "
          + $"registered. Register it with services.AddDbContextFactory<{contextName}>(…)."
      );
  }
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
