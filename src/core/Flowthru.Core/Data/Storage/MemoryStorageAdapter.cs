namespace Flowthru.Data.Storage;

/// <summary>
/// Direct in-memory storage adapter. Bypasses the medium × format ×
/// container composition because in-memory data needs no byte-level
/// serialization; it simply holds the value in a field. Useful for
/// intermediate flow data, test fixtures, ephemeral results.
/// </summary>
/// <typeparam name="T">The data type stored in memory.</typeparam>
/// <remarks>
/// <para>
/// Thread-safe for concurrent <c>Load</c>/<c>Save</c>. Data persists at most
/// for the lifetime of the adapter instance, which is why a memory binding
/// isn't an <see cref="Flowthru.Data.Catalog.IPersistentMedium"/>, and why it
/// holds no state lock: recorded metadata can't be bound to memory.
/// </para>
/// <para>
/// Every <c>Load</c> hands out the same instance, so a step reading it borrows
/// the value Core holds rather than getting a copy of its own, and must not
/// dispose it. A run releases the value once every step of the run
/// that reads it has succeeded (<see cref="Flowthru.Flow.ExecutionOptions.ReleaseIntermediates"/>);
/// from then on <c>Load</c> fails saying so, until the next <c>Save</c>.
/// Release only drops the reference: whatever still references the value (a
/// lazy sequence a later step returned over it) keeps it alive.
/// </para>
/// </remarks>
public sealed class MemoryStorageAdapter<T> : IStorageAdapter<T>, ISupportsDelete
{
  private T? _data;
  private bool _hasData;

  // Why the value is gone, once a run released it; null while it's held and
  // before the first write.
  private string? _released;
  private readonly object _lock = new();

  /// <inheritdoc/>
  public StorageTraits Traits { get; } = new();

  /// <inheritdoc/>
  public FlowIO<T> Load() =>
    FlowIO.Lift(() =>
    {
      lock (_lock)
      {
        if (!_hasData)
        {
          throw new InvalidOperationException(
            _released ?? "MemoryStorageAdapter has no data — Save() must be called before Load()."
          );
        }
        return _data!;
      }
    });

  /// <inheritdoc/>
  public FlowIO<FlowUnit> Save(T data) =>
    FlowIO.Lift(() =>
    {
      lock (_lock)
      {
        _data = data;
        _hasData = true;
        _released = null;
      }
      return FlowUnit.Default;
    });

  /// <summary>
  /// Drop the value, so the garbage collector can reclaim it once nothing else
  /// references it; a no-op when nothing is held. Until the next
  /// <c>Save</c>, <c>Load</c> fails with <paramref name="why"/> and
  /// <c>Exists</c> is <c>false</c>.
  /// </summary>
  /// <param name="why">What a later read is told: which run let it go, and how to keep it.</param>
  internal void Release(string why)
  {
    lock (_lock)
    {
      if (!_hasData)
        return;
      _data = default;
      _hasData = false;
      _released = why;
    }
  }

  /// <inheritdoc/>
  public FlowIO<bool> Exists() =>
    FlowIO.Lift(() =>
    {
      lock (_lock)
      {
        return _hasData;
      }
    });

  /// <inheritdoc/>
  public FlowIO<ValidationResult> ProbeSample(int sampleSize) =>
    FlowIO.Lift(() =>
    {
      lock (_lock)
      {
        return _hasData ? ValidationResult.Success()
          : _released is { } why
            ? ValidationResult.Failure(
              catalogKey: typeof(T).Name,
              errorType: ValidationErrorType.NotFound,
              message: why,
              details: "A run releases an in-memory item it wrote once every step of the run that reads it has succeeded."
            )
          : ValidationResult.Failure(
            catalogKey: typeof(T).Name,
            errorType: ValidationErrorType.NotFound,
            message: $"In-memory adapter for '{typeof(T).Name}' has no data — Save() must be called before inspection succeeds.",
            details: "Memory adapters are not pre-populated; a fresh instance inspects as missing until written."
          );
      }
    });

  /// <inheritdoc/>
  public FlowIO<ValidationResult> ProbeAllRows() => ProbeSample(sampleSize: 0);

  /// <inheritdoc/>
  public FlowIO<ValidationResult> ProbeWriteTarget() => FlowIO.Pure(ValidationResult.Success());

  /// <inheritdoc/>
  public bool CanDelete => true;

  /// <inheritdoc/>
  public FlowIO<FlowUnit> Delete() =>
    FlowIO.Lift(() =>
    {
      lock (_lock)
      {
        _data = default;
        _hasData = false;
        _released = null;
      }
      return FlowUnit.Default;
    });
}
