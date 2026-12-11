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
/// Thread-safe for concurrent <c>Load</c>/<c>Save</c>. Data persists only
/// for the lifetime of the adapter instance, which is why a memory binding
/// isn't an <see cref="Flowthru.Data.Catalog.IPersistentMedium"/>.
/// </para>
/// </remarks>
public sealed class MemoryStorageAdapter<T>
  : IStorageAdapter<T>,
    ISupportsDelete,
    ISupportsStateLock
{
  private T? _data;
  private bool _hasData;
  private readonly object _lock = new();
  private readonly string _lockLocation = $"memory:{Guid.NewGuid():N}";
  private StateLockRecord? _lockRecord;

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
            "MemoryStorageAdapter has no data — Save() must be called before Load()."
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
      }
      return FlowUnit.Default;
    });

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
        return _hasData
          ? ValidationResult.Success()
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
      }
      return FlowUnit.Default;
    });

  /// <inheritdoc/>
  /// <remarks>This adapter's own: two adapters never share a lock record.</remarks>
  public string LockLocation => _lockLocation;

  /// <inheritdoc/>
  public FlowIO<StateLockRecord?> ReadLock() =>
    FlowIO.Lift(() =>
    {
      lock (_lock)
      {
        return _lockRecord;
      }
    });

  /// <inheritdoc/>
  public FlowIO<bool> WriteLock(string content, string? expectedVersion) =>
    FlowIO.Lift(() =>
    {
      ArgumentNullException.ThrowIfNull(content);
      lock (_lock)
      {
        if (_lockRecord?.Version != expectedVersion)
          return false;
        _lockRecord = new StateLockRecord(content, Guid.NewGuid().ToString("N"));
        return true;
      }
    });
}
