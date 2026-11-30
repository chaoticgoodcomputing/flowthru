using System.Diagnostics;
using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;
using Flowthru.Data.Storage;
using Flowthru.Diagnostics;
using Flowthru.Flow;
using Flowthru.Validation.Runtime;
using Microsoft.Extensions.DependencyInjection;

namespace Flowthru.Validation.PreFlight;

/// <summary>
/// Runs the pre-flight contribution layers against a built flow and
/// combines their outcomes via
/// <see cref="Validated.ZipAll{TError, TValue}"/> so the user sees every
/// problem at once, not one error per re-run. The layers split across the
/// I/O boundary (see <see cref="PreFlightScope"/>):
/// <list type="bullet">
///   <item><b>Hermetic</b> (run at every scope): C# service-dependency DI
///   registration presence, dispatcher presence for
///   <see cref="ServiceDependency.External"/> refs, and
///   <see cref="IFlowValidationHook"/>s that self-classify as hermetic via
///   <see cref="IFlowValidationHook.MinimumDepth"/>.</item>
///   <item><b>Full only</b>: the built-in and declared checks of every input
///   item, non-hermetic <see cref="IFlowValidationHook"/>s, caller-supplied
///   service inspections, and <c>dispatcher.Inspect</c> probes.</item>
/// </list>
/// </summary>
/// <remarks>
/// <para>
/// Per §2.5, the pre-flight pipeline is the system-level invariant
/// that a flow which passes pre-flight should always complete
/// successfully. Adding a new closed <see cref="PreFlightError"/>
/// case is the way Core lifts a runtime invariant into a build-time
/// or pre-run check.
/// </para>
/// </remarks>
public static class PreFlightPipeline
{
  /// <summary>How many rows the sample tier (<c>PreFlightSample</c>) judges.</summary>
  public const int PreFlightSampleRows = 100;

  /// <summary>
  /// Run every layer for <paramref name="flow"/>. The adapter layer
  /// is always run; <paramref name="hooks"/>,
  /// <paramref name="serviceProbes"/>, and
  /// <paramref name="serviceRefDispatchers"/> default to empty.
  /// </summary>
  /// <param name="flow">The built flow whose external inputs are inspected.</param>
  /// <param name="hooks">Flow-level validation hooks; null = none.</param>
  /// <param name="serviceProbes">Service-inspector probes; null = none.</param>
  /// <param name="serviceRefDispatchers">
  /// Extension-supplied dispatchers for
  /// <see cref="ServiceDependency.External"/> service references. Each dispatcher
  /// declares the <see cref="IServiceDependencyDispatcher.Category"/> it handles;
  /// the pipeline routes every external service ref encountered in the
  /// flow's <c>ServiceDependencies</c> to its matching dispatcher's
  /// <see cref="IServiceDependencyDispatcher.Inspect"/>. A category with no
  /// registered dispatcher surfaces as
  /// <see cref="PreFlightError.RegistrationCheckFailed"/>.
  /// </param>
  /// <param name="inspectionLevel">Adapter inspection depth.</param>
  /// <param name="maxDegreeOfParallelism">
  /// Maximum number of adapter inspections to run concurrently. The
  /// default <c>1</c> preserves the historical sequential behaviour
  /// (deterministic ordering, no concurrency); values <c>&gt; 1</c>
  /// dispatch up to N inspections in flight at once. Errors aggregate
  /// regardless of concurrency — none are dropped.
  /// </param>
  /// <param name="scope">
  /// The I/O boundary. <see cref="PreFlightScope.Full"/> (default) runs
  /// every layer; <see cref="PreFlightScope.Hermetic"/> runs only the
  /// hermetic checks (C# DI-presence, dispatcher presence, and hooks whose
  /// <see cref="IFlowValidationHook.MinimumDepth"/> is Hermetic) and skips
  /// adapter inspection, non-hermetic hooks, service probes, and
  /// <c>dispatcher.Inspect</c>.
  /// </param>
  /// <param name="serviceProviderIsService">
  /// DI-registration query used by the hermetic C# service-dependency
  /// check. When null the check is skipped (e.g. a container that doesn't
  /// expose <see cref="IServiceProviderIsService"/>).
  /// </param>
  /// <param name="services">
  /// The host's services, which resource checks resolve their handles from.
  /// When null, a resource check that needs a handle fails.
  /// </param>
  public static FlowIO<Validated<PreFlightError, FlowUnit>> Run(
    BuiltFlow flow,
    IReadOnlyList<IFlowValidationHook>? hooks = null,
    IReadOnlyList<FlowIO<Validated<PreFlightError, FlowUnit>>>? serviceProbes = null,
    IReadOnlyList<IServiceDependencyDispatcher>? serviceRefDispatchers = null,
    InspectionLevel inspectionLevel = InspectionLevel.Shallow,
    int maxDegreeOfParallelism = 1,
    PreFlightScope scope = PreFlightScope.Full,
    IServiceProviderIsService? serviceProviderIsService = null,
    IServiceProvider? services = null
  ) =>
    RunWithReport(
        flow,
        hooks,
        serviceProbes,
        serviceRefDispatchers,
        inspectionLevel,
        maxDegreeOfParallelism,
        scope,
        serviceProviderIsService,
        services
      )
      .Map(report => report.Outcome);

