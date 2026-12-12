using Flowthru.Data.Quality;
using Flowthru.Data.Storage;
using Flowthru.Validation.Runtime;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Flowthru.Data.Catalog;

/// <summary>
/// Standard catalog item implementation that delegates to a storage
/// adapter. A catalog builds one for each declaration,
/// <c>Declare(Item.Of&lt;T&gt;("label")…Bind(…))</c>; Flow and Catalog
/// Developers don't name <see cref="Item{T}"/> directly.
/// </summary>
/// <typeparam name="T">The data type stored at this item.</typeparam>
public sealed class Item<T>
  : IItem<T>,
    ICheckedItem,
    IHasBuiltinChecks,
    IHasResourceChecks,
    IConstrainedItem,
    IHasBindingTraits,
    IImplicitlyBoundItem,
    IStagesWrites,
    IWapItem,
    IProvisionedItem,
    ISingleWriterOutput,
    IDeclaredItem,
    IReleasableItem
{
  private readonly IStorageAdapter<T> _storage;
  private readonly ILogger _logger;

  /// <summary>
  /// An item Core keeps for itself over <paramref name="storage"/>, with no
  /// declaration: no checks and no capabilities.
  /// </summary>
  internal Item(string label, IStorageAdapter<T> storage)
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
    StructuralChecks<T>? structuralChecks = null,
    ItemObservations<T>? observations = null,
    BuiltinCheckSet? builtins = null
  )
  {
    Builtins = builtins ?? BuiltinCheckSet.Empty;
    StructuralChecks = structuralChecks ?? StructuralChecks<T>.Standard;
    Observations = observations ?? ItemObservations<T>.Empty;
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

  /// <summary>The logger the item reports check results to.</summary>
  internal ILogger Logger => _logger;

  /// <inheritdoc/>
  public NodeTraits Traits => new() { CanInspect = true };

  /// <inheritdoc/>
  ItemChecking IItem.Checking => new(this, new AccessPath.InMemory());

  /// <summary>
  /// The views the item's declaration opted into (<c>.Streamable()</c>, …),
  /// built for the selected environment's binding.
  /// <see cref="ItemCapabilities.None"/> for an item that opted into none.
  /// </summary>
  internal ItemCapabilities Capabilities { get; init; } = ItemCapabilities.None;

  /// <summary>
  /// The staging the item's binding offers for the selected environment,
  /// read from its halves' capability interfaces. <see cref="ItemStaging{T}.None"/>
  /// for an item Core keeps for itself.
  /// </summary>
  internal ItemStaging<T> Staging { get; init; } = ItemStaging<T>.None;

  bool IStagesWrites.StagesWrites => Staging.StagesWrites;

  /// <summary>
  /// <c>true</c> when a step's write to this item stages: a check judges it
  /// after the write, the item may be written, and its binding stages
  /// writes here. Otherwise a step saves it directly.
  /// </summary>
  internal bool StagesStepWrite =>
    ChecksAt(CheckAt.AfterWrite, RoleWhen(writing: true)) && PermitsWrite && Staging.StagesWrites;

  bool ISingleWriterOutput.StagesStepWrite => StagesStepWrite;

  string? ISingleWriterOutput.SingleWriterStore =>
    PermitsWrite && _storage is IHasSingleWriterStore store ? store.SingleWriterStore : null;

  /// <summary>
  /// <c>true</c> when a write through one of this item's views stages: a
  /// check judges it at write (before or after), the item may be written, and
  /// the view can stage that write (<paramref name="viewStages"/>). The views
  /// stage an engine's write only then; otherwise they write directly.
  /// </summary>
  internal bool StagesViewWrite(bool viewStages)
  {
    if (!viewStages || !PermitsWrite)
      return false;
    var role = RoleWhen(writing: true);
    return ChecksAt(CheckAt.BeforeWrite, role) || ChecksAt(CheckAt.AfterWrite, role);
  }

  /// <summary>
  /// The staging item the declaration gave this item (<c>.Staged()</c>), or
  /// <c>null</c>: a step that writes this item writes it instead, and Core
  /// publishes it here.
  /// </summary>
  internal Item<T>? StagingItem { get; init; }

  /// <summary>
  /// The item this staging item publishes to; <c>null</c> unless this is a
  /// staging item. Set once, by the catalog that declares both.
  /// </summary>
  internal Item<T>? PublishesTo { get; set; }

  /// <summary>Set by the catalog when the declaration says <c>.Transient()</c>.</summary>
  internal bool IsTransient { get; init; }

  IItem? IWapItem.StagingItem => StagingItem;

  IItem? IWapItem.PublishesTo => PublishesTo;

  bool IWapItem.IsTransient => IsTransient;

  string IWapItem.StoreName => _storage.GetType().Name;

  string IProvisionedItem.StoreName => StoreName;

  private string StoreName =>
    _storage.GetType() is { IsGenericType: true } generic
      ? generic.Name[..generic.Name.IndexOf('`')]
      : _storage.GetType().Name;

  // A store provisions for itself; a file binding's medium (a database
  // document) provisions for the format over it.
  ISupportsProvisioning? IProvisionedItem.Provisioning =>
    _storage as ISupportsProvisioning
    ?? (_storage as IHasStorageMedium)?.Medium as ISupportsProvisioning;

  // The delete .Transient() declared: its binding's medium half built it, so
  // an item that isn't transient has none, whatever its adapter can do.
  private ISupportsDelete? DeclaredDelete =>
    Capabilities.Get<ISupportsDelete>(ItemCapability.Transient);

  bool IWapItem.CanDelete => DeclaredDelete is { CanDelete: true };

  FlowIO<FlowUnit> IWapItem.Delete() =>
    DeclaredDelete is { } deletable
      ? deletable.Delete()
      : FlowIO.Fail<FlowUnit>(
        new RuntimeError.External(
          $"Item[{Label}].Delete",
          new InvalidOperationException(
            $"Item '{Label}' isn't declared .Transient(), so Core doesn't delete what it stores."
          )
        )
      );

  Flow.PublishPair IWapItem.PublishPair() =>
    PublishesTo is { } target
      ? new Flow.PublishPair<T>(this, target)
      : throw new InvalidOperationException($"Item '{Label}' isn't a staging item.");

  /// <summary>Set by the catalog when the declaration has no <c>.Bind</c>.</summary>
  internal bool BoundImplicitly { get; init; }

  /// <summary>
  /// The effective binding the catalog bound the item with, as
  /// <c>catalog list</c> shows it; <c>null</c> for an item Core keeps for
  /// itself or a fixture's.
  /// </summary>
  internal BindingListing? BindingListing { get; init; }

  BindingListing? IDeclaredItem.Binding => BindingListing;

  bool IImplicitlyBoundItem.BoundImplicitly => BoundImplicitly;

  /// <summary>The underlying storage adapter (exposed for advanced consumers).</summary>
  public IStorageAdapter<T> Storage => _storage;

  /// <summary>The checks declared on this item.</summary>
  public ItemChecks<T> Checks { get; }

  /// <inheritdoc/>
  public bool HasChecks => Checks.Count > 0;

  /// <summary>The observations declared on this item.</summary>
  public ItemObservations<T> Observations { get; }

  /// <inheritdoc/>
  public bool HasObservations => Observations.Count > 0;

  /// <summary><c>true</c> when the item declares a check or an observation.</summary>
  internal bool HasChecksOrObservations => HasChecks || HasObservations;

  /// <summary>
  /// The built-in checks the item's binding contributed; items
  /// built without a binding description get
  /// <see cref="StructuralChecks{T}.Standard"/>.
  /// </summary>
  public StructuralChecks<T> StructuralChecks { get; }

  /// <inheritdoc/>
  /// <remarks>
  /// The anchor's: "should exist" unless the item opted out, plus what it
  /// declares (<c>.CheckConformsToSchema()</c> and the like).
  /// </remarks>
  public BuiltinCheckSet Builtins { get; }

  /// <summary>
  /// The traits of the binding the item was declared with, which decide when
  /// its checks run. Items built without a binding description
  /// report <see cref="BindingTraits.Default"/>.
  /// </summary>
  public BindingTraits BindingTraits { get; }

  /// <summary>
  /// The item's role in a run that writes it (<paramref name="writing"/>: a
  /// step of the run writes it, as <see cref="Flow.RunState"/> says) or only
  /// reads it.
  /// </summary>
  internal ItemRole RoleWhen(bool writing) =>
    CheckTimings.RoleOf(
      BindingTraits,
      writtenByRun: writing,
      configuration: StorageKind == CheckTimings.ConfigurationStorageKind
    );

  /// <summary><c>true</c> when some check runs at <paramref name="timing"/> for an item in <paramref name="role"/>.</summary>
  internal bool ChecksAt(CheckAt timing, ItemRole role) => Checks.Any(c => RunsAt(c, timing, role));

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

  private bool RunsAt(ItemObservation<T> observation, CheckAt timing, ItemRole role) =>
    (ObservationTimings.Resolve(observation.At, role, BindingTraits).At & timing) != 0;

  /// <summary><c>true</c> when some observation runs at <paramref name="timing"/> for an item in <paramref name="role"/>.</summary>
  internal bool ObservesAt(CheckAt timing, ItemRole role) =>
    Observations.Any(o => RunsAt(o, timing, role));

  /// <summary>
  /// Compute the observations that run at <paramref name="timing"/> against a
  /// value in hand (a step's output before it's written), returning the
  /// snapshot they read. Nothing is reported until <see cref="Settle"/>.
  /// </summary>
  internal IReadOnlyList<ObservationResult> ObserveAt(
    CheckAt timing,
    ItemRole role,
    T value,
    out T evaluated
  ) => Observations.Observe(Label, value, o => RunsAt(o, timing, role), out evaluated);

  /// <summary>The observations that run at <paramref name="timing"/> for an item in <paramref name="role"/>.</summary>
  internal ItemObservation<T>[] ObservationsAt(CheckAt timing, ItemRole role) =>
    Observations.Where(o => RunsAt(o, timing, role)).ToArray();

  /// <summary>
  /// Compute the observations that run at <paramref name="timing"/> against
  /// what's stored, through a separate read (after a write or a streamed
  /// transfer), reusing values cached against the stored fingerprint. Never
  /// fails: a read that fails yields results carrying the error.
  /// </summary>
  internal async Task<IReadOnlyList<ObservationResult>> ObserveStoredAsync(
    CheckAt timing,
    ItemRole role,
    Flow.RunState run,
    CancellationToken ct
  )
  {
    var selected = ObservationsAt(timing, role);
    if (selected.Length == 0)
      return [];
    var cache = run.Checks;
    var fingerprint = cache is null ? null : await FingerprintAsync(ct).ConfigureAwait(false);
    var reused = ReusedObservations(selected, cache, fingerprint);
    IReadOnlyList<ObservationResult> computed = [];
    if (selected.Length > reused.Count)
    {
      var pending = selected.Where(o => !reused.ContainsKey(o)).ToHashSet();
      try
      {
        computed = await _storage.Load().Run(ct).ConfigureAwait(false) switch
        {
          EffResult<T>.Success ok => Observations.Observe(Label, ok.Value, pending.Contains, out _),
          EffResult<T>.Failure f => Unobserved(pending, f.Error.Message, run.Clock),
        };
      }
      catch (Exception ex) when (ex is not OperationCanceledException)
      {
        computed = Unobserved(pending, ex.Message, run.Clock);
      }
    }
    return Settle(selected, reused, computed, fingerprint, run);
  }

  private IReadOnlyList<ObservationResult> Unobserved(
    IEnumerable<ItemObservation<T>> observations,
    string why,
    TimeProvider clock
  )
  {
    var now = clock.GetUtcNow();
    return observations
      .Select(o => new ObservationResult(Label, o.Id, o.Label, null, null, now)
      {
        Error = $"the stored data couldn't be read: {why}",
      })
      .ToArray();
  }

  /// <summary>The cached values that stand in for computing <paramref name="selected"/>.</summary>
  private Dictionary<ItemObservation<T>, ObservationResult> ReusedObservations(
    IEnumerable<ItemObservation<T>> selected,
    Caching.CheckCache? cache,
    string? fingerprint
  )
  {
    var reused = new Dictionary<ItemObservation<T>, ObservationResult>();
    if (cache is null)
      return reused;
    foreach (var observation in selected)
    {
      if (
        cache.ReusableObservation(Label, observation.Id, observation.DefinitionHash, fingerprint) is
        { } entry
      )
        reused[observation] = new ObservationResult(
          Label,
          observation.Id,
          observation.Label,
          null,
          entry.Value,
          entry.RecordedAt
        )
        {
          Reused = true,
        };
    }
    return reused;
  }

  /// <summary>
  /// Every selected observation's result in declaration order: the computed
  /// ones recorded in the run's check cache against <paramref name="fingerprint"/>
  /// (when the item has one), and all of them added to the run's
  /// <see cref="ObservationLog"/>.
  /// </summary>
  internal IReadOnlyList<ObservationResult> Settle(
    IReadOnlyList<ItemObservation<T>> selected,
    IReadOnlyDictionary<ItemObservation<T>, ObservationResult> reused,
    IReadOnlyList<ObservationResult> computed,
    string? fingerprint,
    Flow.RunState run
  )
  {
    var results = selected
      .Select(o =>
        reused.TryGetValue(o, out var cached) ? cached : computed.FirstOrDefault(r => r.Id == o.Id)
      )
      .OfType<ObservationResult>()
      .ToArray();
    if (run.Checks is { } cache && fingerprint is not null)
    {
      foreach (var result in computed)
      {
        if (
          result is { Error: null, Json: { } json }
          && selected.FirstOrDefault(o => o.Id == result.Id) is { } observation
        )
          cache.RecordObservation(
            Label,
            observation.Id,
            observation.DefinitionHash,
            fingerprint,
            json,
            result.RecordedAt
          );
      }
    }
    if (results.Length > 0)
      run.Observations.Add(results);
    return results;
  }

  /// <inheritdoc/>
  public IReadOnlyList<ResourceCheck> ResourceChecks { get; }

  /// <inheritdoc/>
  public IReadOnlyList<ServiceDependency> BindingDependencies { get; }

  /// <inheritdoc/>
  public ItemConstraints Constraints { get; }

  /// <summary>
  /// <c>true</c> unless the item is declared <c>.ReadOnly()</c>, so writes
  /// that bypass <see cref="Save"/> (bulk import, a streaming sink) honor it
  /// too.
  /// </summary>
  internal bool PermitsWrite => !Constraints.ReadOnly;

  /// <summary>
  /// <c>true</c> unless the item is declared <c>.WriteOnly()</c>. Paths that
  /// bypass <see cref="Load"/> (a streamed read) honor it too.
  /// </summary>
  internal bool PermitsRead => !Constraints.WriteOnly;

  ItemCapabilities IDeclaredItem.Capabilities => Capabilities;

  bool IDeclaredItem.PermitsRead => PermitsRead;

  bool IDeclaredItem.PermitsWrite => PermitsWrite;

  /// <inheritdoc/>
  /// <remarks>Refused when the item is declared <c>.WriteOnly()</c>.</remarks>
  public FlowIO<T> Load() =>
    PermitsRead
      ? _storage.Load()
      : FlowIO.Fail<T>(
        new RuntimeError.ConstraintViolated(Label, "Load", nameof(ItemConstraints.WriteOnly))
      );

  /// <inheritdoc/>
  /// <remarks>
  /// Saves as a one-output step does: the checks that run
  /// <c>BeforeWrite</c> judge the value first, and a failed
  /// <see cref="CheckSeverity.Error"/> check fails the save with
  /// <see cref="RuntimeError.CheckFailed"/> and nothing is written. Otherwise
  /// the checked snapshot is written (so a lazy sequence is enumerated once),
  /// and the checks that run <c>AfterWrite</c> judge what the store holds.
  /// Outside a step nothing is cached and no mark is read or recorded; a step
  /// saves through its run (<see cref="Step.StepOutputs.Save"/>).
  /// </remarks>
  public FlowIO<FlowUnit> Save(T data) =>
    HasChecksOrObservations
      ? Step.StepOutputs.Save(Flow.StepRun.None, Step.StepOutputs.Of(this, data))
      : WriteUnchecked(data);

  /// <summary>
  /// Save <paramref name="data"/> without running checks, refusing when the
  /// item is declared <c>.ReadOnly()</c>. The step write hook calls it once the
  /// <c>BeforeWrite</c> checks passed.
  /// </summary>
  internal FlowIO<FlowUnit> WriteUnchecked(T data) =>
    PermitsWrite
      ? _storage.Save(data)
      : FlowIO.Fail<FlowUnit>(
        new RuntimeError.ConstraintViolated(Label, "Save", nameof(ItemConstraints.ReadOnly))
      );

  /// <inheritdoc/>
  public FlowIO<ItemReport> RunChecks() =>
    _storage
      .Load()
      .Bind(value =>
        FlowIO.Lift(
          () =>
          {
            var report = Checks.Evaluate(Label, value, _ => true, out var evaluated);
            return new ItemReport(
              Label,
              report.Results,
              Observations.Observe(Label, evaluated, _ => true, out _)
            );
          },
          source: $"Item[{Label}].Checks"
        )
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
    var builtinRole = BuiltinChecks.RoleOf(
      BindingTraits,
      writtenByRun,
      configuration: StorageKind == CheckTimings.ConfigurationStorageKind
    );
    // A default built-in the item's role gives no timing (an item the run
    // writes has nothing stored to probe before it) isn't a row: the item
    // never declared it, and it never runs.
    var builtins = Builtins
      .Where(b => !b.IsDefault || b.Resolve(builtinRole).At != CheckTimings.None)
      .Select(b => new CheckTimingRow(
        Label,
        b.Label,
        CheckKind.Builtin,
        b.At,
        builtinRole,
        BuiltinChecks.Possible(b.Kind, builtinRole),
        b.Resolve(builtinRole)
      ));
    var declared = Checks.Select(c => new CheckTimingRow(
      Label,
      c.Label,
      c.Kind,
      c.At,
      role,
      CheckTimings.Possible(c.Kind, role),
      CheckTimings.Resolve(c.Kind, c.At, role, BindingTraits)
    ));
    var observed = Observations.Select(o => new CheckTimingRow(
      Label,
      o.Label,
      CheckKind.Dataset,
      o.At,
      role,
      ObservationTimings.Possible(role),
      ObservationTimings.Resolve(o.At, role, BindingTraits)
    )
    {
      Entry = CheckMatrixEntry.Observation,
    });
    return [.. builtins, .. declared, .. observed];
  }

  /// <inheritdoc/>
  public bool HasChecksAt(CheckAt timings) =>
    ChecksAt(timings, RoleWhen(writing: false)) || ObservesAt(timings, RoleWhen(writing: false));

  /// <inheritdoc/>
  public FlowIO<ItemReport> RunStoredChecks(
    CheckAt timings,
    bool writtenByRun,
    Flow.RunState run,
    int? sampleRows = null
  ) =>
    FlowIO
      .LiftAsync(
        ct =>
          LoadCheckedAsync(timings, RoleWhen(writtenByRun), sampleRows, needValue: false, run, ct),
        source: $"Item[{Label}].Checks"
      )
      .Bind(loaded =>
        loaded is EffResult<(T, ItemReport)>.Success ok
          ? FlowIO.Pure(ok.Value.Item2)
          : FlowIO.Fail<ItemReport>(((EffResult<(T, ItemReport)>.Failure)loaded).Error)
      );

  /// <summary>
  /// Load what's stored and judge it with the checks that run at
  /// <paramref name="timings"/> for an item in <paramref name="role"/>,
  /// reusing cached passes: with a check cache in <paramref name="run"/>,
  /// a check whose pass was recorded against the stored fingerprint and its
  /// current definition doesn't run, and nothing is loaded when no check
  /// is left to run (unless <paramref name="needValue"/>). Outcomes judged on
  /// every row are recorded; a sample's aren't. The observations that run at
  /// <paramref name="timings"/> are computed on the same snapshot (never on a
  /// sample), or reused from the cache the same way.
  /// </summary>
  /// <returns>
  /// The value the checks judged (<c>default</c> when nothing was loaded) and
  /// the report, with reused checks reported Passed and <see cref="CheckResult.Reused"/>; or the load's failure.
  /// </returns>
  internal async Task<EffResult<(T Value, ItemReport Report)>> LoadCheckedAsync(
    CheckAt timings,
    ItemRole role,
    int? sampleRows,
    bool needValue,
    Flow.RunState run,
    CancellationToken ct
  )
  {
    var selected = Checks.Where(c => RunsAt(c, timings, role)).ToArray();
    // A sample doesn't describe the stored data, so nothing is observed on one.
    var observing = sampleRows is null ? ObservationsAt(timings, role) : [];
    var cache = run.Checks;
    var fingerprint =
      cache is null || selected.Length + observing.Length == 0
        ? null
        : await FingerprintAsync(ct).ConfigureAwait(false);
    var reused = selected
      .Where(c => cache?.CanReuse(Label, c.Id, c.DefinitionHash, fingerprint, c.Ttl) == true)
      .ToHashSet();
    var reusedObservations = ReusedObservations(observing, cache, fingerprint);
    var allReused = selected.Length == reused.Count && observing.Length == reusedObservations.Count;

    if (allReused && !needValue)
    {
      var cached = Settle(observing, reusedObservations, [], fingerprint, run);
      return new EffResult<(T, ItemReport)>.Success(
        (default!, Report(new ItemReport(Label, []), cached))
      );
    }

    // A sample is read through the binding's stream when it has one, so only
    // the sampled rows are read rather than the whole item.
    if (
      sampleRows is { } sample
      && !needValue
      && selected.Length > reused.Count
      && SampleThroughStream(c => selected.Contains(c) && !reused.Contains(c), sample)
        is { } sampling
    )
    {
      var sampled = await sampling.Run(ct).ConfigureAwait(false);
      if (sampled is not EffResult<ItemReport>.Success judged)
        return new EffResult<(T, ItemReport)>.Failure(
          ((EffResult<ItemReport>.Failure)sampled).Error
        );
      LogWarnings(judged.Value);
      return new EffResult<(T, ItemReport)>.Success((default!, Report(judged.Value, [])));
    }

    var load = await (needValue ? Load() : _storage.Load()).Run(ct).ConfigureAwait(false);
    if (load is not EffResult<T>.Success loaded)
      return new EffResult<(T, ItemReport)>.Failure(((EffResult<T>.Failure)load).Error);

    var evaluated = loaded.Value;
    var ran = new ItemReport(Label, []);
    if (selected.Length > reused.Count)
    {
      ran = Checks.Evaluate(
        Label,
        loaded.Value,
        c => selected.Contains(c) && !reused.Contains(c),
        out evaluated,
        sampleRows
      );
      LogWarnings(ran);
      if (sampleRows is null)
        cache?.Record(ran, Checks, fingerprint);
    }
    var computed = Observations.Observe(
      Label,
      evaluated,
      o => observing.Contains(o) && !reusedObservations.ContainsKey(o),
      out evaluated
    );
    var observed = Settle(observing, reusedObservations, computed, fingerprint, run);
    return new EffResult<(T, ItemReport)>.Success((evaluated, Report(ran, observed)));

    // Every selected check's result, in declaration order.
    ItemReport Report(ItemReport ranReport, IReadOnlyList<ObservationResult> observations) =>
      new(
        Label,
        selected
          .Select(c =>
            reused.Contains(c)
              ? new CheckResult(
                c.Id,
                c.Label,
                c.Severity,
                CheckOutcome.Passed,
                null,
                c.ConditionSource,
                []
              )
              {
                Reused = true,
              }
              : ranReport.Results.First(r => r.Id == c.Id)
          )
          .ToArray(),
        observations
      );
  }

  /// <summary>
  /// Judge the first <paramref name="rows"/> stored rows with the checks
  /// <paramref name="include"/> selects, pulled through the streaming view
  /// the declaration opted into (<c>.Streamable()</c>); <c>null</c> when the
  /// item isn't declared streamable, a selected check needs the whole value,
  /// or the item is declared <c>.WriteOnly()</c>. Only an item <c>T</c> that an
  /// <c>IEnumerable&lt;TRow&gt;</c> can be assigned to streams; a
  /// <c>List&lt;TRow&gt;</c>, array or <c>IReadOnlyList&lt;TRow&gt;</c> item
  /// falls back to a full load (documented on <see cref="CheckAt.PreFlightSample"/>).
  /// </summary>
  private FlowIO<ItemReport>? SampleThroughStream(Func<ItemCheck<T>, bool> include, int rows)
  {
    if (!PermitsRead || Capabilities.Get<object>(ItemCapability.Streamable) is not { } declared)
      return null;
    var view = declared
      .GetType()
      .GetInterfaces()
      .FirstOrDefault(i =>
        i.IsGenericType
        && i.GetGenericTypeDefinition() == typeof(ISupportsStreamingView<>)
        && typeof(T).IsAssignableFrom(
          typeof(IEnumerable<>).MakeGenericType(i.GetGenericArguments())
        )
      );
    if (view is null)
      return null;
    var checks = Checks.BeginStream(Label, include);
    if (!checks.StreamsEvery)
      return null;
    return (FlowIO<ItemReport>?)
      SampleViaMethod
        .MakeGenericMethod(view.GetGenericArguments())
        .Invoke(null, [declared, checks, rows]);
  }

  private static readonly System.Reflection.MethodInfo SampleViaMethod = typeof(Item<T>).GetMethod(
    nameof(SampleVia),
    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static
  )!;

  private static FlowIO<ItemReport> SampleVia<TRow>(
    ISupportsStreamingView<TRow> view,
    CheckStream checks,
    int rows
  )
    where TRow : notnull =>
    view.OpenStreamingSource()
      .Take(rows)
      .Compile()
      .Fold(
        checks,
        static (judging, row) =>
        {
          judging.Add(row);
          return judging;
        }
      )
      .Map(judged => judged.Settle());

  /// <summary>
  /// <paramref name="source"/> (this item's rows, streamed) judged as it's
  /// pulled by the checks that run at <paramref name="timing"/> for an item
  /// the run reads (streaming mode), reusing cached passes and
  /// recording what a full read settles. The source itself when no
  /// check is left to run. A dataset check that can't be honored on a
  /// streamed read (<see cref="CheckHonoring"/>: the reading step's outputs
  /// don't all stage) is left out; pre-flight reports an explicit request
  /// for one.
  /// </summary>
  internal FlowIO<FlowSource<TRow>> JudgeStreamAt<TRow>(
    CheckAt timing,
    FlowSource<TRow> source,
    Flow.StepRun step
  )
  {
    var role = RoleWhen(step.Run.Writes(Label));
    var staged = step.OutputsStaged;
    var selected = Checks
      .Where(c => RunsAt(c, timing, role))
      .Where(c =>
        CheckHonoring.Resolve(c.Kind, timing, new AccessPath.Streamed(), staged)
          is not Honoring.Unsupported
      )
      .ToArray();
    if (selected.Length == 0)
      return FlowIO.Pure(source);
    return FlowIO.LiftAsync(
      async ct =>
      {
        var cache = step.Run.Checks;
        var fingerprint = cache is null ? null : await FingerprintAsync(ct).ConfigureAwait(false);
        var pending = selected
          .Where(c => cache?.CanReuse(Label, c.Id, c.DefinitionHash, fingerprint, c.Ttl) != true)
          .ToHashSet();
        if (pending.Count == 0)
          return source;
        return CheckingSource.Judge(
          source,
          () => Checks.BeginStream(Label, pending.Contains),
          timing,
          report =>
          {
            LogWarnings(report);
            cache?.Record(report, Checks, fingerprint);
          }
        );
      },
      source: $"Item[{Label}].Checks"
    );
  }

  /// <summary>The stored data's fingerprint; <c>null</c> when the storage has none or the probe fails.</summary>
  internal async Task<string?> FingerprintAsync(CancellationToken ct) =>
    Facets.Fingerprint?.Fingerprint() is { } probe
    && await probe.Run(ct).ConfigureAwait(false) is EffResult<string>.Success ok
      ? ok.Value
      : null;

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

  bool IReleasableItem.HoldsValueInMemory => _storage is MemoryStorageAdapter<T>;

  void IReleasableItem.Release(string why) => (_storage as MemoryStorageAdapter<T>)?.Release(why);

  /// <inheritdoc/>
  public FlowIO<BuiltinCheckRun> RunBuiltinChecks(BuiltinProbe probe, int sampleSize = 100) =>
    StructuralChecks.Run(_storage, probe, sampleSize);

  /// <inheritdoc/>
  /// <remarks>The built-in checks <see cref="BuiltinProbe.Sample"/> answers.</remarks>
  public FlowIO<ValidationResult> Validate() =>
    RunBuiltinChecks(BuiltinProbe.Sample).Map(run => run.Probe);

  /// <inheritdoc/>
  public Type DataType => typeof(T);

  /// <inheritdoc/>
  /// <remarks>The adapter's facets.</remarks>
  StorageFacets IItem.StorageFacets => Facets;

  private StorageFacets Facets => StorageFacets.Of(_storage);

  /// <summary>The adapter's storage kind (<see cref="StorageFacets.Kind"/>).</summary>
  internal string? StorageKind => Facets.Kind;

  /// <inheritdoc/>
  /// <remarks>
  /// Surfaces the conflict resources an adapter declares via
  /// <see cref="IHasServiceDependencies"/> (a database scope, a
  /// rate-limited endpoint) so the scheduler can gate concurrent steps
  /// that share them. Adapters that don't implement the capability —
  /// every file-backed format — report none, and gating stays a no-op.
  /// A <c>.MaxWriters(n)</c> or <c>.MaxReaders(n)</c> ceiling lowers each
  /// dependency that implements <see cref="ICapacityConstrainable"/> to
  /// match, so the scheduler honors it.
  /// </remarks>
  public IReadOnlyList<ServiceDependency> ServiceDependencies
  {
    get
    {
      if (_storage is not IHasServiceDependencies declarer)
        return [];
      if (Constraints is { MaxWriters: null, MaxReaders: null })
        return declarer.ServiceDependencies;
      var writers = Constraints.MaxWriters ?? int.MaxValue;
      var readers = Constraints.MaxReaders ?? int.MaxValue;
      return declarer
        .ServiceDependencies.Select(dependency =>
          dependency is ServiceDependency.External { Cause: ICapacityConstrainable constrainable }
            ? new ServiceDependency.External(constrainable.ClampTo(writers, readers))
            : dependency
        )
        .ToArray();
    }
  }
}
