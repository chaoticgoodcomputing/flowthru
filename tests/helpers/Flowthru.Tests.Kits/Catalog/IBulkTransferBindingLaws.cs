using Flowthru.Data.Catalog;
using Flowthru.Data.Storage;
using Flowthru.Prelude;

namespace Flowthru.Tests.Kits.Catalog;

/// <summary>
/// Shared laws every native bulk transfer must satisfy, for the two halves
/// together: what an <see cref="IBulkExportBinding"/> builds
/// (<see cref="ISupportsBulkExport"/>) and what an
/// <see cref="IBulkImportBinding"/> builds (<see cref="ISupportsBulkImport"/>).
/// Their identity is metadata that pairs them, an export imported into an
/// empty store loads as the exported rows, and an import or export abandoned
/// part way leaves both stores as they were.
/// </summary>
/// <remarks>
/// <para>
/// The halves are tested as a pair because their contract is only
/// observable as one: an export's bytes mean something only to an import
/// that speaks the same <see cref="ISupportsBulkExport.BulkWireFormat"/>.
/// The binding under test exports to and imports from stores of its own
/// kind, the way a promotion between two databases does.
/// </para>
/// <para>
/// The kit calls the capability factories with the context the subclass
/// resolves, and reads stores through the same binding's
/// <see cref="IBinding{T}.CreateAdapter"/>; that fits a store binding, which
/// fills both halves itself. No law reads a store while an import holds it
/// open: a store may lock what an uncommitted import touches.
/// </para>
/// </remarks>
/// <typeparam name="TRow">The transferred row type.</typeparam>
[LawsFor(typeof(IBulkExportBinding))]
[LawsFor(typeof(IBulkImportBinding))]
[LawsFor(typeof(ISupportsBulkExport))]
[LawsFor(typeof(ISupportsBulkImport))]
public abstract class IBulkTransferBindingLaws<TRow>
  where TRow : notnull
{
  /// <summary>
  /// The binding under test: an <see cref="IBinding{T}"/> that is both an
  /// <see cref="IBulkExportBinding"/> and an <see cref="IBulkImportBinding"/>,
  /// reading its whole store.
  /// </summary>
  protected abstract IBinding<IEnumerable<TRow>> CreateBinding();

  /// <summary>
  /// The same binding over only part of its store (a filtered query), whose
  /// export must decline; <c>null</c> when the binding can't be narrowed.
  /// </summary>
  protected virtual IBinding<IEnumerable<TRow>>? CreatePartialBinding() => null;

  /// <summary>
  /// A context resolved for one item over a fresh, empty store. Called for
  /// each store a law uses.
  /// </summary>
  protected abstract Task<BindingContext> CreateStoreAsync();

  /// <summary>Rows the store round-trips exactly; at least two.</summary>
  protected abstract IReadOnlyList<TRow> SampleRows { get; }

  /// <summary>Other rows the store round-trips exactly, already in a target before a law.</summary>
  protected abstract IReadOnlyList<TRow> StoredRows { get; }

  /// <summary>Unwrap a successful effect, failing the law otherwise.</summary>
  protected static async Task<TValue> Ok<TValue>(FlowIO<TValue> io)
  {
    var result = await io.Run();
    Assert.That(
      result,
      Is.InstanceOf<EffResult<TValue>.Success>(),
      () => $"Expected success, got {result}."
    );
    return ((EffResult<TValue>.Success)result).Value;
  }

  /// <summary>One store: the binding's adapter over it, and the context it resolved.</summary>
  protected sealed record Store(
    IBinding<IEnumerable<TRow>> Binding,
    BindingContext Context,
    IStorageAdapter<IEnumerable<TRow>> Adapter
  )
  {
    /// <summary>The store's exporter.</summary>
    public ISupportsBulkExport Export() => ((IBulkExportBinding)Binding).CreateBulkExport(Context);

    /// <summary>The store's importer.</summary>
    public ISupportsBulkImport Import() => ((IBulkImportBinding)Binding).CreateBulkImport(Context);
  }

  /// <summary>A fresh store, holding <paramref name="rows"/> when given.</summary>
  protected async Task<Store> NewStore(IReadOnlyList<TRow>? rows = null)
  {
    var binding = CreateBinding();
    Assert.That(binding, Is.InstanceOf<IBulkExportBinding>());
    Assert.That(binding, Is.InstanceOf<IBulkImportBinding>());
    var context = await CreateStoreAsync();
    var store = new Store(binding, context, binding.CreateAdapter(context));
    if (rows is not null)
      await Ok(store.Adapter.Save(rows));
    return store;
  }

  /// <summary>
  /// The identity is non-blank lowercase metadata, the same on every
  /// exporter and importer the binding builds, so the binding pairs with a
  /// store of its own kind.
  /// </summary>
  [Test]
  public async Task IdentityPairsTheHalvesLaw()
  {
    var store = await NewStore();
    var export = store.Export();
    var import = store.Import();

    foreach (var id in new[] { export.BulkProvider, export.BulkWireFormat })
    {
      Assert.That(id, Is.Not.Null.And.Not.Empty.And.Not.WhiteSpace);
      Assert.That(id, Is.EqualTo(id.ToLowerInvariant()), "Identities are canonical lowercase.");
    }
    Assert.That(import.BulkProvider, Is.EqualTo(export.BulkProvider));
    Assert.That(import.BulkWireFormat, Is.EqualTo(export.BulkWireFormat));
    Assert.That(store.Export().BulkProvider, Is.EqualTo(export.BulkProvider));
  }

  /// <summary>
  /// An exporter over its whole store exports; one over part of it declines,
  /// since its export would carry rows its item doesn't show.
  /// </summary>
  [Test]
  public async Task OnlyAWholeStoreExportsLaw()
  {
    var store = await NewStore();
    Assert.That(store.Export().SupportsBulkExport, Is.True);

    var partial = CreatePartialBinding();
    if (partial is null)
      Assert.Pass("The binding can't be narrowed to part of its store.");
    var context = await CreateStoreAsync();
    Assert.That(
      ((IBulkExportBinding)partial).CreateBulkExport(context).SupportsBulkExport,
      Is.False
    );
  }

  /// <summary>An export imported into an empty store loads as the exported rows.</summary>
  [Test]
  public async Task AnExportImportsAsTheSameRowsLaw()
  {
    var source = await NewStore(SampleRows);
    var target = await NewStore();

    await using (var export = await Ok(source.Export().OpenBulkExport()))
    await using (var import = await Ok(target.Import().OpenBulkImport()))
    {
      await export.CopyToAsync(import);
      await import.CompleteAsync(CancellationToken.None);
    }

    Assert.That(await Ok(target.Adapter.Load()), Is.EquivalentTo(SampleRows));
    Assert.That(await Ok(source.Adapter.Load()), Is.EquivalentTo(SampleRows));
  }

  /// <summary>
  /// An import disposed before <see cref="BulkImportChannel.CompleteAsync"/>
  /// aborts: the target holds what it held.
  /// </summary>
  [Test]
  public async Task AnImportNotCompletedLeavesTheTargetLaw()
  {
    var source = await NewStore(SampleRows);
    var target = await NewStore(StoredRows);

    await using (var export = await Ok(source.Export().OpenBulkExport()))
    await using (var import = await Ok(target.Import().OpenBulkImport()))
      await export.CopyToAsync(import);

    Assert.That(await Ok(target.Adapter.Load()), Is.EquivalentTo(StoredRows));
  }

  /// <summary>
  /// An export disposed before its end cancels the provider's operation and
  /// leaves the source readable.
  /// </summary>
  [Test]
  public async Task AnExportStoppedEarlyLeavesTheSourceLaw()
  {
    var source = await NewStore(SampleRows);

    await using (var export = await Ok(source.Export().OpenBulkExport()))
    {
      var first = new byte[1];
      Assert.That(await export.ReadAsync(first), Is.EqualTo(1), "A non-empty export has bytes.");
    }

    Assert.That(await Ok(source.Adapter.Load()), Is.EquivalentTo(SampleRows));
  }
}
