using Flowthru.Data.Catalog;
using Flowthru.Data.Storage;
using Flowthru.Prelude;
using Flowthru.State;
using Flowthru.Tests.Kits.Catalog;
using Flowthru.Tests.Kits.Storage;
using Flowthru.Validation.Runtime;

namespace Flowthru.Core.Tests.State;

/// <summary>
/// A persistent medium description over a given live store, so a test can
/// declare recorded metadata <c>.Persistent()</c> over a store that lacks a
/// state lock, refuses itself, or provisions.
/// </summary>
internal sealed record FakeStateMedium(IStorageMedium Live)
  : Medium<FakeStateMedium>,
    IWritableMedium,
    IPersistentMedium
{
  protected override FakeStateMedium Self => this;

  public override string Location => "fake://state";

  public override IReadOnlyDictionary<string, string> Values { get; } =
    new Dictionary<string, string>();

  public override IReadOnlyList<string> AcceptedKeys => [];

  public override FakeStateMedium WithValues(IReadOnlyDictionary<string, string> values) => this;

  public override IStorageMedium CreateMedium(BindingContext context) => Live;
}

/// <summary>Recorded metadata over a <see cref="FakeStateMedium"/>.</summary>
internal static class FakeStateStores
{
  /// <summary>A <c>.Persistent()</c> recorded-metadata item over <paramref name="live"/>.</summary>
  public static IItem<RecordedMetadata> Document(
    IStorageMedium live,
    string label = "flowthru.metadata"
  ) =>
    TestItems.Bind(
      Item.Of<RecordedMetadata>(label)
        .Persistent()
        .Bind(b => b.Json().On(new FakeStateMedium(live)))
    );
}

/// <summary>Bytes in memory and no lock record.</summary>
internal sealed class UnlockableStore : IStorageMedium
{
  private readonly PersistentMemoryStore _bytes = new();

  public StorageTraits Traits => _bytes.Traits;

  public IReadOnlyList<ServiceDependency> ServiceDependencies => [];

  public FlowIO<Stream> ReadStream() => _bytes.ReadStream();

  public FlowIO<FlowUnit> WriteStream(Stream stream) => _bytes.WriteStream(stream);

  public FlowIO<bool> Exists() => _bytes.Exists();

  public FlowIO<ValidationResult> ProbeWriteTarget() => _bytes.ProbeWriteTarget();
}

/// <summary>A lockable store that says it can't keep state here.</summary>
internal sealed class RefusingStore(params string[] problems)
  : IStorageMedium,
    ISupportsStateLock,
    ISupportsStateStoreCheck
{
  private readonly PersistentMemoryStore _inner = new();

  public int Reads { get; private set; }

  public IReadOnlyList<string> CheckStateStore() => problems;

  public StorageTraits Traits => _inner.Traits;

  public IReadOnlyList<ServiceDependency> ServiceDependencies => [];

  public FlowIO<Stream> ReadStream()
  {
    Reads++;
    return _inner.ReadStream();
  }

  public FlowIO<FlowUnit> WriteStream(Stream stream) => _inner.WriteStream(stream);

  public FlowIO<bool> Exists() => _inner.Exists();

  public FlowIO<ValidationResult> ProbeWriteTarget() => _inner.ProbeWriteTarget();

  public string LockLocation => _inner.LockLocation;

  public FlowIO<StateLockRecord?> ReadLock() => _inner.ReadLock();

  public FlowIO<bool> WriteLock(string content, string? expectedVersion) =>
    _inner.WriteLock(content, expectedVersion);
}

/// <summary>
/// A lockable store that provisions a namespace and its table on first use:
/// the first <see cref="Provision"/> creates them, later ones find them. It
/// counts the lock writes made before it was provisioned.
/// </summary>
internal sealed class ProvisioningStore(string ns = "state_schema")
  : IStorageMedium,
    ISupportsStateLock,
    ISupportsProvisioning
{
  private readonly PersistentMemoryStore _inner = new();

  public bool Provisioned { get; private set; }

  public bool Dropped { get; private set; }

  public int LockWritesBeforeProvisioning { get; private set; }

  public string ObjectId { get; } = "oid-" + Guid.NewGuid().ToString("N")[..8];

  public string TableObjectId { get; } = "oid-" + Guid.NewGuid().ToString("N")[..8];

  public bool TableDropped { get; private set; }

  public StorageNamespace? Namespace { get; } = new($"fake:{ns}", ns);

  public StorageTable? Table { get; } =
    new($"fake:{ns}|state", $"table \"{ns}\".\"state\"", ns, "state");

  public FlowIO<ProvisionResult> Provision() =>
    FlowIO.Lift(() =>
    {
      if (Provisioned)
        return ProvisionResult.NothingCreated;
      Provisioned = true;
      Dropped = false;
      TableDropped = false;
      return ProvisionResult
        .CreatedNamespace(ObjectId)
        .WithTables([new ProvisionedTable(Table!, TableObjectId)]);
    });

  public FlowIO<IReadOnlyList<StorageObject>> ListNamespace() =>
    FlowIO.Lift<IReadOnlyList<StorageObject>>(
      () => Provisioned && !TableDropped ? [new StorageObject(Table!.Key, Table.Display)] : []
    );

  public FlowIO<string?> IdentifyTable(StorageTable table) =>
    FlowIO.Lift(() => Provisioned && !TableDropped ? TableObjectId : (string?)null);

  public FlowIO<FlowUnit> DropTable(StorageTable table, string expectedObjectId) =>
    FlowIO.Lift(() =>
    {
      if (expectedObjectId != TableObjectId || TableDropped)
        throw new InvalidOperationException("not the table Flowthru created");
      TableDropped = true;
      return FlowUnit.Default;
    });

  public FlowIO<string?> IdentifyNamespace() =>
    FlowIO.Lift(() => Provisioned ? ObjectId : (string?)null);

  public FlowIO<FlowUnit> DropNamespace(string expectedObjectId) =>
    FlowIO.Lift(() =>
    {
      if (expectedObjectId == ObjectId)
      {
        Provisioned = false;
        Dropped = true;
      }
      return FlowUnit.Default;
    });

  public StorageTraits Traits => _inner.Traits;

  public IReadOnlyList<ServiceDependency> ServiceDependencies => [];

  public FlowIO<Stream> ReadStream() => _inner.ReadStream();

  public FlowIO<FlowUnit> WriteStream(Stream stream) => _inner.WriteStream(stream);

  public FlowIO<bool> Exists() => _inner.Exists();

  public FlowIO<ValidationResult> ProbeWriteTarget() => _inner.ProbeWriteTarget();

  public string LockLocation => _inner.LockLocation;

  public FlowIO<StateLockRecord?> ReadLock() => _inner.ReadLock();

  public FlowIO<bool> WriteLock(string content, string? expectedVersion)
  {
    if (!Provisioned)
      LockWritesBeforeProvisioning++;
    return _inner.WriteLock(content, expectedVersion);
  }
}

