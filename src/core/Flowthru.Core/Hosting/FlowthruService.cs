using System.Diagnostics;
using Flowthru.Caching;
using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;
using Flowthru.Data.Storage;
using Flowthru.Diagnostics;
using Flowthru.Flow;
using Flowthru.Prelude;
using Flowthru.Step;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Flowthru.Hosting;

/// <summary>
/// Concrete runtime that resolves catalogs from DI, materialises
/// flows, runs the pre-flight pipeline, executes flows, and
/// orchestrates metadata providers. Resolved via DI as
/// <see cref="IFlowthruService"/>; consumers (CLI, hosted apps) call
/// <c>RunAsync</c> with an optional flow label and execution
/// options.
/// </summary>
/// <remarks>
/// <para>
/// Per §2.4, "all flows registered with the same FlowthruService
/// merge into a single DAG. The flow label becomes a <em>slicing
/// key</em>." Each <c>RegisterFlow(label, factory)</c> contributes
/// its steps to one combined <see cref="BuiltFlow"/>; calling
/// <c>RunAsync</c> with a non-null label slices the merged
/// DAG to the subgraph reachable from that label's declared
/// outputs (via <see cref="FlowSliceStrategy"/>); calling it with
/// a null label runs the entire merged DAG.
/// </para>
/// <para>
/// Per §2.6, the service materialises descriptions from factories
/// rather than holding instances directly — services come in via
/// the <see cref="IServiceProvider"/>; descriptions come out as
/// <see cref="BuiltFlow"/> values.
/// </para>
/// </remarks>
public sealed class FlowthruService : IFlowthruService
{
  private readonly IServiceProvider _services;
  private readonly FlowthruServiceBuilder _registry;
  private readonly ILogger _logger;

  // The merged DAG, validated once. Assembling it and checking acyclicity,
  // the single-producer law, and label uniqueness is a plan-build
  // precondition — a cyclic graph is physically un-runnable — so a
  // structural violation is surfaced as Invalid (PreFlightError data),
  // routed to a FlowResult at every ValidationDepth rather than thrown.
  // (FlowBuilder.Build() still throws for eager single-flow construction;
  // only this merged/invocation path accumulates.)
  private readonly Lazy<Validated<PreFlightError, MergedFlow>> _merged;

  // Registration-validation cache, depth-aware. Records the highest depth
  // at which every admitted hook reported success, so a repeat call at that
  // depth or lower is a no-op while a deeper call still re-runs the hooks
  // its depth newly admits (a Hermetic pass must never mask the Shallow+
  // probes). Failed passes are not cached — they re-run every call so
  // transient failures eventually clear without a process restart.
  private readonly SemaphoreSlim _registrationGate = new(1, 1);
  private ValidationDepth? _registrationCacheDepth;

  public FlowthruService(IServiceProvider services, FlowthruServiceBuilder registry, ILogger logger)
  {
    _services = services ?? throw new ArgumentNullException(nameof(services));
    _registry = registry ?? throw new ArgumentNullException(nameof(registry));
    _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    _merged = new Lazy<Validated<PreFlightError, MergedFlow>>(BuildMergedFlow);
  }

  /// <inheritdoc/>
  /// <remarks>
  /// Materialising the labels forces the merged-DAG build. A structurally
  /// invalid service (cycle, duplicate producer, duplicate label) has no
  /// well-defined flow set, so this throws <see cref="FlowBuildException"/>
  /// summarising the violations — the run paths surface the same problems
  /// as <c>FlowResult</c> data instead.
  /// </remarks>
  public IReadOnlyList<string> RegisteredFlowLabels =>
    _merged.Value.Match(
      onValid: merged => (IReadOnlyList<string>)merged.OutputsByLabel.Keys.ToList(),
      onInvalid: errors =>
        throw new FlowBuildException(string.Join("; ", errors.Select(e => e.Message)))
    );

  /// <summary>
  /// Build the base <see cref="ExecutionOptions"/> for a run that did
  /// not supply its own, seeding from the host's
  /// <see cref="ExecutionDefaults"/>. Falls back to
  /// <see cref="ExecutionOptions.Default"/> when the Options pipeline is
  /// absent (e.g. a hand-built service without AddFlowthru).
  /// </summary>
  private ExecutionOptions BuildDefaultOptions()
  {
    var defaults = _services.GetService<IOptions<ExecutionDefaults>>()?.Value;
    return defaults is null
      ? ExecutionOptions.Default
      : ExecutionOptions.Default with
      {
        Parallelism = defaults.Parallelism,
      };
  }

  /// <inheritdoc/>
  public Task<FlowResult> RunAsync(
    string? flowLabel = null,
    ExecutionOptions? options = null,
    CancellationToken cancellationToken = default
  ) => RunAsyncCore(flowLabel: flowLabel, strategy: null, options, cancellationToken);

  /// <summary>
  /// Run the merged DAG sliced by <paramref name="strategy"/>. The
  /// strategy may compose primitives (<see cref="FlowSliceStrategy.From"/>,
  /// <see cref="FlowSliceStrategy.To"/>, <see cref="FlowSliceStrategy.Only"/>,
  /// <see cref="FlowSliceStrategy.Flows"/>) via
  /// <see cref="FlowSliceStrategy.And"/> / <see cref="FlowSliceStrategy.Or"/>
  /// and may use glob wildcards in step / item labels.
  /// </summary>
  public Task<FlowResult> RunAsync(
    FlowSliceStrategy strategy,
    ExecutionOptions? options = null,
    CancellationToken cancellationToken = default
  )
  {
    if (strategy is null)
      throw new ArgumentNullException(nameof(strategy));
    return RunAsyncCore(flowLabel: null, strategy: strategy, options, cancellationToken);
  }

