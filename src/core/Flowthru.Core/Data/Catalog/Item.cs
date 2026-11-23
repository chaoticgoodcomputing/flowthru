using Flowthru.Data.Quality;
using Flowthru.Data.Storage;
using Flowthru.Validation.Runtime;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Flowthru.Data.Catalog;

/// <summary>
/// Standard catalog item implementation that delegates to a storage
/// adapter. Constructed via the smart constructors in
/// <see cref="ItemFactory"/> (<c>Json</c>, <c>Memory</c>, etc.) — Flow
/// and Catalog Developers don't typically name <see cref="Item{T}"/>
/// directly.
/// </summary>
/// <typeparam name="T">The data type stored at this item.</typeparam>
public sealed class Item<T> : IItem<T>, ICheckedItem, IHasResourceChecks, IConstrainedItem
{
  private readonly IStorageAdapter<T> _storage;
  private readonly ILogger _logger;

  public Item(string label, IStorageAdapter<T> storage)
    : this(label, storage, ItemChecks<T>.Empty, logger: null) { }

  /// <summary>
  /// An item that evaluates <paramref name="checks"/> before every save and,
  /// through <see cref="ICheckedItem.RunChecks"/>, at pre-flight.
  /// </summary>
  internal Item(
    string label,
    IStorageAdapter<T> storage,
    ItemChecks<T> checks,
    ILogger? logger,
    IReadOnlyList<ResourceCheck>? resourceChecks = null,
    IReadOnlyList<ServiceDependency>? bindingDependencies = null,
    ItemConstraints? constraints = null
  )
  {
    Constraints = constraints ?? ItemConstraints.Empty;
    ResourceChecks = resourceChecks ?? [];
    BindingDependencies = bindingDependencies ?? [];
    Label = label ?? throw new ArgumentNullException(nameof(label));
    _storage = storage ?? throw new ArgumentNullException(nameof(storage));
    Checks = checks ?? throw new ArgumentNullException(nameof(checks));
    _logger = logger ?? NullLogger.Instance;
  }

  /// <inheritdoc/>
  public string Label { get; }

  /// <inheritdoc/>
  public NodeTraits Traits => new() { CanInspect = true };

  /// <summary>The underlying storage adapter (exposed for advanced consumers).</summary>
  public IStorageAdapter<T> Storage => _storage;

  /// <summary>The checks declared on this item (ADR 0012).</summary>
  public ItemChecks<T> Checks { get; }

  /// <inheritdoc/>
  public bool HasChecks => Checks.Count > 0;

  /// <inheritdoc/>
  public IReadOnlyList<ResourceCheck> ResourceChecks { get; }

  /// <inheritdoc/>
  public IReadOnlyList<ServiceDependency> BindingDependencies { get; }

  /// <inheritdoc/>
  public ItemConstraints Constraints { get; }

  /// <inheritdoc/>
  public StorageTraits BindingTraits => _storage.Traits;

  /// <summary>
  /// <c>true</c> unless the item's constraints forbid writing, so writes
  /// that bypass <see cref="Save"/> (bulk import, a streaming sink) honor
  /// them too.
  /// </summary>
  internal bool PermitsWrite => Constraints.IsEmpty || Constraints.Apply(_storage.Traits).CanWrite;

  /// <inheritdoc/>
  /// <remarks>Refused when the item's constraints forbid reading.</remarks>
  public FlowIO<T> Load() =>
    Constraints.IsEmpty || Constraints.Apply(_storage.Traits).CanRead
      ? _storage.Load()
      : FlowIO.Fail<T>(
        new RuntimeError.ConstraintViolated(Label, "Load", nameof(StorageTraits.CanRead))
      );

  /// <inheritdoc/>
  /// <remarks>
  /// When the item declares checks, they run first against the value being
  /// written. A failed <see cref="CheckSeverity.Error"/> check fails the save
  /// with <see cref="RuntimeError.CheckFailed"/> and nothing is written.
  /// Otherwise the checked snapshot is written, so a lazy sequence is
  /// enumerated once.
  /// </remarks>
  public FlowIO<FlowUnit> Save(T data)
  {
    if (!PermitsWrite)
      return FlowIO.Fail<FlowUnit>(
        new RuntimeError.ConstraintViolated(Label, "Save", nameof(StorageTraits.CanWrite))
      );
    if (!HasChecks)
      return _storage.Save(data);
    return FlowIO
      .Lift(
        () =>
        {
          var report = Checks.Evaluate(Label, data, out var evaluated);
          return (Report: report, Evaluated: evaluated);
        },
        source: $"Item[{Label}].Checks"
      )
      .Bind(checkedValue =>
      {
        LogWarnings(checkedValue.Report);
        return checkedValue.Report.Errors.FirstOrDefault() is { } error
          ? FlowIO.Fail<FlowUnit>(
            new RuntimeError.CheckFailed(Label, error.Id, error.Label, error.Detail ?? "")
          )
          : _storage.Save(checkedValue.Evaluated);
      });
  }

