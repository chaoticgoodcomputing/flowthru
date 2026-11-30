using Flowthru.Prelude;
using Flowthru.Validation.Runtime;

namespace Flowthru.Data.Storage.Gql;

/// <summary>
/// Wraps a GQL storage adapter to declare its endpoint as a scheduler
/// conflict resource ([ADR-0006](/src/core/docs/adr/0006-concurrency-conflict-relation-and-resource-profiles.md), #104). Every operation delegates to the
/// inner adapter unchanged; the only addition is
/// <see cref="IHasServiceDependencies"/>, which surfaces the opt-in
/// endpoint concurrency cap so the scheduler throttles concurrent calls.
/// </summary>
/// <remarks>
/// Constructed via a GQL binding's <c>.WithConcurrency(...)</c> or the
/// legacy <c>IItem&lt;T&gt;.WithGqlConcurrency(...)</c>, as a decorator over
/// the item's adapter. Forwards
/// <see cref="IHasStorageKind"/> so the wrapped item keeps its
/// <c>"gql"</c> metadata shape.
/// </remarks>
internal sealed class ThrottledGqlAdapter<T> : IStorageAdapter<T>, IHasStorageKind, IHasServiceDependencies
{
  private readonly IStorageAdapter<T> _inner;
  private readonly IReadOnlyList<ServiceDependency> _serviceDependencies;

  internal ThrottledGqlAdapter(IStorageAdapter<T> inner, ServiceDependency endpointDependency)
  {
    _inner = inner ?? throw new ArgumentNullException(nameof(inner));
    _serviceDependencies = new[] { endpointDependency };
  }

  /// <inheritdoc/>
  public StorageTraits Traits => _inner.Traits;

  /// <inheritdoc/>
  public IReadOnlyList<ServiceDependency> ServiceDependencies => _serviceDependencies;

  /// <inheritdoc/>
  public string StorageKind => _inner is IHasStorageKind kinded ? kinded.StorageKind : "gql";

  /// <inheritdoc/>
  public FlowIO<T> Load() => _inner.Load();

  /// <inheritdoc/>
  public FlowIO<FlowUnit> Save(T data) => _inner.Save(data);

  /// <inheritdoc/>
  public FlowIO<bool> Exists() => _inner.Exists();

  /// <inheritdoc/>
  public FlowIO<ValidationResult> ProbeSample(int sampleSize) => _inner.ProbeSample(sampleSize);

  /// <inheritdoc/>
  public FlowIO<ValidationResult> ProbeAllRows() => _inner.ProbeAllRows();

  /// <inheritdoc/>
  public FlowIO<ValidationResult> ProbeWriteTarget() => _inner.ProbeWriteTarget();
}