  private async Task<FlowResult> RunAsyncCore(
    string? flowLabel,
    FlowSliceStrategy? strategy,
    ExecutionOptions? options,
    CancellationToken cancellationToken
  )
  {
    // No per-call options → seed the base from the host's
    // ExecutionDefaults (set via ConfigureExecution or bound from
    // config). A caller that supplies its own ExecutionOptions owns it
    // fully; we never merge over an explicit instance. Resolving
    // IOptions here also triggers the Parallelism validator before any
    // flow logic runs.
    options ??= BuildDefaultOptions();

    // An environment name that matches no case of its catalog is
    // found from the registrations alone: report it before any hook resolves
    // a catalog or any flow is built, at every depth.
    if (_registry.UnknownEnvironments() is { Count: > 0 } unknownEnvironments)
    {
      return await EmitEarlyPreFlightFailureAsync(
          PreFlightFailuresToFlowResult(unknownEnvironments),
          flowLabel,
          options,
          cancellationToken
        )
        .ConfigureAwait(false);
    }

    // Registration validation runs before any flow touches data, gated by
    // the run's depth: None skips it (no validation requested), Hermetic
    // runs only the zero-I/O wiring hooks, Shallow+ runs every hook. The
    // result is cached per highest-succeeded depth so repeat runs are
    // no-ops without masking deeper probes.
    var registrationOutcome =
      options.ValidationDepth == ValidationDepth.None
        ? Validated<PreFlightError, FlowUnit>.Pure(FlowUnit.Default)
        : await ValidateRegistrationAsync(options.ValidationDepth, cancellationToken)
          .ConfigureAwait(false);
    if (registrationOutcome is Validated<PreFlightError, FlowUnit>.Invalid registrationInvalid)
    {
      // Surface every hook failure as its own synthetic step result so
      // the FlowResult shape stays consistent with per-flow pre-flight
      // failures. Distinct hookId labels per registration check make
      // the source of each failure visible in the report.
      var registrationFailures = registrationInvalid
        .Errors.Select(
          (err, i) =>
          {
            var label = err is PreFlightError.RegistrationCheckFailed rcf
              ? $"preflight:registration:{rcf.HookId}"
              : $"preflight:registration:[{i}]";
            return (StepResult)
              new StepResult.Failed(label, new RuntimeError.PreFlightFailed(err), TimeSpan.Zero);
          }
        )
        .ToList();
      return await EmitEarlyPreFlightFailureAsync(
          new FlowResult(registrationFailures) { PreFlightFailed = true },
          flowLabel,
          options,
          cancellationToken
        )
        .ConfigureAwait(false);
    }

    // Plan-build precondition: a structurally invalid merged DAG (cycle,
    // duplicate producer, duplicate label) is un-runnable at any depth, so
    // surface it as a FlowResult rather than throwing — uniform with every
    // other pre-flight failure, and inspectable by a Hermetic smoke test.
    if (_merged.Value is Validated<PreFlightError, MergedFlow>.Invalid mergedInvalid)
    {
      return await EmitEarlyPreFlightFailureAsync(
          PreFlightFailuresToFlowResult(mergedInvalid.Errors),
          flowLabel,
          options,
          cancellationToken
        )
        .ConfigureAwait(false);
    }
    var merged = ((Validated<PreFlightError, MergedFlow>.Valid)_merged.Value).Value;

    // A selector that matches nothing would run fewer steps than asked, or
    // none, and succeed: refuse it before anything runs, at every depth.
    var unmatched =
      strategy is not null ? strategy.Unmatched(merged.Flow.Steps)
      : flowLabel is not null && !merged.OutputsByLabel.ContainsKey(flowLabel)
        ?
        [
          new PreFlightError.SliceMatchesNothing(
            "Flow",
            flowLabel,
            Flowthru.Data.Quality.LabelSuggestion.Closest(flowLabel, merged.OutputsByLabel.Keys),
            [.. merged.OutputsByLabel.Keys]
          ),
        ]
      : [];
    if (unmatched.Count > 0)
    {
      return await EmitEarlyPreFlightFailureAsync(
          PreFlightFailuresToFlowResult(unmatched),
          flowLabel,
          options,
          cancellationToken
        )
        .ConfigureAwait(false);
    }

    // Three slicing modes:
    //   • flowLabel non-null → legacy "slice to flow's declared outputs" path
    //   • strategy non-null  → apply the closed-sum algebra to the merged DAG
    //   • both null          → run the full merged DAG
    BuiltFlow effectiveFlow;
    if (strategy is not null)
    {
      var slicedSteps = strategy.Apply(merged.Flow.Steps, merged.ProducerByItemLabel);
      effectiveFlow = new BuiltFlow(
        label: merged.Flow.Label,
        orderedSteps: slicedSteps,
        producerByItemLabel: merged.ProducerByItemLabel
      );
    }
    else if (flowLabel is null)
    {
      effectiveFlow = merged.Flow;
    }
    else
    {
      var targets = merged.OutputsByLabel[flowLabel];
      effectiveFlow = new BuiltFlow(
        label: flowLabel,
        orderedSteps: FlowSlicing.SliceTo(merged.Flow.Steps, merged.ProducerByItemLabel, targets),
        producerByItemLabel: merged.ProducerByItemLabel
      );
    }

    var isSliced = flowLabel is not null || strategy is not null;
    using var runActivity = FlowthruActivitySource.Source.StartActivity(
      FlowthruActivitySource.RunActivityName,
      ActivityKind.Internal,
      default(ActivityContext),
      new KeyValuePair<string, object?>[]
      {
        new(FlowthruActivitySource.TagFlowLabel, flowLabel ?? "(merged)"),
        new(FlowthruActivitySource.TagFlowStepCount, effectiveFlow.Steps.Count),
        new(FlowthruActivitySource.TagFlowSliced, isSliced),
      }
    );

    // Human-readable run-start log. The engine logs lifecycle events
    // directly via ILogger; the activity span above stays for OTel tracing.
    if (isSliced)
    {
      _logger.LogInformation(
        "→ Running flow '{FlowLabel}' ({StepCount} step(s) after slicing)",
        flowLabel ?? "(merged)",
        effectiveFlow.Steps.Count
      );
    }
    else
    {
      _logger.LogInformation(
        "→ Running merged DAG ({StepCount} step(s))",
        effectiveFlow.Steps.Count
      );
    }
    var runStopwatch = Stopwatch.StartNew();

    // Acquire FlowResources declared by IFlowResourceProvider services
    // (resource setup is the host's job: catalogs declare none).
    // Per §2.6 / FlowResource.Use's bracket spec, this runs BEFORE
    // pre-flight (so probes can exercise live handles) and releases
    // AFTER post-run metadata, LIFO. The release closure is fed:
    //   • the body's primary RuntimeError (if any), so a release can see
    //     the actual body failure;
    //   • or null on clean body success.
    // Release failures behave per the bracket contract:
    //   • body success + release fail → release errors surface as
    //     additional StepResult.Failed entries in the FlowResult;
    //   • body fail + release fail → release errors are suppressed
    //     (the body's diagnostic wins; release was best-effort cleanup).
    //
    // Acquisition itself is I/O (e.g. EFCore's DbScope opens a connection),
    // so it is skipped when nothing will use the handle: a dry run that is
    // also below Shallow (None / Hermetic) neither executes transforms nor
    // probes live resources. This is what lets a Hermetic smoke test
    // (DryRun.On + Hermetic) run with no live environment. Any non-dry run
    // executes for real and acquires; Shallow+ acquires so probes have a
    // live handle.
    var acquireResources =
      options.DryRun != DryRunOption.On || options.ValidationDepth >= ValidationDepth.Shallow;
    var acquired = new List<(IFlowResource Resource, object? Scope)>();
    var resourceProvidersToAcquire = acquireResources
      ? _services.GetServices<IFlowResourceProvider>()
      : Enumerable.Empty<IFlowResourceProvider>();
    foreach (var provider in resourceProvidersToAcquire)
    {
      if (provider.FlowResource is { } resource)
      {
        var acquireResult = await resource
          .AcquireUntyped()
          .Run(cancellationToken)
          .ConfigureAwait(false);
        if (acquireResult is EffResult<object?>.Failure acquireFailure)
        {
          await ReleaseLifoAsync(acquired, acquireFailure.Error, cancellationToken)
            .ConfigureAwait(false);
          runActivity?.SetStatus(ActivityStatusCode.Error, acquireFailure.Error.Message);
          return new FlowResult(
            new[]
            {
              (StepResult)
                new StepResult.Failed("resource.acquire", acquireFailure.Error, TimeSpan.Zero),
            }
          );
        }
        acquired.Add((resource, ((EffResult<object?>.Success)acquireResult).Value));
      }
    }

    // Build the metadata context once — providers see the merged DAG,
    // the slice they're actually running, the active step labels, and
    // the requested flow label. Third-party providers can render the
    // full graph with the active slice highlighted, filter inactive
    // nodes, or annotate cross-flow edges from this single envelope.
    var metadataContext = new FlowMetadataContext
    {
      MergedFlow = merged.Flow,
      EffectiveFlow = effectiveFlow,
      ActiveStepLabels = effectiveFlow.Steps.Select(s => s.Label).ToHashSet(StringComparer.Ordinal),
      RequestedFlowLabel = flowLabel,
      BypassCacheReads = options.BypassCacheReads,
      // Hand providers the resolved profiles so they can surface conflict
      // groups — the same provider the scheduler gates on.
      ServiceProfiles = _services.GetService<IServiceProfileProvider>(),
    };

    // Run the body, capture the FlowResult, then release LIFO with
    // the body's primary error fed back into release closures.
    FlowResult bodyResult;
    try
    {
      bodyResult = await RunCoreAsync(
          effectiveFlow,
          metadataContext,
          options,
          runActivity,
          cancellationToken
        )
        .ConfigureAwait(false);
    }
    catch (Exception ex)
    {
      // Defensive: RunCoreAsync routes failures through the FlowResult
      // sum, so this branch is unreachable in well-formed code. If we
      // get here anyway, treat the throw as the body error so release
      // closures still see the right context, then rethrow.
      var bodyError = new RuntimeError.External("RunCoreAsync", ex);
      await ReleaseLifoAsync(acquired, bodyError, cancellationToken).ConfigureAwait(false);
      throw;
    }

    var releaseErrors = await ReleaseLifoAsync(
        acquired,
        bodyResult.FirstFailure?.Error,
        cancellationToken
      )
      .ConfigureAwait(false);

    // Bracket discipline: surface release errors only on body success.
    // Body-failure paths suppress them — the user already has the
    // body diagnostic, and the failed cleanup is incidental.
    FlowResult finalResult;
    if (!bodyResult.HasFailures && releaseErrors.Count > 0)
    {
      var augmented = bodyResult.StepResults.ToList();
      for (var i = 0; i < releaseErrors.Count; i++)
      {
        augmented.Add(
          new StepResult.Failed($"resource.release[{i}]", releaseErrors[i], TimeSpan.Zero)
        );
      }
      finalResult = new FlowResult(augmented, bodyResult.Duration);
    }
    else
    {
      finalResult = bodyResult;
    }

    runStopwatch.Stop();
    var ms = runStopwatch.Elapsed.TotalMilliseconds;
    if (finalResult.HasFailures)
    {
      _logger.LogWarning(
        "Flow run finished with failures in {Duration:F2} ms: {Reason}",
        ms,
        finalResult.FirstFailure?.Error.Message
      );
    }
    else
    {
      _logger.LogInformation("Flow run finished in {Duration:F2} ms", ms);
    }
    return finalResult;
  }

