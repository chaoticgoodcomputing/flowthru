using System.Linq.Expressions;
using Flowthru.Prelude;
using Flowthru.Validation.Runtime;

namespace Flowthru.Data.Storage.EFCore;

/// <summary>
/// An EF Core table or query adapter that also has a fingerprint, so the item
/// takes part in Flowthru's cache plan: <c>SELECT COUNT(*), MAX(&lt;column&gt;)</c>
/// over the item's view, digested (<see cref="EFCoreFingerprint"/>).
/// </summary>
/// <remarks>
/// <para>
/// A catalog item gets one by declaring <c>EFCoreTable()</c> or
/// <c>EFCoreQuery()</c> with <c>.WithFingerprintColumn(…)</c>; it is also
/// built by
/// <see cref="EFCoreStorageAdapter{T}.WithFingerprintColumn(Expression{Func{T, DateTime}})"/>.
/// Catalog authors don't name this type directly. An EF Core adapter without
/// a fingerprint column doesn't implement <see cref="ISupportsFingerprint"/>,
/// which the cache plan reads as "this item is uncacheable."
/// </para>
/// <para>
/// Every other operation is forwarded to the wrapped adapter
/// (<see cref="Inner"/>), which implements the same capabilities.
/// </para>
/// </remarks>
/// <typeparam name="T">Entity type — must match the wrapped adapter's element type.</typeparam>
public sealed class EFCoreFingerprintingStorageAdapter<T>
  : IStorageAdapter<IEnumerable<T>>,
    IHasEfficientCount,
    ISupportsFingerprint,
    IHasServiceDependencies,
    ISupportsStagedWrite<IEnumerable<T>>,
    ISupportsProvisioning,
    IHasSingleWriterStore
  where T : class
{
  private readonly IStorageAdapter<IEnumerable<T>> _inner;
  private readonly Func<string, FlowIO<string>> _fingerprint;
  private readonly string _columnName;

  internal EFCoreFingerprintingStorageAdapter(
    IStorageAdapter<IEnumerable<T>> inner,
    Func<string, FlowIO<string>> fingerprint,
    LambdaExpression columnSelector
  )
  {
    _inner = inner ?? throw new ArgumentNullException(nameof(inner));
    if (
      inner
      is not (
        IHasEfficientCount
        and IHasServiceDependencies
        and ISupportsStagedWrite<IEnumerable<T>>
        and ISupportsProvisioning
        and IHasSingleWriterStore
      )
    )
      throw new ArgumentException(
        $"{inner.GetType().Name} isn't an EF Core table or query adapter.",
        nameof(inner)
      );
    _fingerprint = fingerprint ?? throw new ArgumentNullException(nameof(fingerprint));
    _columnName = EFCoreFingerprint.ColumnOf(columnSelector);
  }

  /// <summary>
  /// The wrapped table (<see cref="EFCoreStorageAdapter{T}"/>) or query
  /// (<see cref="EFCoreQueryStorageAdapter{T}"/>) adapter.
  /// </summary>
  public IStorageAdapter<IEnumerable<T>> Inner => _inner;

  /// <summary>The reflected fingerprint column name.</summary>
  public string FingerprintColumnName => _columnName;

  /// <inheritdoc/>
  public StorageTraits Traits => _inner.Traits;

  /// <inheritdoc/>
  public string? SingleWriterStore => ((IHasSingleWriterStore)_inner).SingleWriterStore;

  /// <inheritdoc/>
  public IReadOnlyList<ServiceDependency> ServiceDependencies =>
    ((IHasServiceDependencies)_inner).ServiceDependencies;

  /// <inheritdoc/>
  public FlowIO<IEnumerable<T>> Load() => _inner.Load();

  /// <inheritdoc/>
  public FlowIO<FlowUnit> Save(IEnumerable<T> data) => _inner.Save(data);

  /// <inheritdoc/>
  public bool CanStage => Staged.CanStage;

  /// <inheritdoc/>
  public FlowIO<IStagedWrite<IEnumerable<T>>> Stage(IEnumerable<T> data) => Staged.Stage(data);

  /// <inheritdoc/>
  public StorageNamespace? Namespace => Provisioned.Namespace;

  /// <inheritdoc/>
  public FlowIO<ProvisionResult> Provision() => Provisioned.Provision();

  /// <inheritdoc/>
  public FlowIO<string?> IdentifyNamespace() => Provisioned.IdentifyNamespace();

  /// <inheritdoc/>
  public FlowIO<FlowUnit> DropNamespace(string expectedObjectId) =>
    Provisioned.DropNamespace(expectedObjectId);

  /// <inheritdoc/>
  public StorageTable? Table => Provisioned.Table;

  /// <inheritdoc/>
  public FlowIO<IReadOnlyList<StorageObject>> ListNamespace() => Provisioned.ListNamespace();

  /// <inheritdoc/>
  public FlowIO<string?> IdentifyTable(StorageTable table) => Provisioned.IdentifyTable(table);

  /// <inheritdoc/>
  public FlowIO<FlowUnit> DropTable(StorageTable table, string expectedObjectId) =>
    Provisioned.DropTable(table, expectedObjectId);

  /// <inheritdoc/>
  public FlowIO<bool> Exists() => _inner.Exists();

  /// <inheritdoc/>
  public FlowIO<ValidationResult> ProbeSample(int sampleSize) => _inner.ProbeSample(sampleSize);

  /// <inheritdoc/>
  public FlowIO<ValidationResult> ProbeAllRows() => _inner.ProbeAllRows();

  /// <inheritdoc/>
  public FlowIO<ValidationResult> ProbeWriteTarget() => _inner.ProbeWriteTarget();

  /// <inheritdoc/>
  FlowIO<int> IHasEfficientCount.GetCountAsync() => ((IHasEfficientCount)_inner).GetCountAsync();

  /// <inheritdoc/>
  /// <remarks>
  /// A server-side <c>COUNT(*)</c> and <c>MAX(&lt;column&gt;)</c> over the
  /// wrapped adapter's view, SHA-256-digested (<see cref="EFCoreFingerprint"/>).
  /// No row is loaded.
  /// </remarks>
  public FlowIO<string> Fingerprint() => _fingerprint(_columnName);

  private ISupportsStagedWrite<IEnumerable<T>> Staged =>
    (ISupportsStagedWrite<IEnumerable<T>>)_inner;

  private ISupportsProvisioning Provisioned => (ISupportsProvisioning)_inner;
}