  /// <inheritdoc/>
  public FlowIO<ItemReport> RunChecks() =>
    _storage
      .Load()
      .Bind(value =>
        FlowIO.Lift(() => Checks.Evaluate(Label, value), source: $"Item[{Label}].Checks")
      )
      .Map(report =>
      {
        LogWarnings(report);
        return report;
      });

  /// <inheritdoc/>
  public ItemReport SkipChecks(string detail) =>
    new(
      Label,
      Checks
        .Select(c => new CheckResult(
          c.Id,
          c.Label,
          c.Severity,
          CheckOutcome.Skipped,
          detail,
          c.ConditionSource,
          []
        ))
        .ToArray()
    );

  private void LogWarnings(ItemReport report)
  {
    foreach (var warning in report.Warnings)
    {
      _logger.LogWarning(
        "  ⚠ {Item}: {Check} ({Detail})",
        report.ItemLabel,
        warning.Label,
        warning.Detail
      );
    }
  }

  /// <inheritdoc/>
  public FlowIO<bool> Exists() => _storage.Exists();

  /// <inheritdoc/>
  public FlowIO<ValidationResult> InspectShallow(int sampleSize = 100) =>
    _storage.InspectShallow(sampleSize);

  /// <inheritdoc/>
  public FlowIO<ValidationResult> InspectDeep() => _storage.InspectDeep();

  /// <inheritdoc/>
  public FlowIO<ValidationResult> InspectTarget() => _storage.InspectTarget();

  /// <inheritdoc/>
  public FlowIO<ValidationResult> Validate() => InspectShallow();

  /// <inheritdoc/>
  public bool HasEfficientCount => _storage is IHasEfficientCount;

  /// <inheritdoc/>
  public FlowIO<int> GetCountAsync() =>
    _storage is IHasEfficientCount counter
      ? counter.GetCountAsync()
      : FlowIO.Fail<int>(new Validation.Runtime.RuntimeError.External(
          $"Item[{Label}].GetCountAsync",
          new InvalidOperationException(
            $"Storage adapter for item '{Label}' (type {_storage.GetType().Name}) "
            + "does not implement IHasEfficientCount.")));

  /// <inheritdoc/>
  public FlowIO<string>? TryGetFingerprint() =>
    _storage is ISupportsFingerprint fingerprintable ? fingerprintable.Fingerprint() : null;

  /// <inheritdoc/>
  public ISupportsBulkExport? TryGetBulkExport() => _storage as ISupportsBulkExport;

  /// <inheritdoc/>
  public ISupportsBulkImport? TryGetBulkImport() =>
    PermitsWrite ? _storage as ISupportsBulkImport : null;

  /// <inheritdoc/>
  public string? StorageKind =>
    _storage is IHasStorageKind kinded ? kinded.StorageKind : null;

  /// <inheritdoc/>
  /// <remarks>
  /// Surfaces the conflict resources an adapter declares via
  /// <see cref="IHasServiceDependencies"/> (a database scope, a
  /// rate-limited endpoint) so the scheduler can gate concurrent steps
  /// that share them. Adapters that don't implement the capability —
  /// every file-backed format — report none, and gating stays a no-op.
  /// A <c>.Constrain</c> that lowers <see cref="StorageTraits.WriteCapacity"/>
  /// or <see cref="StorageTraits.ReadCapacity"/> lowers each dependency that
  /// implements <see cref="ICapacityConstrainable"/> to match, so the
  /// scheduler honors the constrained capacity.
  /// </remarks>
  public IReadOnlyList<ServiceDependency> ServiceDependencies
  {
    get
    {
      if (_storage is not IHasServiceDependencies declarer)
        return [];
      if (Constraints.IsEmpty)
        return declarer.ServiceDependencies;
      var traits = Constraints.Apply(_storage.Traits);
      return declarer
        .ServiceDependencies.Select(dependency =>
          dependency is ServiceDependency.External { Cause: ICapacityConstrainable constrainable }
            ? new ServiceDependency.External(
              constrainable.ClampTo(traits.WriteCapacity, traits.ReadCapacity)
            )
            : dependency
        )
        .ToArray();
    }
  }
}