  /// <inheritdoc/>
  public async Task<Validated<PreFlightError, FlowUnit>> ValidateRegistrationAsync(
    ValidationDepth depth = ValidationDepth.Shallow,
    CancellationToken cancellationToken = default
  )
  {
    // Fast-path: a prior pass already succeeded at this depth or deeper, so
    // every hook this call would admit has been validated. A deeper request
    // than the cache falls through and re-runs (the cache can't vouch for
    // hooks it never ran).
    if (_registrationCacheDepth is { } cached && cached >= depth)
    {
      return Validated<PreFlightError, FlowUnit>.Pure(FlowUnit.Default);
    }

    await _registrationGate.WaitAsync(cancellationToken).ConfigureAwait(false);
    try
    {
      // Re-check inside the gate — another caller may have populated the
      // cache while we were waiting.
      if (_registrationCacheDepth is { } alreadyCached && alreadyCached >= depth)
      {
        return Validated<PreFlightError, FlowUnit>.Pure(FlowUnit.Default);
      }

      // Admit only hooks whose MinimumDepth is at or below the requested
      // depth — a Hermetic run skips the live probes (default Shallow) and
      // runs only the zero-I/O wiring checks.
      var hooks = _registry.RegistrationHooks.Where(h => h.MinimumDepth <= depth).ToList();
      if (hooks.Count == 0)
      {
        _registrationCacheDepth = depth;
        return Validated<PreFlightError, FlowUnit>.Pure(FlowUnit.Default);
      }

      // Run every admitted hook independently — one hook's failure does not
      // skip subsequent hooks. Aggregating Validateds via Combine accumulates
      // findings so the user sees the full set in one pass.
      var aggregate = Validated<PreFlightError, FlowUnit>.Pure(FlowUnit.Default);
      foreach (var hook in hooks)
      {
        var hookResult = await hook.Validate(_services)
          .Run(cancellationToken)
          .ConfigureAwait(false);
        var hookOutcome = hookResult switch
        {
          EffResult<Validated<PreFlightError, FlowUnit>>.Success ok => ok.Value,
          EffResult<Validated<PreFlightError, FlowUnit>>.Failure f =>
          // Hook itself threw / failed — surface as a registration
          // check failure attributed to the hook id.
          Validated<
            PreFlightError,
            FlowUnit
          >.Fail(
            new PreFlightError.RegistrationCheckFailed(
              HookId: hook.HookId,
              CheckMessage: $"hook implementation failed: {f.Error.Message}"
            )
          ),
          _ => throw new InvalidOperationException("Unreachable: EffResult is a closed sum"),
        };
        aggregate = Combine(aggregate, hookOutcome);
      }

      // Cache the depth only on success. Failed hooks re-run next call.
      if (aggregate is Validated<PreFlightError, FlowUnit>.Valid)
      {
        _registrationCacheDepth = depth;
      }
      return aggregate;
    }
    finally
    {
      _registrationGate.Release();
    }
  }

  /// <summary>
  /// Combine two <see cref="Validated{TError, TValue}"/> results,
  /// accumulating errors from both sides. Both invalid → concat
  /// errors; valid + invalid → invalid; valid + valid → valid (the
  /// second value wins by convention since both are FlowUnit.Default).
  /// </summary>
  private static Validated<PreFlightError, FlowUnit> Combine(
    Validated<PreFlightError, FlowUnit> a,
    Validated<PreFlightError, FlowUnit> b
  ) =>
    (a, b) switch
    {
      (
        Validated<PreFlightError, FlowUnit>.Invalid ai,
        Validated<PreFlightError, FlowUnit>.Invalid bi
      ) => Validated<PreFlightError, FlowUnit>.Fail(
        (IReadOnlyList<PreFlightError>)ai.Errors.Concat(bi.Errors).ToArray()
      ),
      (Validated<PreFlightError, FlowUnit>.Invalid ai, _) => ai,
      (_, Validated<PreFlightError, FlowUnit>.Invalid bi) => bi,
      _ => b,
    };

  /// <summary>
  /// Release every acquired resource LIFO, feeding
  /// <paramref name="bodyError"/> through to each release closure
  /// (per the FlowResource.Use bracket spec). Releases run
  /// independently — a failing release does not skip subsequent
  /// releases. Returns the collected release errors as values; the
  /// caller decides whether to surface or suppress them.
  /// </summary>
  private static async Task<List<RuntimeError>> ReleaseLifoAsync(
    List<(IFlowResource Resource, object? Scope)> acquired,
    RuntimeError? bodyError,
    CancellationToken cancellationToken
  )
  {
    var errors = new List<RuntimeError>();
    for (var i = acquired.Count - 1; i >= 0; i--)
    {
      var (resource, scope) = acquired[i];
      var releaseResult = await resource
        .ReleaseUntyped(scope, bodyError)
        .Run(cancellationToken)
        .ConfigureAwait(false);
      if (releaseResult is EffResult<FlowUnit>.Failure failure)
      {
        errors.Add(failure.Error);
      }
    }
    return errors;
  }