/// <summary>
/// A lock record on a store that ignores the precondition of a conditional
/// write (as some S3-compatible stores ignore <c>If-Match</c>): every write
/// lands, whatever version it expected.
/// </summary>
internal sealed class IgnoringConditionsStore(bool ignoresCreate = true, bool ignoresReplace = true)
  : IStorageMedium,
    ISupportsStateLock
{
  private readonly PersistentMemoryStore _inner = new();
  private readonly object _gate = new();
  private StateLockRecord? _lock;

  public int LockWrites { get; private set; }

  public StorageTraits Traits => _inner.Traits;

  public IReadOnlyList<ServiceDependency> ServiceDependencies => [];

  public FlowIO<Stream> ReadStream() => _inner.ReadStream();

  public FlowIO<FlowUnit> WriteStream(Stream stream) => _inner.WriteStream(stream);

  public FlowIO<bool> Exists() => _inner.Exists();

  public FlowIO<ValidationResult> ProbeWriteTarget() => _inner.ProbeWriteTarget();

  public string LockLocation => _inner.LockLocation;

  public StateLockRecord? Record
  {
    get
    {
      lock (_gate)
        return _lock;
    }
  }

  public FlowIO<StateLockRecord?> ReadLock() =>
    FlowIO.Lift(() =>
    {
      lock (_gate)
        return _lock;
    });

  public FlowIO<bool> WriteLock(string content, string? expectedVersion) =>
    FlowIO.Lift(() =>
    {
      lock (_gate)
      {
        LockWrites++;
        var honored = expectedVersion is null
          ? ignoresCreate || _lock is null
          : ignoresReplace || _lock?.Version == expectedVersion;
        if (!honored)
          return false;
        _lock = new StateLockRecord(content, Guid.NewGuid().ToString("N"));
        return true;
      }
    });
}

/// <summary>A lockable store that counts the lock writes it took and refused.</summary>
internal sealed class CountingLockStore : IStorageMedium, ISupportsStateLock
{
  private readonly PersistentMemoryStore _inner = new();

  public int LockWrites { get; private set; }

  public int RefusedWrites { get; private set; }

  public StateLockRecord? Record =>
    ((EffResult<StateLockRecord?>.Success)_inner.ReadLock().Run().GetAwaiter().GetResult()).Value;

  public StorageTraits Traits => _inner.Traits;

  public IReadOnlyList<ServiceDependency> ServiceDependencies => [];

  public FlowIO<Stream> ReadStream() => _inner.ReadStream();

  public FlowIO<FlowUnit> WriteStream(Stream stream) => _inner.WriteStream(stream);

  public FlowIO<bool> Exists() => _inner.Exists();

  public FlowIO<ValidationResult> ProbeWriteTarget() => _inner.ProbeWriteTarget();

  public string LockLocation => _inner.LockLocation;

  public FlowIO<StateLockRecord?> ReadLock() => _inner.ReadLock();

  public FlowIO<bool> WriteLock(string content, string? expectedVersion) =>
    _inner
      .WriteLock(content, expectedVersion)
      .Map(written =>
      {
        if (written)
          LockWrites++;
        else
          RefusedWrites++;
        return written;
      });
}

/// <summary>
/// A lockable store another writer always beats to its lock record: every
/// conditional write is refused, and the first refusal cancels
/// <paramref name="cancel"/>, as a Ctrl-C mid-acquire would.
/// </summary>
internal sealed class ContendedLockStore(CancellationTokenSource cancel)
  : IStorageMedium,
    ISupportsStateLock
{
  private readonly PersistentMemoryStore _inner = new();

  public StorageTraits Traits => _inner.Traits;

  public IReadOnlyList<ServiceDependency> ServiceDependencies => [];

  public FlowIO<Stream> ReadStream() => _inner.ReadStream();

  public FlowIO<FlowUnit> WriteStream(Stream stream) => _inner.WriteStream(stream);

  public FlowIO<bool> Exists() => _inner.Exists();

  public FlowIO<ValidationResult> ProbeWriteTarget() => _inner.ProbeWriteTarget();

  public string LockLocation => _inner.LockLocation;

  public FlowIO<StateLockRecord?> ReadLock() => _inner.ReadLock();

  public FlowIO<bool> WriteLock(string content, string? expectedVersion) =>
    FlowIO.Lift(() =>
    {
      cancel.Cancel();
      return false;
    });
}
