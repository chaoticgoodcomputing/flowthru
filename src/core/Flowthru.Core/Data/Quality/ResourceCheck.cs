using System.Collections;
using System.Runtime.CompilerServices;
using Flowthru.Validation.Runtime;
using Microsoft.Extensions.DependencyInjection;

namespace Flowthru.Data.Quality;

/// <summary>
/// A check on a resource that items share, such as "database should be
/// reachable" for a <c>DbContext</c> that eight items bind to.
/// Contributed by binding descriptions through
/// <see cref="Catalog.IBinding{T}.ResourceChecks"/>; built with
/// <c>Resource.Of(dependency).Using&lt;THandle&gt;().Check(…)</c>.
/// </summary>
/// <remarks>
/// Pre-flight runs each (<see cref="Resource"/>, <see cref="Label"/>) once, at
/// the head of the prerequisite chain, and reports it once with the items it
/// affects. A failed <see cref="CheckSeverity.Error"/> resource check marks
/// every dependent item's checks Skipped.
/// </remarks>
public sealed class ResourceCheck
{
  private readonly Func<IServiceProvider?, CancellationToken, Task<bool>> _condition;

  internal ResourceCheck(
    ServiceDependency resource,
    Func<IServiceProvider?, CancellationToken, Task<bool>> condition,
    string label,
    string? id,
    CheckSeverity severity,
    string conditionSource,
    CheckAt at = CheckAt.Auto,
    TimeSpan? ttl = null
  )
  {
    if ((CheckTimings.Explicit(at) & ~Possible) != 0)
    {
      throw new ArgumentException(
        $"Resource check \"{label}\" asks to run at {CheckTimings.Explicit(at) & ~Possible}, but a resource check "
          + "runs only at pre-flight or on demand: it probes a shared resource, "
          + "not an item's data.",
        nameof(at)
      );
    }
    At = at;
    Resource = resource ?? throw new ArgumentNullException(nameof(resource));
    _condition = condition ?? throw new ArgumentNullException(nameof(condition));
    Label = label ?? throw new ArgumentNullException(nameof(label));
    Id = id is null ? CheckIds.FromLabel(label) : CheckIds.Pinned(id);
    Severity = severity;
    ConditionSource = conditionSource ?? string.Empty;
    Ttl = CheckIds.Ttl(ttl, label);
  }

  /// <summary>The shared resource the check is about; the deduplication key with <see cref="Label"/>.</summary>
  public ServiceDependency Resource { get; }

  /// <summary>The "should" sentence the check was declared with.</summary>
  public string Label { get; }

  /// <summary>The stable id: the kebab-case label, or the pinned <c>id:</c>.</summary>
  public string Id { get; }

  /// <summary>What a failure of this check does.</summary>
  public CheckSeverity Severity { get; }

  /// <summary>
  /// The timings the check asked for; <see cref="CheckAt.Auto"/> runs it from
  /// the sample tier of pre-flight up.
  /// </summary>
  public CheckAt At { get; }

  /// <summary>The only timings a resource check can run at.</summary>
  public const CheckAt Possible = CheckTimings.PreFlight | CheckAt.OnDemand;

  /// <summary>
  /// The timings the check runs at: <see cref="CheckAt.Auto"/> derives the
  /// pre-flight sample tier, beside the explicit timings.
  /// </summary>
  public CheckAt ResolvedAt =>
    (CheckTimings.Derives(At) ? CheckAt.PreFlightSample : CheckTimings.None)
    | CheckTimings.Explicit(At);

  /// <summary>The condition's source text as written at the call site.</summary>
  public string ConditionSource { get; }

  /// <summary>
  /// What a cached outcome is keyed by: a hash of <see cref="Label"/>
  /// plus <see cref="ConditionSource"/>.
  /// </summary>
  public string DefinitionHash => CheckIds.DefinitionHash(Label, ConditionSource);

  /// <summary>
  /// How long a cached pass stands in for probing the resource again. A
  /// resource has no fingerprint, so without a ttl the check always runs.
  /// </summary>
  public TimeSpan? Ttl { get; }

  /// <summary>
  /// Run the condition. A condition that throws fails the check with the
  /// exception's message, since an unreachable resource often throws rather
  /// than answering false. With <paramref name="cache"/>, a cached pass within
  /// the check's ttl stands in for the probe, and the outcome is recorded.
  /// </summary>
  internal async Task<CheckResult> Evaluate(
    IServiceProvider? services,
    Caching.CheckCache? cache,
    CancellationToken ct
  )
  {
    // A resource has no fingerprint: a cached pass stands in for the probe
    // only within the check's ttl.
    var resource = Resource.DisplayName;
    if (cache?.CanReuseResource(resource, Id, DefinitionHash, Ttl) == true)
      return new CheckResult(Id, Label, Severity, CheckOutcome.Passed, null, ConditionSource, [])
      {
        Reused = true,
      };
    var result = await Probe(services, ct).ConfigureAwait(false);
    cache?.RecordResource(resource, Id, DefinitionHash, result.Outcome);
    return result;
  }