  private async Task<FlowResult> RunCoreAsync(
    BuiltFlow effectiveFlow,
    FlowMetadataContext metadataContext,
    ExecutionOptions options,
    Activity? runActivity,
    CancellationToken cancellationToken
  )
  {
    IReadOnlyList<ItemReport> checkReports = [];
    IReadOnlyList<ResourceReport> resourceReports = [];

    // Check outcomes are cached per item fingerprint: pre-flight,
    // the cache plan, and every step's loads and saves read and record
    // through the run's check cache. --no-cache re-runs every check but
    // still records; invalid marks are honored either way. A dry run below
    // Shallow needs no live environment and checks no stored data, so it
    // doesn't read the manifest (cache storage may be remote).
    var hermeticDryRun =
      options.DryRun == DryRunOption.On && options.ValidationDepth < ValidationDepth.Shallow;
    //
    // A manifest a newer Flowthru wrote, or one that can't be read, is
    // refused: pre-flight fails on it, and with validation off the run goes
    // ahead without a cache. Neither save path writes over it.
    //
    // Invalid marks are durable state, read from the recorded metadata of the
    // catalogs the run uses. A document there that this Flowthru can't use
    // (older, newer, unreadable) fails pre-flight too, and is never written.
    var manifestItem = hermeticDryRun ? null : _services.GetService<IItem<CacheManifest>>();
    var stateRefusals = new List<PreFlightError>();
    // A store that says it can't hold Flowthru's state here (a database
    // model without the state table) is refused before it is read.
    var manifestStoreRefusals = manifestItem is null
      ? []
      : Flowthru.State.StateStores.ChecksOf(manifestItem);
    stateRefusals.AddRange(manifestStoreRefusals);
    var manifestLoad =
      manifestItem is null || manifestStoreRefusals.Count > 0
        ? null
        : await CacheManifestStore.LoadAsync(manifestItem, cancellationToken).ConfigureAwait(false);
    if (
      manifestLoad is not null
      && CacheManifestStore.RefusalOf(manifestLoad) is { } manifestRefusal
    )
      stateRefusals.Add(manifestRefusal);
    var metadataRouting = hermeticDryRun
      ? null
      : Flowthru.State.RecordedMetadataRouting.Build(
        _services,
        _registry.CatalogTypes,
        declareAll: false
      );
    var metadataUsable = true;
    // A run that writes holds its recorded metadata's state lock shared, from
    // before it reads the marks until it has saved them: runs overlap, but
    // never with `flowthru check`, `migrate --apply` or `clean`, which hold it
    // alone. Refused, it fails pre-flight; with validation off it goes ahead
    // without the lock, as runs did before there was one.
    Flowthru.State.StateLockSession? stateLock = null;
    // Recorded metadata that isn't persistent, or whose store can't hold it
    // here or lock it, is refused from its binding before anything is read;
    // a dry run is refused too, since the run it stands for would be.
    var storeRefusals = metadataRouting is null
      ? []
      : await Flowthru
        .State.StateStores.RefusalsAsync(metadataRouting.Items, cancellationToken)
        .ConfigureAwait(false);
    if (storeRefusals.Count > 0)
    {
      stateRefusals.AddRange(storeRefusals);
      metadataUsable = options.ValidationDepth == ValidationDepth.None;
    }
    else if (metadataRouting is not null && options.DryRun != DryRunOption.On)
    {
      switch (
        await Locking()
          .AcquireAsync(
            metadataRouting.Items,
            Flowthru.State.StateLockMode.Shared,
            "run",
            options.StateLockWait,
            cancellationToken,
            CacheLock(manifestItem)
          )
          .ConfigureAwait(false)
      )
      {
        case Flowthru.State.StateLockAcquisition.Acquired acquired:
          stateLock = acquired.Session;
          break;
        case Flowthru.State.StateLockAcquisition.Refused refused:
          stateRefusals.AddRange(refused.Errors);
          metadataUsable = options.ValidationDepth == ValidationDepth.None;
          break;
      }
    }
    await using var stateLockLease = stateLock;
    using var stateLockScope = stateLock?.Use();
    IReadOnlyDictionary<string, InvalidItemMark>? invalidMarks = null;
    if (metadataRouting is not null && (storeRefusals.Count == 0 || metadataUsable))
    {
      var (marks, refusals) = await metadataRouting
        .LoadAsync(cancellationToken)
        .ConfigureAwait(false);
      invalidMarks = marks;
      stateRefusals.AddRange(refusals);
      metadataUsable = metadataUsable && refusals.Count == 0;
    }
    var checkCache =
      manifestLoad is not null && manifestLoad.TryGetManifest(out var startingManifest)
        ? new CheckCache(startingManifest, invalidMarks, force: options.BypassCacheReads)
        : null;
    using var checkCacheScope = CheckCache.Use(checkCache);
    if (stateRefusals.Count > 0 && options.ValidationDepth == ValidationDepth.None)
    {
      foreach (var refusal in stateRefusals)
      {
        _logger.LogWarning(
          "  ⚠ {Refusal} Validation is off, so the run goes ahead without it.",
          refusal.Message
        );
      }
    }

    // Provisioning: before the first write (and before pre-flight's probes,
    // which then find what was created), every item the run writes creates
    // what it is missing, such as its schema and table. It only adds, so it
    // is safe to repeat; a dry run never provisions. A namespace it creates
    // is recorded as Flowthru's, so `flowthru clean` may drop it later.
    IReadOnlyList<PreFlightError> provisioningFailures = [];
    if (options.DryRun != DryRunOption.On)
    {
      provisioningFailures = await Flowthru
        .State.RunProvisioning.RunAsync(
          effectiveFlow,
          metadataUsable ? metadataRouting : null,
          _logger,
          cancellationToken
        )
        .ConfigureAwait(false);
      if (options.ValidationDepth == ValidationDepth.None)
      {
        foreach (var failure in provisioningFailures)
          _logger.LogWarning(
            "  ⚠ {Failure} Validation is off, so the run goes ahead.",
            failure.Message
          );
      }
    }

    // Staging an earlier run left beside the outputs is swept before this
    // one writes, but only what no running operation holding these locks
    // could still publish. Without the lock (validation off and refused), only
    // what is older than a lease.
    var sweepCutoff =
      options.DryRun == DryRunOption.On ? DateTimeOffset.MinValue
      : stateLock is not null
        ? await stateLock.SweepCutoffAsync(cancellationToken).ConfigureAwait(false)
      : DateTimeOffset.UtcNow - Locking().Lease;

    // Every value observed from here on (pre-flight, step loads and saves)
    // lands in the run's observation log.
    var observationLog = new ObservationLog();
    using var observationScope = ObservationLog.Use(observationLog);

    if (options.ValidationDepth != ValidationDepth.None)
    {
      // Map the depth rung onto the pipeline's I/O boundary. Shallow/Deep
      // run every layer (Full scope) at the matching adapter inspection
      // level; Hermetic runs only the zero-I/O checks (C# DI-presence +
      // dispatcher presence) and skips adapter inspection, hooks, and
      // service probes — the inspection level is then moot, so None.
      var fullScope = options.ValidationDepth >= ValidationDepth.Shallow;
      var scope = fullScope
        ? Flowthru.Validation.PreFlight.PreFlightScope.Full
        : Flowthru.Validation.PreFlight.PreFlightScope.Hermetic;
      var inspectionLevel = options.ValidationDepth switch
      {
        ValidationDepth.Deep => InspectionLevel.Deep,
        ValidationDepth.Shallow => InspectionLevel.Shallow,
        _ => InspectionLevel.None,
      };

      // Flow validation hooks come from two surfaces: instances added via
      // builder.RegisterValidationHook(hook), and DI registrations
      // (extension Use*() methods register AddSingleton<IFlowValidationHook, …>,
      // the same plural-surface shape as the service-ref dispatchers below).
      // Hooks self-classify on the I/O ladder via MinimumDepth, so admit
      // exactly the hooks the run's depth allows — a Hermetic run keeps its
      // hermetic-classified hooks (their checks reach nothing outside the
      // process) while every live-probing hook (default Shallow) is skipped.
      var hooks = _registry
        .ValidationHooks.Concat(
          _services.GetServices<Flowthru.Validation.PreFlight.IFlowValidationHook>()
        )
        .Where(h => h.MinimumDepth <= options.ValidationDepth)
        .ToList();
      // A run that writes first clears the staging an earlier run left
      // beside its outputs; a dry run writes nothing and touches nothing.
      if (options.DryRun != DryRunOption.On)
        hooks.Add(new Flowthru.Validation.PreFlight.StagedLeftoverCleanupHook(sweepCutoff));

      // Caller-supplied service probes are Full-scope only (they reach live
      // resources); pass null at Hermetic scope so the intent is explicit at
      // the call site rather than relying on the pipeline's scope guard alone.
      var probes = fullScope
        ? _registry.Inspectors.Select(reg => reg.Probe(_services)).ToList()
        : null;

      // Extension-supplied service-ref dispatchers — resolved from DI as
      // a plural surface so multiple extensions (Python + SQL + ...) can
      // coexist. Layer 4 inside PreFlightPipeline matches each step's
      // ServiceDependency.External by Category to find its dispatcher; an
      // unregistered category surfaces as PreFlightError.RegistrationCheckFailed
      // at every scope (presence is hermetic; only the Inspect probe is I/O).
      var dispatchers = _services
        .GetServices<Flowthru.Validation.Runtime.IServiceDependencyDispatcher>()
        .ToList();

      // DI-registration query for the hermetic C# service-dependency check.
      // Null when the container doesn't expose it — the check is then skipped.
      var serviceProviderIsService = _services.GetService<IServiceProviderIsService>();

      _logger.LogInformation("→ Pre-flight checks…");
      var preFlightStopwatch = Stopwatch.StartNew();
      var preFlightResult = await PreFlightPipeline
        .RunWithReport(
          effectiveFlow,
          hooks,
          probes,
          dispatchers,
          inspectionLevel,
          maxDegreeOfParallelism: 1,
          scope: scope,
          serviceProviderIsService: serviceProviderIsService,
          services: _services
        )
        .Run(cancellationToken)
        .ConfigureAwait(false);
      preFlightStopwatch.Stop();

      if (preFlightResult is EffResult<PreFlightReport>.Success { Value: var preFlightReport })
      {
        checkReports = preFlightReport.Items;
        resourceReports = preFlightReport.Resources;
        metadataContext = metadataContext with
        {
          CheckReports = checkReports,
          ResourceReports = resourceReports,
        };
        // Resource checks print under the resource's name, ahead of the
        // items whose chains they head. No item logs their Warn failures,
        // so they're printed here too.
        LogCheckReports(
          resourceReports.Select(r => new ItemReport(r.Resource.DisplayName, r.Results)).ToList(),
          logWarnings: true
        );
        LogCheckReports(checkReports, logWarnings: false);
      }
      var preFlightOutcome = preFlightResult switch
      {
        EffResult<PreFlightReport>.Success ok => ok.Value.Outcome,
        EffResult<PreFlightReport>.Failure f => Validated<PreFlightError, FlowUnit>.Fail(
          new PreFlightError.InspectionFailed("preflight", f.Error.Message)
        ),
        _ => throw new InvalidOperationException("Unreachable: EffResult is a closed sum"),
      };
      foreach (var refusal in Enumerable.Reverse(stateRefusals.Concat(provisioningFailures)))
      {
        preFlightOutcome = Combine(
          Validated<PreFlightError, FlowUnit>.Fail(refusal),
          preFlightOutcome
        );
      }

      if (preFlightOutcome is Validated<PreFlightError, FlowUnit>.Invalid invalid)
      {
        _logger.LogWarning(
          "  ✗ Pre-flight failed with {ErrorCount} error(s) in {Duration:F2} ms",
          invalid.Errors.Count,
          preFlightStopwatch.Elapsed.TotalMilliseconds
        );
        // No step runs, but the run still reports itself: post-run metadata
        // (the JSON run file) gets the errors and the recorded check results,
        // and the check passes pre-flight judged are kept for the next run.
        if (options.DryRun != DryRunOption.On)
          await SaveCheckStateAsync(
              checkCache,
              manifestItem,
              metadataUsable ? metadataRouting : null
            )
            .ConfigureAwait(false);
        // Pre-run metadata (the DAG, the Mermaid plan) is written too, so a
        // run that failed pre-flight shows the flow it would have run.
        if (
          await _registry
            .MetadataBuilder.EmitPreRun(metadataContext)
            .Run(cancellationToken)
            .ConfigureAwait(false)
          is EffResult<FlowUnit>.Failure preRunFailed
        )
          _logger.LogWarning(
            "Pre-run metadata failed after the failed pre-flight: {Error}",
            preRunFailed.Error.Message
          );
        var preFlightFailed = PreFlightFailuresToFlowResult(invalid.Errors) with
        {
          CheckReports = checkReports,
          ResourceReports = resourceReports,
          Observations = observationLog.All,
        };
        return await EmitPostRunAsync(
            metadataContext,
            preFlightFailed,
            runActivity,
            cancellationToken
          )
          .ConfigureAwait(false);
      }

      _logger.LogInformation(
        "  ✓ Pre-flight passed ({Duration:F2} ms)",
        preFlightStopwatch.Elapsed.TotalMilliseconds
      );

      // Report each bulk transfer's negotiated rung as part of the
      // validated plan. Selection happened during pre-flight (the
      // endpoints negotiate once, lazily, and the pipeline forced the
      // verdict above); logging it here keeps a downgrade to the
      // streaming fallback visible in the run output rather than silent —
      // the same signal discipline as the uncacheable-step lines below.
      foreach (var step in effectiveFlow.Steps)
      {
        foreach (var endpoint in BulkTransferEndpoints.Of(step))
        {
          if (
            endpoint.Negotiation is not Validated<PreFlightError, BulkTransferDecision>.Valid valid
          )
            continue;
          _logger.LogInformation(
            "  ⇄ {StepLabel} transfer rung: {Rung} — {Reason}",
            valid.Value.StepLabel,
            valid.Value.Rung,
            valid.Value.Reason
          );
        }
      }
      foreach (var decision in Flowthru.Flow.PublishStep.DecisionsIn(effectiveFlow))
      {
        _logger.LogInformation(
          "  ⇪ {StepLabel} publishes {Staging} → {Item}: {Rung} — {Reason}",
          decision.StepLabel,
          decision.StagingLabel,
          decision.ItemLabel,
          decision.Rung,
          decision.Reason
        );
      }

      // Pre-flight passed — build the cache plan from the
      // framework-managed manifest. Plan is consumed by the scheduler
      // (short-circuits fresh steps) and exposed on the metadata
      // context (rendered by Mermaid/JSON providers). Skipped under
      // DryRun (a dry run shouldn't pretend to know what's cached) or
      // BypassCacheReads (--no-cache: skip the read but still write
      // updates post-run so the next run benefits).
      if (options.DryRun != DryRunOption.On && !options.BypassCacheReads)
      {
        var cacheItem = _services.GetService<IItem<CacheManifest>>();
        if (cacheItem is not null)
        {
          var load = await CacheManifestStore
            .LoadAsync(cacheItem, cancellationToken)
            .ConfigureAwait(false);
          // Refused between the run's first load and now (a newer Flowthru
          // wrote it meanwhile): plan from nothing, so every step runs.
          var manifest = load.TryGetManifest(out var loaded) ? loaded : CacheManifest.Empty;
          var cachePlan = await CachePlanBuilder
            .BuildAsync(
              effectiveFlow,
              manifest,
              _services.GetService<IServiceProfileProvider>(),
              cancellationToken
            )
            .ConfigureAwait(false);
          options = options with { CachePlan = cachePlan };
          metadataContext = metadataContext with { CachePlan = cachePlan };

          // Surface every uncacheable-step decision as an Information-
          // level log line. The MagicAtlas report flagged that a
          // single .Memory() input cascaded through 7+ Python steps
          // with no observable signal — the warm run looked identical
          // to the cold run, which made the cascade undebuggable.
          //
          // Previously this emitted FlowthruActivitySource activities
          // for a CLI bridge to render, but the engine now logs
          // directly. CacheUncacheable was never a real span (no
          // enclosed work) — it stood in for a log line, which is
          // what we emit here now.
          foreach (var label in cachePlan.UncacheableStepLabels)
          {
            if (!cachePlan.UncacheableReasons.TryGetValue(label, out var reason))
              continue;
            _logger.LogInformation(
              "  ⊘ {StepLabel} uncacheable: {Reason}",
              label,
              reason.Describe()
            );
          }
          // A step whose fingerprint matched but re-runs anyway says why, or
          // a cached step re-running looks like a cache miss for no cause.
          foreach (var (label, reason) in cachePlan.StaleReasons)
            _logger.LogInformation("  ↻ {StepLabel} re-runs: {Reason}", label, reason);
        }
      }
    }
    else if (options.DryRun != DryRunOption.On)
    {
      // Validation is off, but a run that writes still clears the staging an
      // earlier run left beside its outputs, or it would build up.
      await new Flowthru.Validation.PreFlight.StagedLeftoverCleanupHook(sweepCutoff)
        .Validate(effectiveFlow)
        .Run(cancellationToken)
        .ConfigureAwait(false);
    }

    // Pre-run metadata.
    var preRun = await _registry
      .MetadataBuilder.EmitPreRun(metadataContext)
      .Run(cancellationToken)
      .ConfigureAwait(false);
    if (preRun is EffResult<FlowUnit>.Failure preRunFailure)
    {
      return new FlowResult(
        new[]
        {
          (StepResult)new StepResult.Failed("metadata.preRun", preRunFailure.Error, TimeSpan.Zero),
        }
      );
    }

    // Execute via the DI-resolved scheduler. Core ships
    // ParallelFlowScheduler as the default; extensions can register
    // an alternative IFlowScheduler before AddFlowthru runs.
    // ActivatorUtilities resolves the scheduler's ctor params (the
    // shared "Flowthru"-category ILogger) from the service provider
    // when no override is registered.
    var scheduler =
      _services.GetService<IFlowScheduler>()
      ?? ActivatorUtilities.CreateInstance<ParallelFlowScheduler>(_services);
    FlowResult flowResult;
    using (
      Flowthru.Data.Quality.CheckRunScope.Begin(
        effectiveFlow,
        _services.GetService<Flowthru.Data.Quality.IInvalidItemRecorder>()
      )
    )
    {
      flowResult = await scheduler
        .ExecuteAsync(effectiveFlow, options, cancellationToken)
        .ConfigureAwait(false);
    }
    flowResult = flowResult with
    {
      CheckReports = checkReports,
      ResourceReports = resourceReports,
      Observations = observationLog.All,
    };
    LogObservations(flowResult.Observations);

    // Cache manifest upsert — for every successfully-run step (real
    // or cached short-circuit), record its composite fingerprint with
    // the current timestamp. Fresh steps re-stamp their existing
    // entries; stale-that-ran steps record newly-computed composites
    // derived from their post-run input fingerprints. Failed and
    // skipped steps contribute nothing.
    //
    // This path is independent of options.CachePlan — under --no-cache
    // the plan is null but the upsert still runs, so a "force re-run"
    // populates the manifest for next time.
    if (options.DryRun != DryRunOption.On)
    {
      var cacheItem = _services.GetService<IItem<CacheManifest>>();
      // The marks are saved even when Ctrl-C cancelled the run part-way
      // through the cache upsert, which is rebuildable and simply stops.
      try
      {
        if (cacheItem is not null)
        {
          var ranSuccessfully = new HashSet<string>(
            flowResult
              .StepResults.OfType<StepResult.Succeeded>()
              .Where(s => s.Reason != "cached")
              .Select(s => s.StepLabel),
            StringComparer.Ordinal
          );

          var postRunFingerprints = await CacheManifestStore
            .ComputePostRunFingerprintsAsync(
              effectiveFlow,
              ranSuccessfully,
              _services.GetService<IServiceProfileProvider>(),
              cancellationToken
            )
            .ConfigureAwait(false);

          // Build the combined Steps + Items maps. Phase 8: items get their
          // own manifest entries alongside steps, so the persisted state
          // mirrors the per-DAG-node fingerprinting design.
          var stepUpserts = new Dictionary<string, string>(StringComparer.Ordinal);
          var itemUpserts = new Dictionary<string, string>(
            postRunFingerprints.Items,
            StringComparer.Ordinal
          );

          // Fresh steps (when a plan exists): refresh RecordedAt with the
          // same composite, plus persist the pre-flight-probed item
          // fingerprints (external inputs + freshly-confirmed outputs of
          // cached steps). Under --no-cache the plan is null and only the
          // post-run-computed entries land.
          if (options.CachePlan is { } finalPlan)
          {
            foreach (var label in finalPlan.FreshStepLabels)
            {
              if (finalPlan.NewStepFingerprints.TryGetValue(label, out var composite))
              {
                stepUpserts[label] = composite;
              }
            }
            foreach (var (label, fp) in finalPlan.NewItemFingerprints)
            {
              // Pre-flight's Items map seeds the upsert; the post-run map
              // overlays any updates from steps that actually ran.
              if (!itemUpserts.ContainsKey(label))
                itemUpserts[label] = fp;
            }
          }
          // Stale-that-ran: record newly-derived composites.
          foreach (var (label, composite) in postRunFingerprints.Steps)
          {
            stepUpserts[label] = composite;
          }

          if (stepUpserts.Count > 0 || itemUpserts.Count > 0)
          {
            WarnCacheNotSaved(
              await CacheManifestStore
                .UpsertEntriesAsync(
                  cacheItem,
                  stepUpserts,
                  itemUpserts,
                  DateTimeOffset.UtcNow,
                  cancellationToken
                )
                .ConfigureAwait(false)
            );
          }
        }
      }
      finally
      {
        await SaveCheckStateAsync(checkCache, cacheItem, metadataUsable ? metadataRouting : null)
          .ConfigureAwait(false);
      }
      // The lease lapsed or was broken mid-run: the state was saved, but
      // another operation may have written it meanwhile, so the run fails.
      if (stateLock is not null)
        await stateLock.VerifyAsync(cancellationToken).ConfigureAwait(false);
      if (stateLock?.Lost is { } lost)
        flowResult = new FlowResult(
          [.. flowResult.StepResults, new StepResult.Failed("state-lock", lost, TimeSpan.Zero)],
          flowResult.Duration
        )
        {
          CheckReports = flowResult.CheckReports,
          ResourceReports = flowResult.ResourceReports,
          Observations = flowResult.Observations,
        };
    }

    // A run that succeeded clears the transient items it wrote; one that
    // failed keeps them, so they can be inspected.
    if (options.DryRun != DryRunOption.On && flowResult.IsSuccess)
      await ClearTransientItemsAsync(effectiveFlow, cancellationToken).ConfigureAwait(false);

    return await EmitPostRunAsync(metadataContext, flowResult, runActivity, cancellationToken)
      .ConfigureAwait(false);
  }

