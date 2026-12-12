using Flowthru.Data.Storage.EFCore.Internal;
using Flowthru.Prelude;
using Flowthru.Validation.Runtime;
using Microsoft.EntityFrameworkCore;

namespace Flowthru.Data.Storage.EFCore;

/// <summary>
/// Storage adapter for an Entity Framework Core entity that lives in a
/// table holding exactly one row — trained models, configuration
/// snapshots, aggregated metrics, etc. Implements
/// <see cref="IStorageAdapter{T}"/> directly, mirroring the shape of
/// <see cref="EFCoreStorageAdapter{T}"/> but on a single
/// <typeparamref name="T"/> rather than a collection.
/// </summary>
/// <typeparam name="T">Entity type — must be a class configured in the supplied <see cref="DbContext"/>.</typeparam>
/// <remarks>
/// <para>
/// <strong>Save semantics.</strong> Default: <em>replace</em> — the
/// adapter removes every existing row and inserts the supplied entity,
/// leaving exactly one row in the table.
/// </para>
/// <para>
/// <strong>Filtered reads are read-only.</strong> Loading, existence and
/// probes read through the query customizer. A customizer that filters
/// the table makes the adapter read-only (<c>CanWrite = false</c>): the
/// default save removes every row, the ones the filter hides included.
/// </para>
/// <para>
/// <strong>Inspection.</strong> Pre-flight asserts the query holds
/// exactly one row (or zero when <c>allowEmptyData</c> is set).
/// Multiple rows surface as a <see cref="ValidationErrorType.DeserializationError"/>
/// — the table's invariant has been violated by some other writer.
/// </para>
/// </remarks>
public sealed class EFCoreSingleStorageAdapter<T>
  : IStorageAdapter<T>,
    IHasServiceDependencies,
    ISupportsStagedWrite<T>,
    ISupportsProvisioning,
    IHasSingleWriterStore
  where T : class
{
  private readonly DbContext? _injectedContext;
  private readonly Func<DbContext>? _contextFactory;
  private readonly bool _ownsContext;
  private readonly bool _allowEmptyData;
  private readonly Func<IQueryable<T>, IQueryable<T>>? _queryCustomizer;
  private readonly Func<DbContext, T, CancellationToken, Task>? _saveFunc;
  private readonly IReadOnlyList<ServiceDependency> _serviceDependencies;
  private readonly bool _canStage;
  private readonly string? _sharedIdentity;
  private readonly bool _filtered;
  private readonly EFCoreProvisioning _provisioning;

  /// <summary>Adapter with an injected DbContext (caller owns lifetime).</summary>
  public EFCoreSingleStorageAdapter(
    DbContext context,
    bool ownsContext = false,
    bool allowEmptyData = false,
    Func<IQueryable<T>, IQueryable<T>>? queryCustomizer = null,
    Func<DbContext, T, CancellationToken, Task>? saveFunc = null
  )
  {
    _injectedContext = context ?? throw new ArgumentNullException(nameof(context));
    _ownsContext = ownsContext;
    _allowEmptyData = allowEmptyData;
    _queryCustomizer = queryCustomizer;
    _saveFunc = saveFunc;
    _filtered = FilteredQuery.Filters(queryCustomizer);
    var conflict = EFCoreConflictProfile.Probe(context);
    Traits = new StorageTraits { CanWrite = !_filtered };
    _serviceDependencies = new[] { conflict.Dependency };
    _sharedIdentity = EFCoreStaging.SharedIdentity(conflict);
    // The caller owns an injected context, and any transaction on it.
    _canStage = false;
    _provisioning = new EFCoreProvisioning(() => context, false, typeof(T), !_filtered, context);
    EFCoreEntityValidation.Validate<T>(context);
    EFCoreCollectionShapeGuard.Validate(context, queryCustomizer);
  }

  /// <summary>Adapter with a DbContext factory (adapter creates + disposes per operation).</summary>
  public EFCoreSingleStorageAdapter(
    Func<DbContext> contextFactory,
    bool allowEmptyData = false,
    Func<IQueryable<T>, IQueryable<T>>? queryCustomizer = null,
    Func<DbContext, T, CancellationToken, Task>? saveFunc = null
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
    Traits = new StorageTraits { CanWrite = !_filtered };
    _serviceDependencies = new[] { conflict.Dependency };
    _sharedIdentity = EFCoreStaging.SharedIdentity(conflict);
    _canStage = EFCoreStaging.CanStage(context);
    _provisioning = new EFCoreProvisioning(contextFactory, true, typeof(T), !_filtered, context);
    EFCoreEntityValidation.Validate<T>(context);
    EFCoreCollectionShapeGuard.Validate(context, queryCustomizer);
  }

  /// <inheritdoc/>
  public StorageTraits Traits { get; }

  /// <inheritdoc/>
  public IReadOnlyList<ServiceDependency> ServiceDependencies => _serviceDependencies;

  /// <inheritdoc/>
  public FlowIO<T> Load() =>
    FlowIO.LiftAsync(
      async ct =>
      {
        var context = GetContext();
        try
        {
          return await LoadFrom(context, ct).ConfigureAwait(false);
        }
        finally
        {
          if (_ownsContext && _contextFactory is not null)
            await context.DisposeAsync().ConfigureAwait(false);
        }
      },
      source: $"EFCoreSingleStorageAdapter.Load[{typeof(T).Name}]"
    );

  /// <inheritdoc/>
  public FlowIO<FlowUnit> Save(T data)
  {
    if (_filtered)
      return FilteredQuery.RefuseWrite<FlowUnit>(
        $"EFCoreSingleStorageAdapter.Save[{typeof(T).Name}]",
        typeof(T)
      );
    if (!Traits.CanWrite)
    {
      return FlowIO.Fail<FlowUnit>(
        new RuntimeError.External(
          $"EFCoreSingleStorageAdapter.Save[{typeof(T).Name}]",
          new InvalidOperationException(
            "Cannot write through a filtered EF Core query: a filter selects some of "
              + "the table's rows, so replacing them would be ambiguous. Bind the item "
              + "to the whole table to write it, or declare it .ReadOnly()."
          )
        )
      );
    }

    return FlowIO.LiftAsync(
      async ct =>
      {
        EFCoreStaging.RefuseUnstagedBesideStaged(_sharedIdentity, $"The '{typeof(T).Name}' entity");
        var context = GetContext();
        try
        {
          await (_saveFunc ?? DefaultSave)(context, data, ct).ConfigureAwait(false);
          return FlowUnit.Default;
        }
        finally
        {
          if (_ownsContext && _contextFactory is not null)
            await context.DisposeAsync().ConfigureAwait(false);
        }
      },
      source: $"EFCoreSingleStorageAdapter.Save[{typeof(T).Name}]"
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

  /// <inheritdoc/>
  public StorageTable? Table => _provisioning.Table;

  /// <inheritdoc/>
  public FlowIO<IReadOnlyList<StorageObject>> ListNamespace() => _provisioning.ListNamespace();

  /// <inheritdoc/>
  public FlowIO<string?> IdentifyTable(StorageTable table) => _provisioning.IdentifyTable(table);

  /// <inheritdoc/>
  public FlowIO<FlowUnit> DropTable(StorageTable table, string expectedObjectId) =>
    _provisioning.DropTable(table, expectedObjectId);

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
  /// Runs the save inside a transaction; the staged write reads inside it,
  /// publishing commits and discarding rolls back. A custom save runs inside
  /// that transaction, so it must not begin one of its own.
  /// </remarks>
  public FlowIO<IStagedWrite<T>> Stage(T data)
  {
    if (_filtered)
      return FilteredQuery.RefuseWrite<IStagedWrite<T>>(
        $"EFCoreSingleStorageAdapter.Stage[{typeof(T).Name}]",
        typeof(T)
      );
    if (!_canStage || _contextFactory is null)
    {
      return FlowIO.Fail<IStagedWrite<T>>(
        new RuntimeError.External(
          $"EFCoreSingleStorageAdapter.Stage[{typeof(T).Name}]",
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
      $"EFCoreSingleStorageAdapter.Stage[{typeof(T).Name}]"
    );
  }

  private async Task<T> LoadFrom(DbContext context, CancellationToken ct)
  {
    var entity = await View(context).SingleAsync(ct).ConfigureAwait(false);
    // Detach so the caller can mutate without disturbing the context's
    // change tracker (and so the entity survives DbContext disposal).
    context.Entry(entity).State = EntityState.Detached;
    return entity;
  }

  /// <summary>The rows the item reads: the table through the query customizer.</summary>
  private IQueryable<T> View(DbContext context) =>
    _queryCustomizer is not null ? _queryCustomizer(context.Set<T>()) : context.Set<T>();

  /// <inheritdoc/>
  /// <remarks><c>true</c> when the query holds exactly one row.</remarks>
  public FlowIO<bool> Exists() =>
    FlowIO.LiftAsync(
      async ct =>
      {
        var context = GetContext();
        try
        {
          return await View(context).CountAsync(ct).ConfigureAwait(false) == 1;
        }
        finally
        {
          if (_ownsContext && _contextFactory is not null)
            await context.DisposeAsync().ConfigureAwait(false);
        }
      },
      source: $"EFCoreSingleStorageAdapter.Exists[{typeof(T).Name}]"
    );

  /// <inheritdoc/>
  public FlowIO<ValidationResult> ProbeSample(int sampleSize) =>
    FlowIO.LiftAsync(
      async ct => await InspectInternal(ct).ConfigureAwait(false),
      source: $"EFCoreSingleStorageAdapter.ProbeSample[{typeof(T).Name}]"
    );

  /// <inheritdoc/>
  public FlowIO<ValidationResult> ProbeAllRows() =>
    // Single-entity storage holds at most one row — deep == shallow.
    ProbeSample(sampleSize: 0);

  /// <inheritdoc/>
  public FlowIO<ValidationResult> ProbeWriteTarget() =>
    FlowIO.LiftAsync(
      async ct =>
      {
        var context = GetContext();
        try
        {
          try
          {
            await context.Set<T>().AnyAsync(ct).ConfigureAwait(false);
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
          if (_ownsContext && _contextFactory is not null)
            await context.DisposeAsync().ConfigureAwait(false);
        }
      },
      source: $"EFCoreSingleStorageAdapter.ProbeWriteTarget[{typeof(T).Name}]"
    );

  /// <summary>
  /// Default save: <c>RemoveRange(existing) + Add(new) + SaveChanges</c>.
  /// Reference this explicitly when wrapping it in a custom save delegate.
  /// </summary>
  public static async Task DefaultSave(DbContext context, T data, CancellationToken ct)
  {
    var dbSet = context.Set<T>();
    var existing = await dbSet.ToListAsync(ct).ConfigureAwait(false);
    if (existing.Count > 0)
      dbSet.RemoveRange(existing);
    await dbSet.AddAsync(data, ct).ConfigureAwait(false);
    await context.SaveChangesAsync(ct).ConfigureAwait(false);
  }

  // ── Internals ─────────────────────────────────────────────────────────

  private async Task<ValidationResult> InspectInternal(CancellationToken ct)
  {
    var context = GetContext();
    try
    {
      var view = View(context);

      int count;
      try
      {
        count = await view.CountAsync(ct).ConfigureAwait(false);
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
        if (count == 0 && !_allowEmptyData)
        {
          return ValidationResult.Failure(
            catalogKey: typeof(T).Name,
            errorType: ValidationErrorType.EmptyDataset,
            message: $"Table '{typeof(T).Name}' is empty",
            details: "Single-entity storage requires exactly one row."
          );
        }

        if (count > 1)
        {
          return ValidationResult.Failure(
            catalogKey: typeof(T).Name,
            errorType: ValidationErrorType.DeserializationError,
            message: $"Table '{typeof(T).Name}' contains {count} rows",
            details: "Single-entity storage requires exactly one row."
          );
        }

        if (count == 0)
          return ValidationResult.Success();

        try
        {
          var entity = await view.SingleAsync(ct).ConfigureAwait(false);
          context.Entry(entity).State = EntityState.Detached;
        }
        catch (Exception ex)
        {
          return ValidationResult.Failure(
            catalogKey: typeof(T).Name,
            errorType: ValidationErrorType.DeserializationError,
            message: $"Failed to load entity from table '{typeof(T).Name}'",
            details: $"Via {context.GetType().Name} on {GetConnectionDescription(context)}: {ex.Message}"
          );
        }

        return ValidationResult.Success();
      }
    }
    finally
    {
      if (_ownsContext && _contextFactory is not null)
        await context.DisposeAsync().ConfigureAwait(false);
    }
  }

  /// <summary>
  /// The entity's fingerprint by <paramref name="columnName"/>
  /// (<see cref="EFCoreFingerprint"/>), over the item's query.
  /// </summary>
  internal FlowIO<string> ComputeFingerprint(string columnName) =>
    FlowIO.LiftAsync(
      async ct =>
      {
        var context = GetContext();
        try
        {
          return await EFCoreFingerprint
            .ComputeAsync(View(context), columnName, ct)
            .ConfigureAwait(false);
        }
        finally
        {
          if (_ownsContext && _contextFactory is not null)
            await context.DisposeAsync().ConfigureAwait(false);
        }
      },
      source: $"EFCoreSingleStorageAdapter.Fingerprint[{typeof(T).Name}]"
    );

  private DbContext GetContext()
  {
    if (_injectedContext is not null)
      return _injectedContext;
    if (_contextFactory is not null)
      return _contextFactory();
    throw new InvalidOperationException("EFCoreSingleStorageAdapter has no DbContext source.");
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

/// <summary>
/// Shared entity-configuration validation used by both EFCore
/// adapters. Lifted out of the per-adapter implementations so the
/// "ensure the entity is registered, has a key, and the key isn't an
/// array" check is one source of truth.
/// </summary>
internal static class EFCoreEntityValidation
{
  public static void Validate<T>(DbContext context)
    where T : class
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
}