  /// <summary>
  /// <see cref="Run"/>, also returning the check report of every input item
  /// pre-flight checked (ADR 0012): built-in checks first, then declared
  /// checks, with the checks after a failed prerequisite marked Skipped.
  /// </summary>
  public static FlowIO<PreFlightReport> RunWithReport(
    BuiltFlow flow,
    IReadOnlyList<IFlowValidationHook>? hooks = null,
    IReadOnlyList<FlowIO<Validated<PreFlightError, FlowUnit>>>? serviceProbes = null,
    IReadOnlyList<IServiceDependencyDispatcher>? serviceRefDispatchers = null,
    InspectionLevel inspectionLevel = InspectionLevel.Shallow,
    int maxDegreeOfParallelism = 1,
    PreFlightScope scope = PreFlightScope.Full,
    IServiceProviderIsService? serviceProviderIsService = null,
    IServiceProvider? services = null
  )
  {
    if (flow is null)
      throw new ArgumentNullException(nameof(flow));
    if (maxDegreeOfParallelism < 1)
    {
      throw new ArgumentOutOfRangeException(
        nameof(maxDegreeOfParallelism),
        maxDegreeOfParallelism,
        "maxDegreeOfParallelism must be >= 1."
      );
    }

    return FlowIO.LiftAsync(async ct =>
    {
      using var activity = FlowthruActivitySource.Source.StartActivity(
        FlowthruActivitySource.PreFlightActivityName,
        ActivityKind.Internal
      );

      var aggregated = new List<Validated<PreFlightError, FlowUnit>>();
      var itemReports = new List<ItemReport>();

      // Layer 0 (hermetic — runs at every scope) — C# service-dependency DI
      // registration presence. Walk every step's ServiceDependencies, filter
      // to the C# variants (CSharp / CacheNeutral carry a ServiceType),
      // dedupe by type, and check the type is registered in DI without
      // resolving it (IServiceProviderIsService.IsService is registration-
      // only — no factory runs, no I/O). Catches "StepX injects IFoo but
      // nothing registered IFoo" offline, before any live probe. Skipped
      // when the container doesn't expose IServiceProviderIsService.
      if (serviceProviderIsService is not null)
      {
        var seenServiceTypes = new HashSet<Type>();
        foreach (var step in flow.Steps)
        {
          foreach (var dependency in step.ServiceDependencies)
          {
            var serviceType = dependency switch
            {
              ServiceDependency.CSharp cs => cs.ServiceType,
              ServiceDependency.CacheNeutral cn => cn.ServiceType,
              ServiceDependency.External => null,
            };
            if (serviceType is null)
              continue;
            if (!seenServiceTypes.Add(serviceType))
              continue;
            if (serviceProviderIsService.IsService(serviceType))
              continue;

            aggregated.Add(
              Validated<PreFlightError, FlowUnit>.Fail(
                new PreFlightError.RegistrationCheckFailed(
                  HookId: $"service-dep:{serviceType.FullName ?? serviceType.Name}",
                  CheckMessage: $"C# service dependency '{serviceType.Name}' "
                    + $"(referenced by step '{step.Label}') is not registered in DI.",
                  Details: $"Register {serviceType.FullName ?? serviceType.Name} on the "
                    + "host's service collection before AddFlowthru, or remove the dependency."
                )
              )
            );
          }
        }
      }

      // Layer 0.5 (hermetic — runs at every scope) — bulk-transfer rung
      // negotiation. Each transfer step's endpoints negotiated (lazily,
      // once) which execution rung the pairing runs on; probing endpoint
      // capabilities is type tests and identity metadata only, so an
      // offline smoke test still catches a transfer with no executable
      // rung. The pipeline folds each verdict into the aggregate; a
      // successful negotiation's selected rung is reported by the host
      // alongside the other plan decisions.
      foreach (var step in flow.Steps)
      {
        foreach (var output in step.Outputs)
        {
          if (output is not IBulkTransferEndpoint endpoint)
            continue;
          aggregated.Add(endpoint.Negotiation.Map(_ => FlowUnit.Default));
        }
      }

      // Layer 0.75 (hermetic — runs at every scope) — item constraints
      // (ADR 0011), compared against each item's bound traits.
      aggregated.AddRange(ConstraintPreFlight.Check(flow));

      // Layer 1 (Full scope only — reads each external input's storage
      // medium, which is I/O) — the built-in checks of every external
      // input. An "external" input is one whose label is NOT produced by any
      // step in this flow — intermediate items that some upstream step writes
      // won't exist until the flow runs, so inspecting them at pre-flight
      // time is a category error.
      var producedItemLabels = new HashSet<string>(
        flow.Steps.SelectMany(s => s.Outputs.Select(o => o.Label)),
        StringComparer.Ordinal
      );

      // Collect every distinct external input so each adapter is
      // inspected at most once even if more than one step consumes it.
      // Left empty under Hermetic scope so the execution below is a no-op.
      var externalInputs = new List<IItem>();
      if (scope == PreFlightScope.Full)
      {
        var seenInputLabels = new HashSet<string>(StringComparer.Ordinal);
        foreach (var step in flow.Steps)
        {
          foreach (var input in step.Inputs)
          {
            if (producedItemLabels.Contains(input.Label))
              continue;
            if (!seenInputLabels.Add(input.Label))
              continue;
            externalInputs.Add(input);
          }
        }
      }

      // Resource checks (ADR 0012; Full scope only — they reach live
      // resources) — the head of the prerequisite chain. Bindings contribute
      // them keyed by the ServiceDependency they use; each (resource, label)
      // runs once however many items contribute it, and is reported once with
      // the items it affects. A failed Error resource check skips every
      // dependent item's checks.
      var resourceReports = new List<ResourceReport>();
      var blockedBy = new Dictionary<string, CheckResult>(StringComparer.Ordinal);
      var resourceTiers =
        inspectionLevel == InspectionLevel.Deep ? CheckTimings.PreFlight : CheckAt.PreFlightSample;
      if (scope == PreFlightScope.Full)
      {
        // Deduplicate on the bindings' ServiceDependencies: descriptions over
        // the same service report equal values, so every item bound through
        // a resource is affected by its checks, whichever binding
        // contributed them.
        var contributed =
          new Dictionary<(ServiceDependency, string), (ResourceCheck Check, List<string> Items)>();
        var boundThrough = new Dictionary<ServiceDependency, List<string>>();
        var allItems = flow.Steps.SelectMany(s => s.Inputs.Concat(s.Outputs)).ToList();
        foreach (var item in allItems)
        {
          if (item is not IHasResourceChecks bound)
            continue;
          foreach (var dependency in bound.BindingDependencies)
          {
            if (!boundThrough.TryGetValue(dependency, out var labels))
              boundThrough.Add(dependency, labels = new List<string>());
            if (!labels.Contains(item.Label))
              labels.Add(item.Label);
          }
        }
        foreach (var item in allItems)
        {
          if (item is not IHasResourceChecks bound)
            continue;
          foreach (var check in bound.ResourceChecks)
          {
            // A resource check runs at the pre-flight tiers this depth
            // selects (ADR 0013); one pinned elsewhere waits for its tier
            // or for `flowthru check`.
            if ((check.ResolvedAt & resourceTiers) == 0)
              continue;
            contributed.TryAdd(
              (check.Resource, check.Label),
              (check, boundThrough[check.Resource])
            );
          }
        }

        foreach (var byResource in contributed.Values.GroupBy(e => e.Check.Resource))
        {
          var results = new List<CheckResult>();
          var affected = new List<string>();
          foreach (var (check, items) in byResource)
          {
            var result = await check.Evaluate(services, ct).ConfigureAwait(false);
            results.Add(result);
            affected.AddRange(items.Where(i => !affected.Contains(i)));
            if (!Prerequisites.Blocks(result))
              continue;
            foreach (var item in items)
              blockedBy.TryAdd(item, result);
            aggregated.Add(
              Validated<PreFlightError, FlowUnit>.Fail(
                new PreFlightError.CheckFailed(
                  check.Resource.DisplayName,
                  result.Id,
                  result.Label,
                  $"{result.Detail}; affects {items.Count} item(s): {string.Join(", ", items)}"
                )
              )
            );
          }
          resourceReports.Add(new ResourceReport(byResource.Key, results, affected));
        }
      }

      // Per-input checks (ADR 0012) — the built-in checks the item's binding
      // contributed, run at the level-appropriate probe, then the declared
      // checks. They
      // form a prerequisite chain: a failed link skips every later check,
      // so one cause is reported once rather than as a wall of symptoms.
      async Task<(Validated<PreFlightError, FlowUnit> Outcome, ItemReport? Report)> InspectOne(
        IItem input
      )
      {
        // Per-item cap: when the item declares a ceiling via
        // IItem<T>.WithMaxInspectionLevel(...), the effective level
        // is the tighter of the caller-requested level and the cap.
        // Items without a cap run at the caller-requested level.
        var effectiveLevel = input.MaxInspectionLevel is { } cap
          ? (InspectionLevel)Math.Min((int)inspectionLevel, (int)cap)
          : inspectionLevel;

        // Skip the item entirely when the cap drives effective to
        // None — lets a catalog author flag "trust the producer;
        // don't probe" on a per-item basis.
        if (effectiveLevel == InspectionLevel.None)
        {
          return (Validated<PreFlightError, FlowUnit>.Pure(FlowUnit.Default), null);
        }

        // A failed resource check the item depends on skips all of its
        // checks; the resource check itself was reported once above.
        // The declared checks pre-flight runs (ADR 0013): the sample tier at
        // shallow depth, on the first rows; both tiers at deep, on every row.
        var tiers = effectiveLevel switch
        {
          InspectionLevel.Deep => CheckTimings.PreFlight,
          InspectionLevel.Shallow => CheckAt.PreFlightSample,
          _ => CheckAt.Auto,
        };
        int? sampleRows = effectiveLevel == InspectionLevel.Shallow ? PreFlightSampleRows : null;

        if (blockedBy.TryGetValue(input.Label, out var failedResource))
        {
          var builtinsSkipped = BuiltinChecks.SkippedAt(effectiveLevel, failedResource);
          var declaredSkipped =
            tiers != CheckAt.Auto && input is ICheckedItem c && c.HasChecksAt(tiers)
              ? c.SkipChecksAt(tiers, Prerequisites.Because(failedResource.Label)).Results
              : [];
          return (
            Validated<PreFlightError, FlowUnit>.Pure(FlowUnit.Default),
            new ItemReport(input.Label, [.. builtinsSkipped, .. declaredSkipped])
          );
        }

        var runResult = await BuiltinCheckRuns
          .Of(input, effectiveLevel)
          .Run(ct)
          .ConfigureAwait(false);
        var run = runResult switch
        {
          EffResult<BuiltinCheckRun>.Success ok => ok.Value,
          EffResult<BuiltinCheckRun>.Failure failure => null,
        };
        if (run is null)
        {
          var message = ((EffResult<BuiltinCheckRun>.Failure)runResult).Error.Message;
          return (
            Validated<PreFlightError, FlowUnit>.Fail(
              new PreFlightError.InspectionFailed(input.Label, message)
            ),
            null
          );
        }

        var inspection = run.Probe;
        IReadOnlyList<CheckResult> builtins =
        [
          .. BuiltinChecks.FromInspection(inspection, effectiveLevel, out var failed),
          .. run.Warnings,
        ];
        var checkedItem = input as ICheckedItem;

        // Declared checks run at the tiers this depth selects, and only once
        // the built-in checks passed.
        if (tiers == CheckAt.Auto || checkedItem is null || !checkedItem.HasChecksAt(tiers))
        {
          return (
            ToValidated(inspection, input.Label, effectiveLevel, failed),
            new ItemReport(input.Label, builtins)
          );
        }
        if (failed is not null)
        {
          var skipped = checkedItem.SkipChecksAt(tiers, Prerequisites.Because(failed.Label));
          return (
            ToValidated(inspection, input.Label, effectiveLevel, failed),
            new ItemReport(input.Label, [.. builtins, .. skipped.Results])
          );
        }

        var (declaredOutcome, declared) = await RunChecks(checkedItem, tiers, sampleRows)
          .ConfigureAwait(false);
        return (
          declaredOutcome,
          new ItemReport(input.Label, [.. builtins, .. declared?.Results ?? []])
        );
      }

      async Task<(Validated<PreFlightError, FlowUnit>, ItemReport?)> RunChecks(
        ICheckedItem item,
        CheckAt tiers,
        int? sampleRows
      )
      {
        var result = await item.RunChecksAt(tiers, sampleRows).Run(ct).ConfigureAwait(false);
        return result switch
        {
          EffResult<ItemReport>.Success ok => (
            ok.Value.Errors.Count == 0
              ? Validated<PreFlightError, FlowUnit>.Pure(FlowUnit.Default)
              : new Validated<PreFlightError, FlowUnit>.Invalid(
                ok.Value.Errors.Select(e =>
                    (PreFlightError)
                      new PreFlightError.CheckFailed(item.Label, e.Id, e.Label, e.Detail ?? "")
                  )
                  .ToList()
              ),
            ok.Value
          ),
          EffResult<ItemReport>.Failure failure => (
            Validated<PreFlightError, FlowUnit>.Fail(
              new PreFlightError.InspectionFailed(item.Label, failure.Error.Message)
            ),
            null
          ),
        };
      }

      var perInput = new List<(Validated<PreFlightError, FlowUnit> Outcome, ItemReport? Report)>();

      // Configuration items' checks run from Hermetic depth up (ADR 0013):
      // their values were loaded into IConfiguration when the host was built,
      // so checking them reaches nothing outside the process. At Full scope
      // they go through the per-input path with every other input.
      if (scope == PreFlightScope.Hermetic)
      {
        var seenConfiguration = new HashSet<string>(StringComparer.Ordinal);
        foreach (var step in flow.Steps)
        {
          foreach (var input in step.Inputs)
          {
            if (producedItemLabels.Contains(input.Label))
              continue;
            if (input.StorageKind != CheckTimings.ConfigurationStorageKind)
              continue;
            if (
              input is not ICheckedItem configuration
              || !configuration.HasChecksAt(CheckTimings.PreFlight)
            )
              continue;
            if (!seenConfiguration.Add(input.Label))
              continue;
            perInput.Add(
              await RunChecks(configuration, CheckTimings.PreFlight, null).ConfigureAwait(false)
            );
          }
        }
      }
      if (maxDegreeOfParallelism == 1 || externalInputs.Count <= 1)
      {
        // Sequential fast path — preserves deterministic ordering.
        foreach (var input in externalInputs)
        {
          perInput.Add(await InspectOne(input).ConfigureAwait(false));
        }
      }
      else
      {
        // Bounded parallel fan-out. SemaphoreSlim caps in-flight
        // inspections at maxDegreeOfParallelism; we don't rely on
        // Parallel.ForEachAsync so we keep async-friendly semantics
        // (each FlowIO awaits independently) and aggregate
        // every result regardless of failures elsewhere.
        var gate = new SemaphoreSlim(maxDegreeOfParallelism, maxDegreeOfParallelism);
        var tasks = new List<Task<(Validated<PreFlightError, FlowUnit>, ItemReport?)>>(
          externalInputs.Count
        );
        foreach (var input in externalInputs)
        {
          var captured = input;
          tasks.Add(
            Task.Run(
              async () =>
              {
                await gate.WaitAsync(ct).ConfigureAwait(false);
                try
                {
                  return await InspectOne(captured).ConfigureAwait(false);
                }
                finally
                {
                  gate.Release();
                }
              },
              ct
            )
          );
        }
        perInput.AddRange(await Task.WhenAll(tasks).ConfigureAwait(false));
      }
      aggregated.AddRange(perInput.Select(p => p.Outcome));
      itemReports.AddRange(perInput.Where(p => p.Report is not null).Select(p => p.Report!));

      // Write targets (Full scope, shallow and deep) — "write target should be
      // reachable" on every item the flow writes, apart from in-memory ones.
      // On an item a failed resource check blocks, the check is reported
      // Skipped, naming that resource check; an item capped at None isn't
      // probed.
      if (
        scope == PreFlightScope.Full
        && inspectionLevel is InspectionLevel.Shallow or InspectionLevel.Deep
      )
      {
        var seenOutputs = new HashSet<string>(StringComparer.Ordinal);
        foreach (var output in flow.Steps.SelectMany(s => s.Outputs))
        {
          if (!seenOutputs.Add(output.Label))
            continue;
          if (output is not IHasBuiltinChecks)
            continue;
          if (output is not IHasBindingTraits { BindingTraits.InMemory: false })
            continue;
          if (output.MaxInspectionLevel == InspectionLevel.None)
            continue;
          if (blockedBy.TryGetValue(output.Label, out var failedResource))
          {
            itemReports.Add(
              new ItemReport(
                output.Label,
                BuiltinChecks.SkippedAt(InspectionLevel.Target, failedResource)
              )
            );
            continue;
          }

          var (outcome, report) = await ProbeWriteTarget(output).ConfigureAwait(false);
          aggregated.Add(outcome);
          if (report is not null)
            itemReports.Add(report);
        }
      }

      async Task<(Validated<PreFlightError, FlowUnit>, ItemReport?)> ProbeWriteTarget(IItem output)
      {
        var result = await BuiltinCheckRuns
          .Of(output, InspectionLevel.Target)
          .Run(ct)
          .ConfigureAwait(false);
        if (result is EffResult<BuiltinCheckRun>.Failure failure)
        {
          return (
            Validated<PreFlightError, FlowUnit>.Fail(
              new PreFlightError.InspectionFailed(output.Label, failure.Error.Message)
            ),
            null
          );
        }
        var run = ((EffResult<BuiltinCheckRun>.Success)result).Value;
        IReadOnlyList<CheckResult> builtins =
        [
          .. BuiltinChecks.FromInspection(run.Probe, InspectionLevel.Target, out var failed),
          .. run.Warnings,
        ];
        return (
          ToValidated(run.Probe, output.Label, InspectionLevel.Target, failed),
          new ItemReport(output.Label, builtins)
        );
      }

      // Layer 2 — caller-supplied flow validation hooks. Hooks
      // self-classify on the I/O ladder via MinimumDepth: at Hermetic
      // scope only hooks that declare themselves hermetic (their check
      // reaches nothing outside the process) run; Full scope runs every
      // hook supplied. The caller (FlowthruService) additionally filters
      // by the run's exact depth, so a Deep-only hook never reaches a
      // Shallow run.
      if (hooks is not null)
      {
        foreach (var hook in hooks)
        {
          if (scope != PreFlightScope.Full && hook.MinimumDepth > Flow.ValidationDepth.Hermetic)
          {
            continue;
          }

          var result = await hook.Validate(flow).Run(ct).ConfigureAwait(false);
          aggregated.Add(
            result switch
            {
              EffResult<Validated<PreFlightError, FlowUnit>>.Success ok => ok.Value,
              EffResult<Validated<PreFlightError, FlowUnit>>.Failure failure => Validated<
                PreFlightError,
                FlowUnit
              >.Fail(new PreFlightError.InspectionFailed(hook.HookId, failure.Error.Message)),
            }
          );
        }
      }

      // Layer 3 (Full scope only — reachability probes against live
      // resources) — caller-supplied service-inspector probes.
      if (scope == PreFlightScope.Full && serviceProbes is not null)
      {
        foreach (var probe in serviceProbes)
        {
          var result = await probe.Run(ct).ConfigureAwait(false);
          aggregated.Add(
            result switch
            {
              EffResult<Validated<PreFlightError, FlowUnit>>.Success ok => ok.Value,
              EffResult<Validated<PreFlightError, FlowUnit>>.Failure failure => Validated<
                PreFlightError,
                FlowUnit
              >.Fail(new PreFlightError.InspectionFailed("service-probe", failure.Error.Message)),
            }
          );
        }
      }

      // Layer 4 — dispatcher-resolved external service refs. Walk every
      // step's ServiceDependencies, filter to ServiceDependency.External, dedupe
      // by DagId so each unique extension service is probed at most once
      // per flow, then route to the dispatcher registered for the ref's
      // Category. An external category with no registered dispatcher is
      // a registration error — extensions that introduce a service-ref
      // category must also register a dispatcher to resolve it. The loop
      // runs unconditionally: zero dispatchers + zero External refs is a
      // no-op; zero dispatchers + any External ref surfaces as
      // RegistrationCheckFailed (the fail-loud default for incomplete
      // extension wiring).
      {
        // Build a category → dispatcher index up front; last-write-wins
        // on duplicate categories (matches the IServiceDependencyDispatcher
        // contract: "categories must be unique").
        var dispatchersByCategory = new Dictionary<string, IServiceDependencyDispatcher>(
          StringComparer.Ordinal
        );
        if (serviceRefDispatchers is not null)
        {
          foreach (var dispatcher in serviceRefDispatchers)
          {
            dispatchersByCategory[dispatcher.Category] = dispatcher;
          }
        }

        var seenServiceDependencyIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var step in flow.Steps)
        {
          foreach (var dependency in step.ServiceDependencies)
          {
            if (dependency is not ServiceDependency.External external)
              continue;
            if (!seenServiceDependencyIds.Add(external.Cause.DagId))
              continue;

            // Presence check (hermetic — pure dictionary lookup, no I/O):
            // a referenced category with no registered dispatcher is a
            // wiring error surfaced at every scope.
            if (!dispatchersByCategory.TryGetValue(external.Cause.Category, out var dispatcher))
            {
              aggregated.Add(
                Validated<PreFlightError, FlowUnit>.Fail(
                  new PreFlightError.RegistrationCheckFailed(
                    HookId: $"service-ref-dispatch:{external.Cause.Category}",
                    CheckMessage: $"No IServiceDependencyDispatcher registered for category "
                      + $"'{external.Cause.Category}' (referenced by service ref "
                      + $"'{external.Cause.DagId}' on step '{step.Label}').",
                    Details: "Extensions that introduce a ServiceDependency.External category must also "
                      + "register an IServiceDependencyDispatcher with that Category via DI."
                  )
                )
              );
              continue;
            }

            // Inspect probe (Full scope only — the dispatcher reaches the
            // live resource, e.g. probing the Python interpreter).
            if (scope != PreFlightScope.Full)
              continue;

            var result = await dispatcher.Inspect(external.Cause).Run(ct).ConfigureAwait(false);
            aggregated.Add(
              result switch
              {
                EffResult<Validated<PreFlightError, FlowUnit>>.Success ok => ok.Value,
                EffResult<Validated<PreFlightError, FlowUnit>>.Failure failure => Validated<
                  PreFlightError,
                  FlowUnit
                >.Fail(
                  new PreFlightError.InspectionFailed(external.Cause.DagId, failure.Error.Message)
                ),
              }
            );
          }
        }
      }

      var combined = Validated.ZipAll(aggregated).Map(_ => FlowUnit.Default);
      if (combined is Validated<PreFlightError, FlowUnit>.Invalid invalid)
      {
        activity?.SetTag(FlowthruActivitySource.TagPreFlightErrorCount, invalid.Errors.Count);
        activity?.SetStatus(
          ActivityStatusCode.Error,
          $"{invalid.Errors.Count} pre-flight error(s)"
        );
      }
      else
      {
        activity?.SetStatus(ActivityStatusCode.Ok);
      }
      return new PreFlightReport(combined, itemReports, resourceReports);
    });
  }

  /// <summary>
  /// Translate a <see cref="ValidationResult"/> emitted by an adapter
  /// into a <see cref="Validated{TError, TValue}"/> over
  /// <see cref="PreFlightError"/>. Each
  /// <see cref="ValidationError"/> maps to the closest matching
  /// closed-sum case.
  /// </summary>
  /// <remarks>
  /// Only the errors of <paramref name="failed"/> (the first built-in check
  /// that failed) are reported; the checks after it were skipped, so their
  /// errors would only repeat the cause.
  /// </remarks>
  private static Validated<PreFlightError, FlowUnit> ToValidated(
    ValidationResult result,
    string itemLabel,
    InspectionLevel level,
    CheckResult? failed
  )
  {
    if (failed is null)
      return Validated<PreFlightError, FlowUnit>.Pure(FlowUnit.Default);
    var errors = result
      .Errors.Where(e => BuiltinChecks.Classify(e.ErrorType, level) == failed.Label)
      .Select<ValidationError, PreFlightError>(e =>
        e.ErrorType switch
        {
          ValidationErrorType.NotFound => new PreFlightError.MissingInput(itemLabel, e.Message),
          ValidationErrorType.SchemaMismatch => new PreFlightError.SchemaDrift(
            itemLabel,
            "expected schema",
            e.Message
          ),
          _ => new PreFlightError.InspectionFailed(itemLabel, e.Message),
        }
      )
      .ToList();
    return new Validated<PreFlightError, FlowUnit>.Invalid(errors);
  }
}
