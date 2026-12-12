using System.Linq.Expressions;
using Flowthru.Prelude;
using Flowthru.Validation.Runtime;

namespace Flowthru.Data.Storage.EFCore.Npgsql.Internal;

/// <summary>
/// A PostgreSQL table adapter (<c>NpgsqlTable()</c>) that also has a
/// fingerprint (<c>.WithFingerprintColumn(…)</c>), so the item takes part in
/// the cache plan. Every capability is the wrapped adapter's.
/// </summary>
/// <typeparam name="T">The entity type.</typeparam>
internal sealed class FingerprintingNpgsqlCopyStorageAdapter<T>
  : IStorageAdapter<IEnumerable<T>>,
    ISupportsFingerprint,
    IHasEfficientCount,
    IHasServiceDependencies,
    ISupportsBulkExport,
    ISupportsBulkImport,
    ISupportsStagedBulkImport<IEnumerable<T>>,
    ISupportsStreamingView<T>,
    ISupportsStreamingSink<T>,
    ISupportsStagedWrite<IEnumerable<T>>,
    ISupportsProvisioning
  where T : class
{
  private readonly NpgsqlCopyStorageAdapter<T> _inner;
  private readonly string _columnName;

  public FingerprintingNpgsqlCopyStorageAdapter(
    NpgsqlCopyStorageAdapter<T> inner,
    LambdaExpression columnSelector
  )
  {
    _inner = inner ?? throw new ArgumentNullException(nameof(inner));
    _columnName = EFCoreFingerprint.ColumnOf(columnSelector);
  }

  public FlowIO<string> Fingerprint() => _inner.ComputeFingerprint(_columnName);

  public StorageTraits Traits => _inner.Traits;

  public IReadOnlyList<ServiceDependency> ServiceDependencies => _inner.ServiceDependencies;

  public FlowIO<IEnumerable<T>> Load() => _inner.Load();

  public FlowIO<FlowUnit> Save(IEnumerable<T> data) => _inner.Save(data);

  public bool CanStage => _inner.CanStage;

  public FlowIO<IStagedWrite<IEnumerable<T>>> Stage(IEnumerable<T> data) => _inner.Stage(data);

  public FlowIO<bool> Exists() => _inner.Exists();

  public FlowIO<ValidationResult> ProbeSample(int sampleSize) => _inner.ProbeSample(sampleSize);

  public FlowIO<ValidationResult> ProbeAllRows() => _inner.ProbeAllRows();

  public FlowIO<ValidationResult> ProbeWriteTarget() => _inner.ProbeWriteTarget();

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

  FlowIO<int> IHasEfficientCount.GetCountAsync() => ((IHasEfficientCount)_inner).GetCountAsync();

  public string BulkProvider => _inner.BulkProvider;

  public string BulkWireFormat => _inner.BulkWireFormat;

  public bool SupportsBulkExport => _inner.SupportsBulkExport;

  public FlowIO<Stream> OpenBulkExport() => _inner.OpenBulkExport();

  public FlowIO<BulkImportChannel> OpenBulkImport() => _inner.OpenBulkImport();

  public FlowIO<StagedBulkImportChannel<IEnumerable<T>>> OpenStagedBulkImport() =>
    _inner.OpenStagedBulkImport();

  public FlowSource<T> OpenStreamingSource() => _inner.OpenStreamingSource();

  public IFlowSink<T> OpenStreamingSink() => _inner.OpenStreamingSink();
}
