using Flowthru.Data.Catalog;
using Flowthru.Data.Storage;

namespace Flowthru.Tests.Kits.Catalog;

/// <summary>
/// <see cref="IBulkTransferBindingLaws{TRow}"/>, plus the laws of a staged
/// import: what an <see cref="IStagedBulkImportBinding{T}"/> builds
/// (<see cref="ISupportsStagedBulkImport{T}"/>) finishes an import into a
/// stage that reads back as the imported rows, is stored once published and
/// leaves the target as it was once discarded or abandoned.
/// </summary>
/// <remarks>
/// No law reads the target while a stage holds it: a store may lock what an
/// unpublished import touches. The stage itself is read through
/// <see cref="IStagedWrite{T}.Load"/>. The stage is the staged import's
/// <see cref="IStagedWrite{T}"/>, so these are its laws too.
/// </remarks>
/// <typeparam name="TRow">The transferred row type.</typeparam>
[LawsFor(typeof(IStagedBulkImportBinding<>))]
[LawsFor(typeof(ISupportsStagedBulkImport<>))]
[LawsFor(typeof(IStagedWrite<>))]
public abstract class IStagedBulkImportBindingLaws<TRow> : IBulkTransferBindingLaws<TRow>
  where TRow : notnull
{
  private static ISupportsStagedBulkImport<IEnumerable<TRow>> StagedImport(Store store)
  {
    Assert.That(store.Binding, Is.InstanceOf<IStagedBulkImportBinding<IEnumerable<TRow>>>());
    return ((IStagedBulkImportBinding<IEnumerable<TRow>>)store.Binding).CreateStagedBulkImport(
      store.Context
    );
  }

  private async Task<IStagedWrite<IEnumerable<TRow>>> Stage(Store source, Store target)
  {
    await using var export = await Ok(source.Export().OpenBulkExport());
    await using var channel = await Ok(StagedImport(target).OpenStagedBulkImport());
    await export.CopyToAsync(channel);
    return await channel.StageAsync(CancellationToken.None);
  }

  /// <summary>
  /// A staged import reads back as the exported rows, and stays readable
  /// after its channel is disposed (the stage owns what holds it open).
  /// </summary>
  [Test]
  public async Task AStagedImportReadsBackLaw()
  {
    var source = await NewStore(SampleRows);
    var target = await NewStore();

    var staged = await Stage(source, target);

    Assert.That(await Ok(staged.Load()), Is.EquivalentTo(SampleRows));
    await Ok(staged.Discard());
  }

  /// <summary>Publishing a staged import makes it the target's stored rows.</summary>
  [Test]
  public async Task PublishingStoresTheImportLaw()
  {
    var source = await NewStore(SampleRows);
    var target = await NewStore();
    var staged = await Stage(source, target);

    await Ok(staged.Publish());

    Assert.That(await Ok(target.Adapter.Load()), Is.EquivalentTo(SampleRows));
  }

  /// <summary>Discarding a staged import leaves the target as it was.</summary>
  [Test]
  public async Task DiscardingLeavesTheTargetLaw()
  {
    var source = await NewStore(SampleRows);
    var target = await NewStore(StoredRows);
    var staged = await Stage(source, target);

    await Ok(staged.Discard());

    Assert.That(await Ok(target.Adapter.Load()), Is.EquivalentTo(StoredRows));
  }

  /// <summary>
  /// A staged import whose channel is disposed before
  /// <see cref="StagedBulkImportChannel{T}.StageAsync"/> aborts: the target
  /// is as it was.
  /// </summary>
  [Test]
  public async Task AChannelNotStagedAbortsLaw()
  {
    var source = await NewStore(SampleRows);
    var target = await NewStore(StoredRows);

    await using (var export = await Ok(source.Export().OpenBulkExport()))
    await using (var channel = await Ok(StagedImport(target).OpenStagedBulkImport()))
      await export.CopyToAsync(channel);

    Assert.That(await Ok(target.Adapter.Load()), Is.EquivalentTo(StoredRows));
  }
}