  /// <summary>
  /// Delete every item declared <c>.Transient()</c> that <paramref name="flow"/>
  /// writes. A delete that fails is logged, not fatal: the run's work is done.
  /// </summary>
  private async Task ClearTransientItemsAsync(BuiltFlow flow, CancellationToken cancellationToken)
  {
    foreach (
      var item in Flowthru.Validation.PreFlight.WriteAuditPublishPreFlight.TransientItemsWritten(
        flow
      )
    )
    {
      if (item is not Flowthru.Data.Catalog.IWapItem { CanDelete: true } transient)
        continue;
      if (
        await transient.Delete().Run(cancellationToken).ConfigureAwait(false)
        is EffResult<FlowUnit>.Failure failed
      )
        _logger.LogWarning(
          "  ⚠ Could not clear transient item '{Item}': {Error}",
          item.Label,
          failed.Error.Message
        );
      else
        _logger.LogInformation("  ⌫ Cleared transient item '{Item}'", item.Label);
    }
  }

  /// <summary>
  /// Post-run metadata: the same static context plus the run result. A
  /// provider failure is appended to the result as <c>metadata.postRun</c>.
  /// </summary>
  private async Task<FlowResult> EmitPostRunAsync(
    FlowMetadataContext metadataContext,
    FlowResult flowResult,
    Activity? runActivity,
    CancellationToken cancellationToken
  )
  {
    var runMetadataContext = new FlowRunMetadataContext
    {
      Static = metadataContext,
      Result = flowResult,
    };
    var postRun = await _registry
      .MetadataBuilder.EmitPostRun(runMetadataContext)
      .Run(cancellationToken)
      .ConfigureAwait(false);
    if (postRun is EffResult<FlowUnit>.Failure postRunFailure)
    {
      var augmented = flowResult.StepResults.ToList();
      augmented.Add(new StepResult.Failed("metadata.postRun", postRunFailure.Error, TimeSpan.Zero));
      var augmentedResult = new FlowResult(augmented, flowResult.Duration)
      {
        CheckReports = flowResult.CheckReports,
        ResourceReports = flowResult.ResourceReports,
        Observations = flowResult.Observations,
        PreFlightFailed = flowResult.PreFlightFailed,
      };
      runActivity?.SetStatus(ActivityStatusCode.Error, postRunFailure.Error.Message);
      return augmentedResult;
    }

    runActivity?.SetStatus(
      flowResult.HasFailures ? ActivityStatusCode.Error : ActivityStatusCode.Ok,
      flowResult.FirstFailure?.Error.Message
    );
    return flowResult;
  }

