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
public sealed class Item<T>
  : IItem<T>,
    ICheckedItem,
    IHasBuiltinChecks,
    IHasResourceChecks,
    IConstrainedItem,
    IHasBindingTraits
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
    BindingTraits? bindingTraits = null,
    ItemConstraints? constraints = null,
    StructuralChecks<T>? structuralChecks = null
  )
  {
    StructuralChecks = structuralChecks ?? StructuralChecks<T>.Standard;
    Constraints = constraints ?? ItemConstraints.Empty;
    BindingTraits =
      bindingTraits
      ?? (storage is MemoryStorageAdapter<T> ? BindingTraits.Memory : BindingTraits.Default);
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

  /// <summary>
  /// The built-in checks the item's binding contributed (ADR 0012); items
  /// built without a binding description get
  /// <see cref="StructuralChecks{T}.Standard"/>.
  /// </summary>
  public StructuralChecks<T> StructuralChecks { get; }

  /// <summary>
  /// The traits of the binding the item was declared with, which decide when
  /// its checks run (ADR 0013). Items built without a binding description
  /// report <see cref="BindingTraits.Default"/>.
  /// </summary>
  public BindingTraits BindingTraits { get; }

  /// <summary>The item's role in the current run (<see cref="CheckRunScope"/>).</summary>
  internal ItemRole RoleWhen(bool writing) =>
    CheckTimings.RoleOf(
      BindingTraits,
      writtenByRun: writing || CheckRunScope.Current?.Writes(Label) == true,
      configuration: StorageKind == CheckTimings.ConfigurationStorageKind
    );

  /// <summary><c>true</c> when some check runs at <paramref name="timing"/> for an item in <paramref name="role"/>.</summary>
  internal bool ChecksAt(CheckAt timing, ItemRole role) =>
    Checks.Any(c => RunsAt(c, timing, role));

  /// <summary>
  /// Evaluate the checks that run at <paramref name="timing"/> for an item in
  /// <paramref name="role"/>, returning the value they judged.
  /// </summary>
  internal ItemReport EvaluateAt(CheckAt timing, ItemRole role, T value, out T evaluated)
  {
    var report = Checks.Evaluate(Label, value, c => RunsAt(c, timing, role), out evaluated);
    LogWarnings(report);
    return report;
  }

  /// <summary>
  /// Start judging a stream of rows against the checks that run at
  /// <paramref name="timing"/> for an item in <paramref name="role"/>.
  /// </summary>
  internal CheckStream BeginStreamAt(CheckAt timing, ItemRole role) =>
    Checks.BeginStream(Label, c => RunsAt(c, timing, role));

  private bool RunsAt(ItemCheck<T> check, CheckAt timing, ItemRole role) =>
    (CheckTimings.Resolve(check.Kind, check.At, role, BindingTraits).At & timing) != 0;

  /// <inheritdoc/>
  public IReadOnlyList<ResourceCheck> ResourceChecks { get; }

  /// <inheritdoc/>
  public IReadOnlyList<ServiceDependency> BindingDependencies { get; }

  /// <inheritdoc/>
  public ItemConstraints Constraints { get; }

  /// <inheritdoc/>
  public StorageTraits AdapterTraits => _storage.Traits;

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
  /// Saves as a one-output step does (ADR 0013): the checks that run
  /// <c>BeforeWrite</c> judge the value first, and a failed
  /// <see cref="CheckSeverity.Error"/> check fails the save with
  /// <see cref="RuntimeError.CheckFailed"/> and nothing is written. Otherwise
  /// the checked snapshot is written (so a lazy sequence is enumerated once),
  /// and the checks that run <c>AfterWrite</c> judge what the store holds.
  /// </remarks>
  public FlowIO<FlowUnit> Save(T data) =>
    HasChecks ? Step.StepOutputs.Save(Step.StepOutputs.Of(this, data)) : WriteUnchecked(data);

  /// <summary>
  /// Save <paramref name="data"/> without running checks, refusing when the
  /// item's constraints forbid writing. The step write hook calls it once the
  /// <c>BeforeWrite</c> checks passed.
  /// </summary>
  internal FlowIO<FlowUnit> WriteUnchecked(T data) =>
    PermitsWrite
      ? _storage.Save(data)
      : FlowIO.Fail<FlowUnit>(
        new RuntimeError.ConstraintViolated(Label, "Save", nameof(StorageTraits.CanWrite))
      );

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
  public IReadOnlyList<CheckTimingRow> ResolveTimings(bool writtenByRun)
  {
    var role = CheckTimings.RoleOf(
      BindingTraits,
      writtenByRun,
      configuration: StorageKind == CheckTimings.ConfigurationStorageKind
    );
    return Checks
      .Select(c => new CheckTimingRow(
        Label,
        c.Label,
        c.Kind,
        c.At,
        role,
        CheckTimings.Possible(c.Kind, role),
        CheckTimings.Resolve(c.Kind, c.At, role, BindingTraits)
      ))
      .ToArray();
  }

  /// <inheritdoc/>
  public bool HasChecksAt(CheckAt timings) => ChecksAt(timings, RoleWhen(writing: false));

  /// <inheritdoc/>
  public FlowIO<ItemReport> RunChecksAt(CheckAt timings, int? sampleRows = null) =>
    _storage
      .Load()
      .Bind(value =>
        FlowIO.Lift(
          () =>
          {
            var role = RoleWhen(writing: false);
            var report = Checks.Evaluate(
              Label,
              value,
              c => RunsAt(c, timings, role),
              out _,
              sampleRows
            );
            LogWarnings(report);
            return report;
          },
          source: $"Item[{Label}].Checks"
        )
      );

  /// <inheritdoc/>
  public ItemReport SkipChecksAt(CheckAt timings, string detail)
  {
    var role = RoleWhen(writing: false);
    var skipped = SkipChecks(detail);
    return new ItemReport(
      Label,
      skipped.Results.Where((_, i) => RunsAt(Checks[i], timings, role)).ToArray()
    );
  }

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

  internal void LogWarnings(ItemReport report)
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
  public FlowIO<BuiltinCheckRun> RunBuiltinChecks(InspectionLevel level, int sampleSize = 100) =>
    StructuralChecks.Run(_storage, level, sampleSize);

  /// <inheritdoc/>
  /// <remarks>The built-in checks at <see cref="InspectionLevel.Shallow"/>.</remarks>
  public FlowIO<ValidationResult> Validate() =>
    RunBuiltinChecks(InspectionLevel.Shallow).Map(run => run.Probe);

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