  private async Task<CheckResult> Probe(IServiceProvider? services, CancellationToken ct)
  {
    string? detail;
    try
    {
      detail = await _condition(services, ct).ConfigureAwait(false)
        ? null
        : "the condition does not hold";
    }
    catch (Exception ex) when (ex is not OperationCanceledException)
    {
      detail = ex.Message;
    }
    return new CheckResult(
      Id,
      Label,
      Severity,
      detail is null ? CheckOutcome.Passed : CheckOutcome.Failed,
      detail,
      ConditionSource,
      []
    );
  }
}

/// <summary>Starts building resource checks: <c>Resource.Of(dependency)</c>.</summary>
public static class Resource
{
  /// <summary>Checks on <paramref name="resource"/>.</summary>
  public static ResourceChecks Of(ServiceDependency resource) =>
    new(resource ?? throw new ArgumentNullException(nameof(resource)));
}

/// <summary>The resource a set of resource checks is about, before its handle is named.</summary>
public sealed class ResourceChecks
{
  internal ResourceChecks(ServiceDependency resource)
  {
    Resource = resource;
  }

  /// <summary>The resource.</summary>
  public ServiceDependency Resource { get; }

  /// <summary>
  /// Checks whose conditions receive <typeparamref name="THandle"/>, resolved
  /// from the host's services only when a check runs.
  /// </summary>
  public ResourceChecks<THandle> Using<THandle>()
    where THandle : notnull => new(Resource, []);
}

/// <summary>
/// Resource checks on one resource whose conditions receive
/// <typeparamref name="THandle"/>. Immutable: <see cref="Check"/> returns a new set.
/// </summary>
/// <typeparam name="THandle">The service the conditions use.</typeparam>
public sealed class ResourceChecks<THandle> : IReadOnlyList<ResourceCheck>
  where THandle : notnull
{
  private readonly ResourceCheck[] _checks;

  internal ResourceChecks(ServiceDependency resource, ResourceCheck[] checks)
  {
    Resource = resource;
    _checks = checks;
  }

  /// <summary>The resource.</summary>
  public ServiceDependency Resource { get; }

  /// <summary>
  /// This set with a check added. Resource conditions are async: they do I/O
  /// rather than inspect data that's already loaded.
  /// </summary>
  public ResourceChecks<THandle> Check(
    Func<THandle, CancellationToken, Task<bool>> condition,
    string label,
    CheckAt at = CheckAt.Auto,
    CheckSeverity severity = CheckSeverity.Error,
    string? id = null,
    TimeSpan? ttl = null,
    [CallerArgumentExpression(nameof(condition))] string conditionSource = ""
  )
  {
    ArgumentNullException.ThrowIfNull(condition);
    var check = new ResourceCheck(
      Resource,
      (services, ct) =>
        services is null
          ? throw new InvalidOperationException(
            $"No services to resolve {typeof(THandle).Name} from; resource checks run inside a Flowthru host."
          )
          : condition(services.GetRequiredService<THandle>(), ct),
      label,
      id,
      severity,
      conditionSource,
      at,
      ttl
    );
    return new ResourceChecks<THandle>(Resource, [.. _checks, check]);
  }

  /// <inheritdoc/>
  public int Count => _checks.Length;

  /// <inheritdoc/>
  public ResourceCheck this[int index] => _checks[index];

  /// <inheritdoc/>
  public IEnumerator<ResourceCheck> GetEnumerator() =>
    ((IEnumerable<ResourceCheck>)_checks).GetEnumerator();

  IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

/// <summary>
/// The outcome of every resource check on one resource, reported once with
/// the items that depend on it.
/// </summary>
/// <param name="Resource">The shared resource.</param>
/// <param name="Results">Each resource check's outcome, in contribution order.</param>
/// <param name="AffectedItems">The labels of the items bound through the resource.</param>
public sealed record ResourceReport(
  ServiceDependency Resource,
  IReadOnlyList<CheckResult> Results,
  IReadOnlyList<string> AffectedItems
);

/// <summary>
/// An item bound through shared resources. Pre-flight collects the resource
/// checks of every item in the flow, runs each (resource, label) once, and
/// counts as affected every item whose binding names the resource.
/// </summary>
internal interface IHasResourceChecks
{
  /// <summary>The item's catalog label.</summary>
  string Label { get; }

  /// <summary>
  /// The services the item's binding uses
  /// (<see cref="Catalog.IBinding{T}.ServiceDependencies"/>); the key resource
  /// checks are deduplicated on.
  /// </summary>
  IReadOnlyList<ServiceDependency> BindingDependencies { get; }

  /// <summary>The resource checks the item's binding contributed.</summary>
  IReadOnlyList<ResourceCheck> ResourceChecks { get; }
}