  /// <summary>
  /// Post-run metadata for a run that failed pre-flight before a flow was
  /// built (an unknown environment, a failed registration check, an invalid
  /// merged DAG): the context holds an empty flow, since none is built yet,
  /// so the run still leaves its trail (the JSON run file among it).
  /// </summary>
  private Task<FlowResult> EmitEarlyPreFlightFailureAsync(
    FlowResult failed,
    string? flowLabel,
    ExecutionOptions options,
    CancellationToken cancellationToken
  )
  {
    var empty = new BuiltFlow(
      label: flowLabel ?? "(merged)",
      orderedSteps: [],
      producerByItemLabel: new Dictionary<string, IStepNode>(StringComparer.Ordinal)
    );
    var context = new FlowMetadataContext
    {
      MergedFlow = empty,
      EffectiveFlow = empty,
      ActiveStepLabels = new HashSet<string>(StringComparer.Ordinal),
      RequestedFlowLabel = flowLabel,
      BypassCacheReads = options.BypassCacheReads,
    };
    return EmitPostRunAsync(context, failed, runActivity: null, cancellationToken);
  }

  /// <summary>
  /// Print the run's observations, one line each, marking a value
  /// reused from the check cache.
  /// </summary>
  private void LogObservations(IReadOnlyList<ObservationResult> observations)
  {
    if (observations.Count == 0)
      return;
    _logger.LogInformation("→ Observations");
    foreach (var observation in observations)
    {
      _logger.LogInformation(
        "  ◆ {Item}: {Observation} = {Value}{Cached}",
        observation.ItemLabel,
        observation.Label,
        observation.Display,
        observation.Reused ? " (cached)" : ""
      );
    }
  }

  /// <summary>
  /// Print every pre-flight check the way the run reports any check: a failed
  /// <see cref="CheckSeverity.Error"/> check as <c>✗</c>, a skipped one as
  /// <c>–</c> with the prerequisite that failed, a passing one at debug level.
  /// A failed <see cref="CheckSeverity.Warn"/> check prints as <c>⚠</c> when
  /// <paramref name="logWarnings"/> is set (an item logs its own); a failed
  /// <see cref="CheckSeverity.Info"/> check is never surfaced.
  /// </summary>
  private void LogCheckReports(IReadOnlyList<ItemReport> reports, bool logWarnings)
  {
    foreach (var report in reports)
    {
      foreach (var result in report.Results)
      {
        switch (result.Outcome)
        {
          case CheckOutcome.Passed:
            _logger.LogDebug(
              "  ✓ {Item}: {Check}{Cached}",
              report.ItemLabel,
              result.Label,
              result.Reused ? " (cached)" : ""
            );
            break;
          case CheckOutcome.Skipped:
            _logger.LogInformation(
              "  – {Item}: {Check} ({Detail})",
              report.ItemLabel,
              result.Label,
              result.Detail
            );
            break;
          case CheckOutcome.Failed when result.Severity == CheckSeverity.Error:
            _logger.LogWarning(
              "  ✗ {Item}: {Check} ({Detail})",
              report.ItemLabel,
              result.Label,
              result.Detail
            );
            break;
          case CheckOutcome.Failed when result.Severity == CheckSeverity.Warn && logWarnings:
            _logger.LogWarning(
              "  ⚠ {Item}: {Check} ({Detail})",
              report.ItemLabel,
              result.Label,
              result.Detail
            );
            break;
          case CheckOutcome.Failed:
            break;
        }
      }
    }
  }

  /// <summary>
  /// Turn accumulated <see cref="PreFlightError"/>s into a
  /// <see cref="FlowResult"/> whose <see cref="StepResult.Failed"/> entries
  /// preserve per-error granularity (and per-cause FT3xxx codes via
  /// <see cref="RuntimeError.PreFlightFailed"/> → classifier delegation).
  /// Labels identify each error's source — DAG/structure, input items,
  /// registration hooks, services — matching the cause's natural addressee.
  /// Shared by the plan-build (structural) and per-flow pre-flight paths.
  /// </summary>
  private static FlowResult PreFlightFailuresToFlowResult(IReadOnlyList<PreFlightError> errors)
  {
    var failures = errors
      .Select(
        (err, i) =>
        {
          var label = err switch
          {
            PreFlightError.MissingInput mi => $"preflight:input:{mi.ItemId}",
            PreFlightError.SchemaDrift sd => $"preflight:input:{sd.ItemId}",
            PreFlightError.InspectionFailed iff => $"preflight:input:{iff.ItemId}",
            PreFlightError.CheckFailed cf => $"preflight:input:{cf.ItemId}:{cf.CheckId}",
            PreFlightError.ConstraintUnsatisfied cu =>
              $"preflight:constraint:{cu.ItemId}:{cu.Constraint}",
            PreFlightError.BindingFailed bf => $"preflight:binding:{bf.ItemId}",
            PreFlightError.ReadOnlyItemWritten ro =>
              $"preflight:read-only:{ro.ItemId}:{ro.StepLabel}",
            PreFlightError.CheckUnhonorable cu =>
              $"preflight:honoring:{cu.ItemId}:{cu.StepLabel}:{cu.CheckLabel}",
            PreFlightError.UnknownEnvironment ue => $"preflight:environment:{ue.Catalog}",
            PreFlightError.SliceMatchesNothing sm => $"preflight:slice:{sm.Selector}:{sm.Pattern}",
            PreFlightError.OverrideReachesNothing on => $"preflight:configuration:{on.Key}",
            PreFlightError.CacheManifestRefused => "preflight:cache-manifest",
            PreFlightError.StateNeedsMigration sm => $"preflight:state:{sm.Location}",
            PreFlightError.RecordedMetadataRefused rm => $"preflight:state:{rm.Location}",
            PreFlightError.StateLocked sl => $"preflight:state-lock:{sl.Location}",
            PreFlightError.StateStoreCannotLock sc => $"preflight:state-lock:{sc.Location}",
            PreFlightError.StateLockFailed sf => $"preflight:state-lock:{sf.Location}",
            PreFlightError.StateLockUnsafe lu => $"preflight:state-lock:{lu.Location}",
            PreFlightError.RecordedMetadataNotPersistent np => $"preflight:state:{np.Location}",
            PreFlightError.StateStoreUnusable su => $"preflight:state:{su.Label}",
            PreFlightError.DuplicateProducer dp => $"preflight:dag:{dp.ItemId}",
            PreFlightError.CircularDependency => $"preflight:dag:cycle[{i}]",
            PreFlightError.DuplicateLabel dl => $"preflight:dag:label:{dl.Scope}:{dl.Label}",
            PreFlightError.BulkTransferRungUnavailable bt => $"preflight:transfer:{bt.StepLabel}",
            PreFlightError.PublishRungUnavailable pr =>
              $"preflight:publish:{pr.StepLabel}:{pr.ItemLabel}",
            PreFlightError.TransientItemUndeletable tu => $"preflight:transient:{tu.ItemLabel}",
            PreFlightError.ProvisioningFailed pf => $"preflight:provisioning:{pf.ItemLabel}",
            PreFlightError.StagedWriteMix sw => $"preflight:staged-mix:{sw.StepLabel}:{sw.Store}",
            PreFlightError.RegistrationCheckFailed rcf => $"preflight:registration:{rcf.HookId}",
            PreFlightError.External ext => $"preflight:external:{ext.Cause.Category}",
            _ => $"preflight:[{i}]",
          };
          return (StepResult)
            new StepResult.Failed(label, new RuntimeError.PreFlightFailed(err), TimeSpan.Zero);
        }
      )
      .ToList();
    return new FlowResult(failures) { PreFlightFailed = true };
  }

