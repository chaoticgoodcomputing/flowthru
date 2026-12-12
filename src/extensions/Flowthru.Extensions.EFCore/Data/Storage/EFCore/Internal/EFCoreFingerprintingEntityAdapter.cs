using System.Linq.Expressions;
using Flowthru.Prelude;
using Flowthru.Validation.Runtime;

namespace Flowthru.Data.Storage.EFCore.Internal;

/// <summary>
/// An EF Core entity adapter (<c>EFCoreEntity()</c>) that also has a
/// fingerprint (<c>.WithFingerprintColumn(…)</c>), so the item takes part in
/// the cache plan. Everything else is the wrapped adapter's.
/// </summary>
/// <typeparam name="T">The entity type.</typeparam>
internal sealed class EFCoreFingerprintingEntityAdapter<T>
  : IStorageAdapter<T>,
    ISupportsFingerprint,
    IHasServiceDependencies,
    ISupportsStagedWrite<T>,
    ISupportsProvisioning,
    IHasSingleWriterStore
  where T : class
{
  private readonly EFCoreSingleStorageAdapter<T> _inner;
  private readonly string _columnName;

  public EFCoreFingerprintingEntityAdapter(
    EFCoreSingleStorageAdapter<T> inner,
    LambdaExpression columnSelector
  )
  {
    _inner = inner ?? throw new ArgumentNullException(nameof(inner));
    _columnName = EFCoreFingerprint.ColumnOf(columnSelector);
  }

  public StorageTraits Traits => _inner.Traits;

  public string? SingleWriterStore => _inner.SingleWriterStore;

  public IReadOnlyList<ServiceDependency> ServiceDependencies => _inner.ServiceDependencies;

  public FlowIO<T> Load() => _inner.Load();

  public FlowIO<FlowUnit> Save(T data) => _inner.Save(data);

  public bool CanStage => _inner.CanStage;

  public FlowIO<IStagedWrite<T>> Stage(T data) => _inner.Stage(data);

  public StorageNamespace? Namespace => _inner.Namespace;

  public FlowIO<ProvisionResult> Provision() => _inner.Provision();

  public FlowIO<string?> IdentifyNamespace() => _inner.IdentifyNamespace();

  public FlowIO<FlowUnit> DropNamespace(string expectedObjectId) =>
    _inner.DropNamespace(expectedObjectId);

  /// <inheritdoc/>
  public StorageTable? Table => _inner.Table;

  /// <inheritdoc/>
  public FlowIO<IReadOnlyList<StorageObject>> ListNamespace() => _inner.ListNamespace();

  /// <inheritdoc/>
  public FlowIO<string?> IdentifyTable(StorageTable table) => _inner.IdentifyTable(table);

  /// <inheritdoc/>
  public FlowIO<FlowUnit> DropTable(StorageTable table, string expectedObjectId) =>
    _inner.DropTable(table, expectedObjectId);

  public FlowIO<bool> Exists() => _inner.Exists();

  public FlowIO<ValidationResult> ProbeSample(int sampleSize) => _inner.ProbeSample(sampleSize);

  public FlowIO<ValidationResult> ProbeAllRows() => _inner.ProbeAllRows();

  public FlowIO<ValidationResult> ProbeWriteTarget() => _inner.ProbeWriteTarget();

  public FlowIO<string> Fingerprint() => _inner.ComputeFingerprint(_columnName);
}
