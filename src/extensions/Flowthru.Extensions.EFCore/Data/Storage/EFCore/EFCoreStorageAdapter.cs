using System.Linq.Expressions;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Flowthru.Data.Storage.EFCore.Internal;
using Flowthru.Prelude;
using Flowthru.Validation.Runtime;
using Microsoft.EntityFrameworkCore;

namespace Flowthru.Data.Storage.EFCore;

/// <summary>
/// Storage adapter for an Entity Framework Core entity collection,
/// exposed as <see cref="IEnumerable{T}"/>. Implements
/// <see cref="IStorageAdapter{T}"/> directly rather than going through
/// the Medium → Format → Container composition pattern: EF Core
/// inherently couples connection (where), entity mapping (how), and
/// the <see cref="DbSet{TEntity}"/> query interface (what), so a
/// specialised adapter is the right grain.
/// </summary>
/// <typeparam name="T">Entity type — must be a class configured in the supplied <see cref="DbContext"/>.</typeparam>
/// <remarks>
/// <para>
/// <strong>DbContext lifecycle.</strong> Two construction modes:
/// </para>
/// <list type="bullet">
/// <item><strong>Injected</strong> — caller supplies the
/// <see cref="DbContext"/> and owns its lifetime. The adapter does not
/// dispose.</item>
/// <item><strong>Factory</strong> — caller supplies a factory; the
/// adapter creates a fresh context per Load/Save, then disposes it.
/// Use this for the concurrent-pipeline pattern with
/// <see cref="IDbContextFactory{TContext}"/>.</item>
/// </list>
/// <para>
/// <strong>Save semantics.</strong> Default: <em>replace</em> — the
/// adapter removes every existing row before inserting the supplied
/// data. Override via the <c>saveFunc</c> constructor parameter for
/// upsert / append / TRUNCATE-then-bulk-load strategies; the typed
/// context flows through to the delegate.
/// </para>
/// <para>
/// <strong>Filtered reads are read-only.</strong> Every read (load,
/// existence, count, probes, fingerprint) goes through the query
/// customizer. A customizer that filters the table
/// (<see cref="ReadsFilteredView"/>) makes the adapter read-only
/// (<c>CanWrite = false</c>): a save would replace the whole table, rows
/// the filter hides included. An empty filtered view reports that it
/// doesn't exist.
/// </para>
/// <para>
/// <strong>Inspection.</strong> <see cref="ProbeSample"/> /
/// <see cref="ProbeAllRows"/> / <see cref="ProbeWriteTarget"/> all run the
/// shape validator (<see cref="EFCoreShapeValidator"/>) before
/// touching row data — a missing column or nullability mismatch is
/// the actionable root cause and would otherwise surface as a
/// confusing materialisation error mid-flow.
/// </para>
/// </remarks>
public sealed class EFCoreStorageAdapter<T>
  : IStorageAdapter<IEnumerable<T>>,
    IHasEfficientCount,
    IHasServiceDependencies,
    ISupportsStagedWrite<IEnumerable<T>>,
    ISupportsProvisioning,
    IHasSingleWriterStore
  where T : class
{
  private readonly DbContext? _injectedContext;
  private readonly Func<DbContext>? _contextFactory;
  private readonly bool _ownsContext;
  private readonly bool _allowEmptyData;
  private readonly Func<IQueryable<T>, IQueryable<T>>? _queryCustomizer;
  private readonly Func<DbContext, IEnumerable<T>, CancellationToken, Task>? _saveFunc;
  private readonly IReadOnlyList<ServiceDependency> _serviceDependencies;
  private readonly bool _canStage;
  private readonly string? _sharedIdentity;
  private readonly bool _filtered;
  private readonly EFCoreProvisioning _provisioning;

  /// <summary>Adapter with an injected DbContext (caller owns lifetime).</summary>
  public EFCoreStorageAdapter(
    DbContext context,
    bool allowEmptyData = false,
    Func<IQueryable<T>, IQueryable<T>>? queryCustomizer = null,
    Func<DbContext, IEnumerable<T>, CancellationToken, Task>? saveFunc = null
  )
  {
    _injectedContext = context ?? throw new ArgumentNullException(nameof(context));
    _ownsContext = false;
    _allowEmptyData = allowEmptyData;
    _queryCustomizer = queryCustomizer;
    _saveFunc = saveFunc;
    _filtered = FilteredQuery.Filters(queryCustomizer);

    // EF Core ports into the new traits surface as: read+write capable,
    // persistent (the DB outlives the run), transactional (EF Core
    // wraps SaveChanges in a transaction). Streaming reflects EF Core's
    // IAsyncEnumerable cursor support; we always materialise on Load
    // for now but the trait stays honest about the underlying capability.
    // WriteCapacity comes from the provider — SQLite is single-writer
    // (1); pooled servers stay unbounded.
    var conflict = EFCoreConflictProfile.Probe(context);
    Traits = new StorageTraits
    {
      IsTransactional = true,
      CanStream = true,
      WriteCapacity = conflict.WriteCapacity,
      ReadCapacity = conflict.ReadCapacity,
      CanWrite = !_filtered,
    };
    _serviceDependencies = new[] { conflict.Dependency };
    _sharedIdentity = EFCoreStaging.SharedIdentity(conflict);
    // The caller owns an injected context, and any transaction on it.
    _canStage = false;

    _provisioning = new EFCoreProvisioning(() => context, false, typeof(T), !_filtered, context);
    ValidateEntityConfiguration(context);
    EFCoreCollectionShapeGuard.Validate(context, queryCustomizer);
  }

  /// <summary>Adapter with a DbContext factory (adapter creates + disposes per operation).</summary>
  public EFCoreStorageAdapter(
    Func<DbContext> contextFactory,
    bool allowEmptyData = false,
    Func<IQueryable<T>, IQueryable<T>>? queryCustomizer = null,
    Func<DbContext, IEnumerable<T>, CancellationToken, Task>? saveFunc = null
  )
  {
    _contextFactory = contextFactory ?? throw new ArgumentNullException(nameof(contextFactory));
    _ownsContext = true;
    _allowEmptyData = allowEmptyData;
    _queryCustomizer = queryCustomizer;
    _saveFunc = saveFunc;
    _filtered = FilteredQuery.Filters(queryCustomizer);

    using var context = contextFactory();
    var conflict = EFCoreConflictProfile.Probe(context);
    Traits = new StorageTraits
    {
      IsTransactional = true,
      CanStream = true,
      WriteCapacity = conflict.WriteCapacity,
      ReadCapacity = conflict.ReadCapacity,
      CanWrite = !_filtered,
    };
    _serviceDependencies = new[] { conflict.Dependency };
    _sharedIdentity = EFCoreStaging.SharedIdentity(conflict);
    _canStage = EFCoreStaging.CanStage(context);

    _provisioning = new EFCoreProvisioning(contextFactory, true, typeof(T), !_filtered, context);
    ValidateEntityConfiguration(context);
    EFCoreCollectionShapeGuard.Validate(context, queryCustomizer);
  }

  /// <inheritdoc/>
  public StorageTraits Traits { get; }

  /// <summary>
  /// <c>true</c> when the query customizer filters the table, so the adapter
  /// reads a subset of its rows and refuses writes. A customizer that only
  /// orders, loads navigations or sets tracking options reads every row.
  /// </summary>
  public bool ReadsFilteredView => _filtered;

  /// <inheritdoc/>
  public IReadOnlyList<ServiceDependency> ServiceDependencies => _serviceDependencies;

  /// <inheritdoc/>
  public FlowIO<IEnumerable<T>> Load() =>
    FlowIO.LiftAsync<IEnumerable<T>>(
      async ct =>
      {
        var context = GetContext();
        try
        {
          return await LoadFrom(context, ct).ConfigureAwait(false);
        }
        finally
        {
          if (_ownsContext)
            await context.DisposeAsync().ConfigureAwait(false);
        }
      },
      source: $"EFCoreStorageAdapter.Load[{typeof(T).Name}]"
    );

  /// <inheritdoc/>
  public FlowIO<FlowUnit> Save(IEnumerable<T> data)
  {
    if (_filtered)
      return FilteredQuery.RefuseWrite<FlowUnit>(
        $"EFCoreStorageAdapter.Save[{typeof(T).Name}]",
        typeof(T)
      );
    if (!Traits.CanWrite)
    {
      return FlowIO.Fail<FlowUnit>(
        new RuntimeError.External(
          $"EFCoreStorageAdapter.Save[{typeof(T).Name}]",
          new InvalidOperationException(
            "Cannot write to a read-only EFCore adapter. Verify StorageTraits.CanWrite "
              + "before calling Save() — typically the catalog item was Constrain()'d."
          )
        )
      );
    }

    return FlowIO.LiftAsync(
      async ct =>
      {
        EFCoreStaging.RefuseUnstagedBesideStaged(_sharedIdentity, $"'{typeof(T).Name}' rows");
        var context = GetContext();
        try
        {
          await (_saveFunc ?? DefaultSave)(context, data, ct).ConfigureAwait(false);
          return FlowUnit.Default;
        }
        finally
        {
          if (_ownsContext)
            await context.DisposeAsync().ConfigureAwait(false);
        }
      },
      source: $"EFCoreStorageAdapter.Save[{typeof(T).Name}]"
    );
  }

  // ── IHasSingleWriterStore ─────────────────────────────────────────────

  /// <inheritdoc/>
  /// <remarks>
  /// The SQLite database the adapter writes, which admits one writer at a
  /// time; <c>null</c> on every other provider.
  /// </remarks>
  public string? SingleWriterStore => _sharedIdentity;

  // ── ISupportsProvisioning ─────────────────────────────────────────────

  /// <inheritdoc/>
  public StorageNamespace? Namespace => _provisioning.Namespace;

  /// <summary>
  /// Create the schema and table this item writes (and the tables its foreign
  /// keys reference) when they are missing. Adds only; never alters or drops.
  /// </summary>
  public FlowIO<ProvisionResult> Provision() => _provisioning.Provision();

  /// <inheritdoc/>
  public FlowIO<string?> IdentifyNamespace() => _provisioning.IdentifyNamespace();

  /// <inheritdoc/>
  public FlowIO<FlowUnit> DropNamespace(string expectedObjectId) =>
    _provisioning.DropNamespace(expectedObjectId);

  // ── ISupportsStagedWrite (AfterWrite) ─────────────────────────────────

  /// <inheritdoc/>
  /// <remarks>
  /// <c>true</c> for an adapter over a context factory whose provider is
  /// relational and doesn't retry on failure. An injected context belongs to
  /// the caller, transactions included, so it never stages.
  /// </remarks>
  public bool CanStage => _canStage;

  /// <inheritdoc/>
  /// <remarks>
  /// Runs the save (the default replace, or the custom save) inside a
  /// transaction; the staged write reads inside it, publishing commits and
  /// discarding rolls back. A custom save runs inside that transaction, so
  /// it must not begin one of its own.
  /// </remarks>
  public FlowIO<IStagedWrite<IEnumerable<T>>> Stage(IEnumerable<T> data)
  {
    if (_filtered)
      return FilteredQuery.RefuseWrite<IStagedWrite<IEnumerable<T>>>(
        $"EFCoreStorageAdapter.Stage[{typeof(T).Name}]",
        typeof(T)
      );
    if (!_canStage || _contextFactory is null)
    {
      return FlowIO.Fail<IStagedWrite<IEnumerable<T>>>(
        new RuntimeError.External(
          $"EFCoreStorageAdapter.Stage[{typeof(T).Name}]",
          new InvalidOperationException(
            "This EF Core adapter can't stage writes; check CanStage first."
          )
        )
      );
    }
    return EFCoreStaging.Stage(
      _contextFactory,
      _sharedIdentity,
      (context, ct) => (_saveFunc ?? DefaultSave)(context, data, ct),
      LoadFrom,
      $"EFCoreStorageAdapter.Stage[{typeof(T).Name}]"
    );
  }

  private async Task<IEnumerable<T>> LoadFrom(DbContext context, CancellationToken ct) =>
    await View(context).ToListAsync(ct).ConfigureAwait(false);

  /// <summary>The rows the item reads: the table through the query customizer.</summary>
  private IQueryable<T> View(DbContext context) =>
    _queryCustomizer is not null ? _queryCustomizer(context.Set<T>()) : context.Set<T>();

  /// <inheritdoc/>
  /// <remarks>
  /// <c>true</c> when the item's view holds a row: an empty table, or a
  /// filter that matches no row, reports <c>false</c>.
  /// </remarks>
  public FlowIO<bool> Exists() =>
    FlowIO.LiftAsync(
      async ct =>
      {
        var context = GetContext();
        try
        {
          try
          {
            return await View(context).AnyAsync(ct).ConfigureAwait(false);
          }
          catch
          {
            // Table doesn't exist or query failed.
            return false;
          }
        }
        finally
        {
          if (_ownsContext)
            await context.DisposeAsync().ConfigureAwait(false);
        }
      },
      source: $"EFCoreStorageAdapter.Exists[{typeof(T).Name}]"
    );

  /// <inheritdoc/>
  public FlowIO<ValidationResult> ProbeSample(int sampleSize) =>
    FlowIO.LiftAsync(
      async ct => await InspectInternal(sampleSize, full: false, ct).ConfigureAwait(false),
      source: $"EFCoreStorageAdapter.ProbeSample[{typeof(T).Name}]"
    );

  /// <inheritdoc/>
  public FlowIO<ValidationResult> ProbeAllRows() =>
    FlowIO.LiftAsync(
      async ct => await InspectInternal(sampleSize: 0, full: true, ct).ConfigureAwait(false),
      source: $"EFCoreStorageAdapter.ProbeAllRows[{typeof(T).Name}]"
    );

  /// <inheritdoc/>
  public FlowIO<ValidationResult> ProbeWriteTarget() =>
    FlowIO.LiftAsync(
      async ct =>
      {
        var context = GetContext();
        try
        {
          var dbSet = context.Set<T>();
          try
          {
            await dbSet.AnyAsync(ct).ConfigureAwait(false);
          }
          catch (Exception ex)
          {
            if (await _provisioning.CreatesMissingTableAsync(ct).ConfigureAwait(false))
              return ValidationResult.Success(); // a run creates it before writing
            return ValidationResult.Failure(
              catalogKey: typeof(T).Name,
              errorType: ValidationErrorType.NotFound,
              message: $"Write target '{typeof(T).Name}' does not exist or is not accessible",
              details: $"Via {context.GetType().Name} on {GetConnectionDescription(context)}: {ex.Message}"
            );
          }

          return await EFCoreShapeValidator
            .ValidateAsync(context, typeof(T), typeof(T).Name, ct)
            .ConfigureAwait(false);
        }
        finally
        {
          if (_ownsContext)
            await context.DisposeAsync().ConfigureAwait(false);
        }
      },
      source: $"EFCoreStorageAdapter.ProbeWriteTarget[{typeof(T).Name}]"
    );

  /// <inheritdoc/>
  FlowIO<int> IHasEfficientCount.GetCountAsync() =>
    FlowIO.LiftAsync(
      async ct =>
      {
        var context = GetContext();
        try
        {
          return await View(context).CountAsync(ct).ConfigureAwait(false);
        }
        finally
        {
          if (_ownsContext)
            await context.DisposeAsync().ConfigureAwait(false);
        }
      },
      source: $"EFCoreStorageAdapter.GetCountAsync[{typeof(T).Name}]"
    );

  /// <summary>
  /// Opt this adapter into cache-plan participation. The framework will
  /// fingerprint the table by querying
  /// <c>SELECT COUNT(*), MAX(<paramref name="column"/>) FROM &lt;table&gt;</c>
  /// during pre-flight; the resulting digest changes whenever a row is
  /// added/removed or the most-recent value of the chosen column
  /// changes. The returned adapter implements
  /// <see cref="ISupportsFingerprint"/>; adapters constructed without
  /// this configurator remain uncacheable.
  /// </summary>
  /// <param name="column">
  /// A property selector identifying a timestamp column on the entity
  /// type (typically <c>e =&gt; e.UpdatedAt</c>). The selector must
  /// be a simple member expression so the framework can reflect the
  /// property name; nested expressions are rejected.
  /// </param>
  public EFCoreFingerprintingStorageAdapter<T> WithFingerprintColumn(
    Expression<Func<T, DateTime>> column
  )
  {
    if (column is null)
      throw new ArgumentNullException(nameof(column));
    return new EFCoreFingerprintingStorageAdapter<T>(this, column);
  }

  /// <summary>
  /// Opt-in for nullable timestamp columns. Behaves identically to the
  /// non-nullable overload — null values are treated as "no row"
  /// for <c>MAX</c> aggregation purposes by the database engine.
  /// </summary>
  public EFCoreFingerprintingStorageAdapter<T> WithFingerprintColumn(
    Expression<Func<T, DateTime?>> column
  )
  {
    if (column is null)
      throw new ArgumentNullException(nameof(column));
    return new EFCoreFingerprintingStorageAdapter<T>(this, column);
  }

  internal FlowIO<string> ComputeFingerprint(string columnName) =>
    FlowIO.LiftAsync(
      async ct =>
      {
        var context = GetContext();
        try
        {
          // Two cheap aggregate queries — server-side; never materialises
          // user data. COUNT distinguishes empty tables from tables where
          // MAX(column) is null; MAX detects updates.
          // Through the query customizer, so rows a filter hides don't
          // change the digest.
          var view = View(context);
          var count = await view.CountAsync(ct).ConfigureAwait(false);

          // EF Core's MaxAsync requires a typed selector; build it from
          // the reflected property to support both DateTime and DateTime?.
          var entityParameter = Expression.Parameter(typeof(T), "e");
          var property = typeof(T).GetProperty(
            columnName,
            BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase
          );
          if (property is null)
          {
            throw new InvalidOperationException(
              $"Fingerprint column '{columnName}' not found on entity '{typeof(T).Name}'."
            );
          }
          var memberAccess = Expression.Property(entityParameter, property);

          // Run server-side MAX(...) on the chosen column; convert to a
          // nullable DateTime so empty tables (MAX = null) flow through.
          DateTime? maxValue = null;
          if (count > 0)
          {
            // Cast to DateTime? regardless of column nullability so a
            // single query path covers both DateTime and DateTime?.
            var converted = Expression.Convert(memberAccess, typeof(DateTime?));
            var selector = Expression.Lambda<Func<T, DateTime?>>(converted, entityParameter);
            maxValue = await view.MaxAsync(selector, ct).ConfigureAwait(false);
          }

          var payload = $"{count}:{(maxValue?.Ticks.ToString() ?? "null")}";
          var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(payload));
          return Convert.ToHexString(bytes).ToLowerInvariant();
        }
        finally
        {
          if (_ownsContext)
            await context.DisposeAsync().ConfigureAwait(false);
        }
      },
      source: $"EFCoreStorageAdapter.Fingerprint[{typeof(T).Name}]"
    );

  /// <summary>
  /// Default save: <c>RemoveRange(existing) + AddRange(new)</c>. Reference
  /// this explicitly when composing a custom save delegate that wraps the
  /// default ("custom pre-step + default save").
  /// </summary>
  public static async Task DefaultSave(DbContext context, IEnumerable<T> data, CancellationToken ct)
  {
    var dbSet = context.Set<T>();
    var existing = await dbSet.ToListAsync(ct).ConfigureAwait(false);
    dbSet.RemoveRange(existing);
    await dbSet.AddRangeAsync(data, ct).ConfigureAwait(false);
    await context.SaveChangesAsync(ct).ConfigureAwait(false);
  }

  // ── Internals ─────────────────────────────────────────────────────────

  private async Task<ValidationResult> InspectInternal(
    int sampleSize,
    bool full,
    CancellationToken ct
  )
  {
    var context = GetContext();
    try
    {
      var view = View(context);

      bool hasData;
      try
      {
        hasData = await view.AnyAsync(ct).ConfigureAwait(false);
      }
      catch (Exception ex)
      {
        return ValidationResult.Failure(
          catalogKey: typeof(T).Name,
          errorType: ValidationErrorType.NotFound,
          message: $"Table '{typeof(T).Name}' does not exist or is not accessible",
          details: $"Via {context.GetType().Name} on {GetConnectionDescription(context)}: {ex.Message}"
        );
      }

      // Shape validation runs ahead of emptiness/sampling — a column
      // mismatch is the actionable root cause; emptiness or sample
      // failures downstream of a bad shape are noise.
      var shapeResult = await EFCoreShapeValidator
        .ValidateAsync(context, typeof(T), typeof(T).Name, ct)
        .ConfigureAwait(false);
      // Facet-only drift (numeric(18,6) against numeric) still reads, so the
      // row checks run beside it; the binding reports it as a warning.
      if (EFCoreShapeValidator.BlocksReads(shapeResult))
        return shapeResult;
      return EFCoreShapeValidator.WithFacetDrift(
        shapeResult,
        await InspectRows().ConfigureAwait(false)
      );

      async Task<ValidationResult> InspectRows()
      {
        if (!hasData && !_allowEmptyData)
        {
          return ValidationResult.Failure(
            catalogKey: typeof(T).Name,
            errorType: ValidationErrorType.EmptyDataset,
            message: $"Table '{typeof(T).Name}' is empty and empty data is not allowed",
            details: "Set allowEmptyData: true on the catalog entry if empty tables are valid here."
          );
        }

        if (hasData && (full || sampleSize > 0))
        {
          try
          {
            IQueryable<T> probe = view.AsNoTracking();
            if (!full)
              probe = probe.Take(sampleSize);
            await probe.ToListAsync(ct).ConfigureAwait(false);
          }
          catch (Exception ex)
          {
            return ValidationResult.Failure(
              catalogKey: typeof(T).Name,
              errorType: ValidationErrorType.DeserializationError,
              message: $"Failed to read {(full ? "all" : "sample")} rows from table '{typeof(T).Name}'",
              details: $"Via {context.GetType().Name} on {GetConnectionDescription(context)}: {ex.Message}"
            );
          }
        }

        return ValidationResult.Success();
      }
    }
    finally
    {
      if (_ownsContext)
        await context.DisposeAsync().ConfigureAwait(false);
    }
  }

  private DbContext GetContext()
  {
    if (_injectedContext is not null)
      return _injectedContext;
    if (_contextFactory is not null)
      return _contextFactory();
    throw new InvalidOperationException("EFCoreStorageAdapter has no DbContext source.");
  }

  /// <summary>
  /// Validate that <typeparamref name="T"/> is properly configured in
  /// the DbContext model. Forces EF Core's model build to run, so
  /// configuration errors (missing entity registration, missing key,
  /// array key) surface at adapter-construction time rather than at
  /// first Load/Save.
  /// </summary>
  private static void ValidateEntityConfiguration(DbContext context)
  {
    var entityType = context.Model.FindEntityType(typeof(T));
    if (entityType is null)
    {
      throw new InvalidOperationException(
        $"Entity type '{typeof(T).Name}' is not configured in DbContext '{context.GetType().Name}'. "
          + "Ensure the entity is added to the DbContext model."
      );
    }

    var primaryKey = entityType.FindPrimaryKey();
    if (primaryKey is null)
    {
      throw new InvalidOperationException(
        $"Entity type '{typeof(T).Name}' in DbContext '{context.GetType().Name}' has no primary key. "
          + "Configure one via HasKey() in OnModelCreating."
      );
    }

    var arrayProperty = primaryKey.Properties.FirstOrDefault(p => p.ClrType.IsArray);
    if (arrayProperty is not null)
    {
      throw new InvalidOperationException(
        $"Property '{arrayProperty.Name}' on entity '{typeof(T).Name}' uses array type '{arrayProperty.ClrType.Name}', "
          + "which cannot be used as an EF Core entity key (arrays use reference equality, "
          + "breaking change-tracking). Use a primitive key or a composite of primitives."
      );
    }
  }

  private static string GetConnectionDescription(DbContext context)
  {
    try
    {
      var conn = context.Database.GetDbConnection();
      var dataSource = conn.DataSource;
      var database = conn.Database;
      return string.IsNullOrEmpty(dataSource) ? database : $"{dataSource}/{database}";
    }
    catch
    {
      return "(connection info unavailable)";
    }
  }
}