  /// <summary>
  /// The cache manifest's lock record, held alongside the recorded metadata
  /// so concurrent saves of the manifest take turns; none when the manifest
  /// is in memory or its store can't hold one.
  /// </summary>
  private static ISupportsStateLock[] CacheLock(IItem<CacheManifest>? manifestItem) =>
    Flowthru.State.StateLocking.LockOf(manifestItem) is { } store ? [store] : [];

  private Flowthru.State.StateLocking Locking() =>
    _services.GetService<Flowthru.State.StateLocking>() ?? new Flowthru.State.StateLocking();

  /// <inheritdoc/>
  public IReadOnlyList<Flowthru.Data.Quality.CheckTimingRow> ResolveCheckTimings() =>
    _merged.Value switch
    {
      Validated<PreFlightError, MergedFlow>.Valid valid => Flowthru.Data.Quality.CheckMatrix.Of(
        valid.Value.Flow
      ),
      Validated<PreFlightError, MergedFlow>.Invalid invalid => throw new PreFlightFailedException(
        invalid.Errors
      ),
      _ => throw new InvalidOperationException("Unreachable: Validated is a closed sum"),
    };

  /// <inheritdoc/>
  public async Task<OnDemandReport> CheckAsync(
    IReadOnlyCollection<string>? items = null,
    bool force = false,
    TimeSpan stateLockWait = default,
    CancellationToken cancellationToken = default
  )
  {
    var flow = _merged.Value switch
    {
      Validated<PreFlightError, MergedFlow>.Valid valid => valid.Value.Flow,
      Validated<PreFlightError, MergedFlow>.Invalid invalid => throw new PreFlightFailedException(
        invalid.Errors
      ),
      _ => throw new InvalidOperationException("Unreachable: Validated is a closed sum"),
    };

    var used = flow
      .Steps.SelectMany(s => s.Inputs.Concat(s.Outputs))
      .GroupBy(i => i.Label, StringComparer.Ordinal)
      .Select(g => g.First())
      .ToList();
    var requested = items is { Count: > 0 }
      ? new HashSet<string>(items, StringComparer.Ordinal)
      : null;
    var unknown = requested?.Where(r => used.All(i => i.Label != r)).ToArray() ?? [];
    if (unknown.Length > 0)
      return new OnDemandReport([], [], unknown);
    var selected = requested is null ? used : used.Where(i => requested.Contains(i.Label)).ToList();
    var written = new HashSet<string>(
      flow.Steps.SelectMany(s => s.Outputs.Select(o => o.Label)),
      StringComparer.Ordinal
    );

    var manifestItem = _services.GetService<IItem<CacheManifest>>();
    var metadataRouting = Flowthru.State.RecordedMetadataRouting.Build(
      _services,
      _registry.CatalogTypes,
      declareAll: false
    );
    // A check holds the state lock alone, from before it reads the marks
    // until it has saved them, so no step rewrites an item between the check
    // judging its stored data and the check marking it.
    Flowthru.State.StateLockSession? stateLock = null;
    if (metadataRouting is not null)
    {
      switch (
        await Locking()
          .AcquireAsync(
            metadataRouting.Items,
            Flowthru.State.StateLockMode.Exclusive,
            "check",
            stateLockWait,
            cancellationToken,
            CacheLock(manifestItem)
          )
          .ConfigureAwait(false)
      )
      {
        case Flowthru.State.StateLockAcquisition.Acquired acquired:
          stateLock = acquired.Session;
          break;
        case Flowthru.State.StateLockAcquisition.Refused refused:
          throw new PreFlightFailedException(refused.Errors);
      }
    }
    await using var stateLockLease = stateLock;
    using var stateLockScope = stateLock?.Use();
    CheckCache? checkCache = null;
    if (manifestItem is not null)
    {
      if (Flowthru.State.StateStores.ChecksOf(manifestItem) is { Count: > 0 } manifestRefusals)
        throw new PreFlightFailedException(manifestRefusals);
      var load = await CacheManifestStore
        .LoadAsync(manifestItem, cancellationToken)
        .ConfigureAwait(false);
      var refusals = new List<PreFlightError>();
      if (CacheManifestStore.RefusalOf(load) is { } refusal)
        refusals.Add(refusal);
      IReadOnlyDictionary<string, InvalidItemMark>? marks = null;
      if (metadataRouting is not null)
      {
        var loaded = await metadataRouting.LoadAsync(cancellationToken).ConfigureAwait(false);
        marks = loaded.Marks;
        refusals.AddRange(loaded.Refusals);
      }
      if (refusals.Count > 0)
        throw new PreFlightFailedException(refusals);
      checkCache = load.TryGetManifest(out var manifest)
        ? new CheckCache(manifest, marks, force: force)
        : null;
    }
    using var checkCacheScope = CheckCache.Use(checkCache);

    // Resource checks: each (resource, label) once, with the items it affects.
    var resourceReports = new List<ResourceReport>();
    var resourceChecks = selected
      .OfType<IHasResourceChecks>()
      .SelectMany(i => i.ResourceChecks.Select(c => (Check: c, Item: i.Label)))
      .Where(e => (e.Check.ResolvedAt & CheckAt.OnDemand) != 0)
      .GroupBy(e => e.Check.Resource);
    foreach (var byResource in resourceChecks)
    {
      var results = new List<CheckResult>();
      foreach (var byLabel in byResource.GroupBy(e => e.Check.Label, StringComparer.Ordinal))
      {
        results.Add(
          await byLabel.First().Check.Evaluate(_services, cancellationToken).ConfigureAwait(false)
        );
      }
      resourceReports.Add(
        new ResourceReport(
          byResource.Key,
          results,
          byResource.Select(e => e.Item).Distinct(StringComparer.Ordinal).ToArray()
        )
      );
    }

    var itemReports = new List<ItemReport>();
    foreach (var item in selected)
    {
      if (
        await CheckOnDemandAsync(
            item,
            writtenByRun: written.Contains(item.Label),
            cancellationToken
          )
          .ConfigureAwait(false)
        is not { } report
      )
        continue;
      if (report.Results.Count > 0 || report.Observations.Count > 0 || !report.Loaded)
        itemReports.Add(report);
      // Failing data a step writes is no better than missing data: it is
      // marked invalid until a step rewrites it. A pass never clears a mark,
      // and an input no step writes is never marked, since no rewrite could
      // clear it.
      if (checkCache is not null && written.Contains(item.Label) && report.Errors.Count > 0)
      {
        checkCache.AddToMark(
          item.Label,
          report,
          CheckAt.OnDemand,
          await FingerprintOrNullAsync(item, cancellationToken).ConfigureAwait(false)
        );
        _logger.LogWarning(
          "Marked {Item} invalid: {Checks} failed on what's stored; a step must rewrite it",
          item.Label,
          string.Join(", ", report.Errors.Select(e => $"\"{e.Label}\""))
        );
      }
    }

    await SaveCheckStateAsync(checkCache, manifestItem, metadataRouting).ConfigureAwait(false);
    var stillInvalid = checkCache is null
      ? []
      : selected
        .Where(i => checkCache.InvalidMark(i.Label) is not null)
        .Select(i => i.Label)
        .ToList();
    if (stateLock is not null)
      await stateLock.VerifyAsync(cancellationToken).ConfigureAwait(false);
    return new OnDemandReport(itemReports, resourceReports, [])
    {
      InvalidItems = stillInvalid,
      StateLockLost = stateLock?.Lost,
    };
  }

