using Flowthru.Data.Catalog;
using Flowthru.Data.Storage;
using Flowthru.Prelude;
using Flowthru.Validation.Runtime;

namespace Flowthru.Tests.Kits.Storage;

/// <summary>
/// <strong>Test only.</strong> A medium that keeps its bytes in memory but
/// claims to persist (<see cref="IPersistentMedium"/>) and holds a state lock
/// (<see cref="ISupportsStateLock"/>), for a test whose host needs recorded
/// metadata and leaves nothing on disk:
/// <c>b.UseRecordedMetadataStorage(m =&gt; m.Json().InPersistentMemory())</c>.
/// </summary>
/// <remarks>
/// <para>
/// The claim is false: what it holds is gone with the medium, so invalid
/// marks and ownership records don't outlive the test. That's why nothing
/// like it ships. Recorded metadata in a real host must persist, and memory
/// can't be bound to it.
/// </para>
/// <para>
/// Every live medium built from one description shares its bytes and its
/// lock record, the way two openings of one file do. A copy made by
/// <see cref="WithValues"/> shares them too.
/// </para>
/// </remarks>
public sealed record PersistentMemoryMedium
  : Medium<PersistentMemoryMedium>,
    IWritableMedium,
    IPersistentMedium
{
  private readonly PersistentMemoryStore _store = new();

  /// <inheritdoc/>
  protected override PersistentMemoryMedium Self => this;

  /// <inheritdoc/>
  public override string Location => _store.Location;

  /// <inheritdoc/>
  public override IReadOnlyDictionary<string, string> Values { get; } =
    new Dictionary<string, string>();

  public override IReadOnlyList<string> AcceptedKeys => [];

  /// <inheritdoc/>
  /// <remarks>Nothing to configure: the same memory.</remarks>
  public override PersistentMemoryMedium WithValues(IReadOnlyDictionary<string, string> values) =>
    this;

  /// <inheritdoc/>
  public override IStorageMedium CreateMedium(BindingContext context) => _store;

  /// <summary>The live medium every binding over this description reads and writes.</summary>
  public PersistentMemoryStore Store => _store;
}

/// <summary>
/// <strong>Test only.</strong> The live medium behind a
/// <see cref="PersistentMemoryMedium"/>: bytes and a lock record in memory.
/// </summary>
public sealed class PersistentMemoryStore : IStorageMedium, ISupportsStateLock
{
  private readonly object _gate = new();
  private byte[]? _bytes;
  private StateLockRecord? _lock;

  /// <summary>Where messages say the bytes are; unique to this store.</summary>
  public string Location { get; } = $"memory://test/{Guid.NewGuid():N}";

  /// <inheritdoc/>
  public StorageTraits Traits { get; } = new();

  /// <inheritdoc/>
  public IReadOnlyList<ServiceDependency> ServiceDependencies => [];

  /// <inheritdoc/>
  public FlowIO<Stream> ReadStream() =>
    FlowIO.Lift<Stream>(() =>
    {
      lock (_gate)
      {
        return _bytes is { } bytes
          ? new MemoryStream(bytes, writable: false)
          : throw new FileNotFoundException($"Nothing is stored at {Location}.");
      }
    });

  /// <inheritdoc/>
  public FlowIO<FlowUnit> WriteStream(Stream stream) =>
    FlowIO.LiftAsync(async ct =>
    {
      using var buffer = new MemoryStream();
      await stream.CopyToAsync(buffer, ct).ConfigureAwait(false);
      lock (_gate)
      {
        _bytes = buffer.ToArray();
      }
      return FlowUnit.Default;
    });

  /// <inheritdoc/>
  public FlowIO<bool> Exists() =>
    FlowIO.Lift(() =>
    {
      lock (_gate)
      {
        return _bytes is not null;
      }
    });

  /// <inheritdoc/>
  public FlowIO<ValidationResult> ProbeWriteTarget() => FlowIO.Pure(ValidationResult.Success());

  /// <inheritdoc/>
  public string LockLocation => Location + ".lock";

  /// <inheritdoc/>
  public FlowIO<StateLockRecord?> ReadLock() =>
    FlowIO.Lift(() =>
    {
      lock (_gate)
      {
        return _lock;
      }
    });

  /// <inheritdoc/>
  public FlowIO<bool> WriteLock(string content, string? expectedVersion) =>
    FlowIO.Lift(() =>
    {
      ArgumentNullException.ThrowIfNull(content);
      lock (_gate)
      {
        if (_lock?.Version != expectedVersion)
          return false;
        _lock = new StateLockRecord(content, Guid.NewGuid().ToString("N"));
        return true;
      }
    });
}

/// <summary>
/// <strong>Test only.</strong> The <see cref="PersistentMemoryMedium"/> entry
/// point on every file format.
/// </summary>
public static class PersistentMemoryExtensions
{
  /// <summary>
  /// Keep the value in memory that claims to persist:
  /// <c>m.Json().InPersistentMemory()</c>. Each call is a fresh, empty store.
  /// </summary>
  public static FileBinding<T, TFormat, PersistentMemoryMedium> InPersistentMemory<T, TFormat>(
    this FileFormat<T, TFormat> format
  )
    where T : notnull
    where TFormat : FileFormat<T, TFormat>
  {
    ArgumentNullException.ThrowIfNull(format);
    return format.On(new PersistentMemoryMedium());
  }
}