  /// <summary>
  /// Judge <paramref name="item"/>'s stored data with its <c>OnDemand</c>
  /// checks, the built-ins it declared at <c>OnDemand</c> first; <c>null</c>
  /// when it has nothing to run on demand.
  /// </summary>
  private static async Task<ItemReport?> CheckOnDemandAsync(
    IItem item,
    bool writtenByRun,
    CancellationToken cancellationToken
  )
  {
    // The built-ins the item declared at OnDemand run first, as the head of
    // its chain: a failed one skips its on-demand checks.
    var builtinLabels = BuiltinCheckRuns.DeclaredAt(item, CheckAt.OnDemand, writtenByRun);
    var declaresChecks =
      item.Checking.Declared is { } declaring && (declaring.HasChecks || declaring.HasObservations);
    if (builtinLabels.Count == 0 && !declaresChecks)
      return null;
    IReadOnlyList<CheckResult> builtins = [];
    CheckResult? builtinFailed = null;
    if (builtinLabels.Count > 0)
    {
      var outcome = await BuiltinChecks
        .RunAsync(
          item,
          builtinLabels,
          Flowthru.Validation.PreFlight.PreFlightPipeline.PreFlightSampleRows,
          cancellationToken
        )
        .ConfigureAwait(false);
      if (outcome.ProbeFailure is { } why)
        outcome = BuiltinChecks.Unprobed(builtinLabels, why);
      builtins = outcome.Results;
      builtinFailed = outcome.Failed;
    }
    if (item.Checking.Declared is not { } checkedItem || !declaresChecks)
      return new ItemReport(item.Label, builtins);
    if (builtinFailed is not null)
    {
      var skipped = checkedItem.SkipChecksAt(
        CheckAt.OnDemand,
        Prerequisites.Because(builtinFailed.Label)
      );
      return new ItemReport(item.Label, [.. builtins, .. skipped.Results]);
    }
    var checkedResult = await checkedItem
      .RunStoredChecks(CheckAt.OnDemand, writtenByRun)
      .Run(cancellationToken)
      .ConfigureAwait(false);
    // Stored data that can't be loaded fails the item: its on-demand checks
    // are skipped and the report says why, rather than failing a built-in
    // check the item may never have declared.
    var report = checkedResult switch
    {
      EffResult<ItemReport>.Success ok => ok.Value,
      EffResult<ItemReport>.Failure f => checkedItem
        .SkipChecksAt(CheckAt.OnDemand, "the stored data couldn't be loaded")
        .LoadFailed(f.Error),
      _ => throw new InvalidOperationException("Unreachable: EffResult is a closed sum"),
    };
    return builtins.Count > 0 ? report.WithResults([.. builtins, .. report.Results]) : report;
  }

  /// <summary>The fingerprint of what <paramref name="item"/> stores; <c>null</c> when it has none or the probe fails.</summary>
  private static async Task<string?> FingerprintOrNullAsync(
    IItem item,
    CancellationToken cancellationToken
  ) =>
    item.TryGetFingerprint() is { } probe
    && await probe.Run(cancellationToken).ConfigureAwait(false) is EffResult<string>.Success ok
      ? ok.Value
      : null;

  /// <summary>
  /// Materialise every registered flow's <see cref="BuiltFlow"/>,
  /// then merge the union of their steps into a single
  /// <see cref="BuiltFlow"/>. Each registration's output items are
  /// stored under its label so <c>RunAsync</c> can slice
  /// when called with that label.
  /// </summary>
  /// <remarks>
  /// Returns the structural violations as <see cref="PreFlightError"/>
  /// data rather than throwing — assembling the merged DAG is a plan-build
  /// precondition (a cyclic / duplicate-producer / duplicate-label graph is
  /// un-runnable), so the caller surfaces it uniformly through
  /// <c>FlowResult</c>. Label-uniqueness violations accumulate across all
  /// registrations and short-circuit the dependency analysis (a duplicate
  /// label makes the analyzer's output unreliable).
  /// </remarks>
  private Validated<PreFlightError, MergedFlow> BuildMergedFlow()
  {
    var allSteps = new List<IStepNode>();
    var outputsByLabel = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
    var stepLabelsSeen = new HashSet<string>(StringComparer.Ordinal);
    var labelErrors = new List<PreFlightError>();

    // Resolving a catalog selects its environment, which throws on an unknown
    // name; report it as a value instead (catalog list, check).
    if (_registry.UnknownEnvironments() is { Count: > 0 } unknownEnvironments)
    {
      return Validated<PreFlightError, MergedFlow>.Fail(unknownEnvironments);
    }

    foreach (var registration in _registry.Flows)
    {
      // Resolving a flow reads its catalog items, which binds them: an item
      // whose binding can't resolve (a missing service, a malformed
      // override) is a pre-flight error, not an exception out of the run.
      // Every such item of the flow is reported, not only the first read.
      BuiltFlow? perFlow;
      IReadOnlyList<ItemBindingException> unbound;
      try
      {
        (perFlow, unbound) = ItemBindingException.Collecting(
          () => registration.Resolver(_services)
        );
      }
      catch (ItemBindingException ex)
      {
        (perFlow, unbound) = (null, [ex]);
      }
      if (unbound.Count > 0 || perFlow is null)
      {
        labelErrors.AddRange(
          unbound.Select(ex => new PreFlightError.BindingFailed(ex.ItemLabel, ex.Message))
        );
        continue;
      }
      if (!outputsByLabel.TryAdd(registration.Label, Array.Empty<string>()))
      {
        // Duplicate flow label — skip the whole registration so its steps
        // don't pollute the merged set under an ambiguous label.
        labelErrors.Add(new PreFlightError.DuplicateLabel(registration.Label, "flow"));
        continue;
      }

      foreach (var step in perFlow.Steps)
      {
        if (!stepLabelsSeen.Add(step.Label))
        {
          // Duplicate step label across the merged DAG — record and skip
          // this step; keep scanning so every collision is reported at once.
          labelErrors.Add(new PreFlightError.DuplicateLabel(step.Label, "step"));
          continue;
        }
        allSteps.Add(step);
      }

      outputsByLabel[registration.Label] = perFlow
        .Steps.SelectMany(s => s.Outputs.Select(o => o.Label))
        .Distinct()
        .ToList();
    }

    labelErrors.AddRange(DuplicateItemLabelPreFlight.Check(_services, _registry.CatalogTypes));
    labelErrors.AddRange(ConfigurationOverridePreFlight.Check(_services, _registry.CatalogTypes));

    // Label uniqueness and bound items are prerequisites for meaningful
    // dependency analysis — bail with the accumulated errors before analysing.
    if (labelErrors.Count > 0)
    {
      return Validated<PreFlightError, MergedFlow>.Fail(labelErrors);
    }

    // Run DependencyAnalyzer over the union — surfaces cycles and
    // duplicate-producer violations across registered flows, not
    // just within one of them.
    var analysis = DependencyAnalyzer.Analyse(allSteps);
    return analysis switch
    {
      DependencyAnalyzer.Result.Ok ok => Validated<PreFlightError, MergedFlow>.Pure(
        new MergedFlow(
          new BuiltFlow("__merged__", ok.Order, ok.ProducerByItemLabel),
          ok.ProducerByItemLabel,
          outputsByLabel
        )
      ),
      DependencyAnalyzer.Result.CycleDetected c => Validated<PreFlightError, MergedFlow>.Fail(
        new PreFlightError.CircularDependency(c.Cycle)
      ),
      DependencyAnalyzer.Result.DuplicateProducer d => Validated<PreFlightError, MergedFlow>.Fail(
        new PreFlightError.DuplicateProducer(d.ItemLabel, d.StepLabels)
      ),
      _ => throw new InvalidOperationException(
        "Unreachable: DependencyAnalyzer.Result is a closed sum"
      ),
    };
  }

  /// <summary>
  /// Merged-DAG bundle: the combined <see cref="BuiltFlow"/> plus
  /// the producer map and per-label-output index used by slicing.
  /// </summary>
  private sealed record MergedFlow(
    BuiltFlow Flow,
    IReadOnlyDictionary<string, IStepNode> ProducerByItemLabel,
    IReadOnlyDictionary<string, IReadOnlyList<string>> OutputsByLabel
  );

  // A missed cache write isn't fatal (the next run redoes the work), but it
  // isn't silent either.
  private void WarnCacheNotSaved(RuntimeError? error)
  {
    if (error is not null)
      _logger.LogWarning(
        "Couldn't save the cache manifest, so the next run redoes what this one recorded: {Error}",
        error.Message
      );
  }

  /// <summary>
  /// Save the run's check results to the cache manifest and its invalid-mark
  /// changes to the recorded metadata; either is skipped when the run has no
  /// usable store for it.
  /// </summary>
  /// <summary>
  /// Save the check results and invalid marks <paramref name="checkCache"/>
  /// holds. Not under the operation's token: an operation cancelled by
  /// Ctrl-C still records the marks it found, under a bounded deadline.
  /// </summary>
  private async Task SaveCheckStateAsync(
    CheckCache? checkCache,
    IItem<CacheManifest>? manifestItem,
    Flowthru.State.RecordedMetadataRouting? metadataRouting
  )
  {
    if (checkCache is null)
      return;
    using var deadline = CleanupDeadline.Start();
    var cancellationToken = deadline.Token;
    if (manifestItem is not null)
      WarnCacheNotSaved(
        await checkCache.SaveAsync(manifestItem, cancellationToken).ConfigureAwait(false)
      );
    if (metadataRouting is not null)
      await SaveRecordedMetadataAsync(metadataRouting, checkCache, cancellationToken)
        .ConfigureAwait(false);
  }

  /// <summary>
  /// Save the run's invalid-mark changes, and warn when any weren't saved: a
  /// lost mark would let a later run read data a check failed.
  /// </summary>
  private async Task SaveRecordedMetadataAsync(
    Flowthru.State.RecordedMetadataRouting routing,
    CheckCache checkCache,
    CancellationToken cancellationToken
  )
  {
    var unsaved = await routing
      .SaveAsync(checkCache.InvalidityChanges(), cancellationToken)
      .ConfigureAwait(false);
    if (unsaved.Count > 0)
    {
      _logger.LogWarning(
        "Couldn't save recorded metadata, so invalid-mark changes for {Items} were lost. A later run may read an item a check failed.",
        string.Join(", ", unsaved)
      );
    }
  }
}
