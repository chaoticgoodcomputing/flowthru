using Flowthru.Data.Catalog;
using Flowthru.Data.Storage;
using Flowthru.Prelude;
using Flowthru.Tests.Kits.Catalog;
using Flowthru.Validation.Runtime;

namespace Flowthru.Core.Tests.Catalog;

/// <summary>
/// An item's storage facets: <see cref="StorageFacets.Of"/> reads them off an
/// adapter, <see cref="Item{T}"/> reports its adapter's, and the
/// <see cref="ItemExtensions"/> conveniences read one slot each.
/// </summary>
[TestFixture]
public class StorageFacetsTests
{
  [Test]
  public void Of_ReadsEachFacetTheAdapterImplements()
  {
    var adapter = new FacetedAdapter(canWrite: true);

    var facets = StorageFacets.Of(adapter);

    Assert.Multiple(() =>
    {
      Assert.That(facets.Fingerprint, Is.SameAs(adapter));
      Assert.That(facets.Count, Is.SameAs(adapter));
      Assert.That(facets.LeftoverCleanup, Is.SameAs(adapter));
      Assert.That(facets.Kind, Is.EqualTo("faceted"));
      Assert.That(facets.BulkExport, Is.Null);
      Assert.That(facets.BulkImport, Is.Null);
    });
  }

  [Test]
  public void Of_AnAdapterWithNoFacets_IsNone()
  {
    Assert.That(StorageFacets.Of(new MemoryStorageAdapter<int>()), Is.EqualTo(StorageFacets.None));
  }

  [Test]
  public async Task Item_ReadsItsAdaptersFacetsThroughTheConveniences()
  {
    IItem item = TestItems.Over<IEnumerable<int>>("Faceted", new FacetedAdapter(canWrite: true));

    Assert.Multiple(() =>
    {
      Assert.That(item.StorageKind(), Is.EqualTo("faceted"));
      Assert.That(item.HasEfficientCount(), Is.True);
      Assert.That(item.TryGetStagedLeftoverCleanup(), Is.Not.Null);
    });
    Assert.That(await item.TryGetFingerprint()!.Run(), Is.EqualTo(Success("fp-1")));
    Assert.That(await item.GetCountAsync().Run(), Is.EqualTo(Success(3)));
  }

  [Test]
  public async Task GetCountAsync_WithoutACount_FailsThroughTheEffect()
  {
    IItem item = TestItems.Memory<int>("Plain");

    Assert.That(item.HasEfficientCount(), Is.False);
    var result = await item.GetCountAsync().Run();
    Assert.That(result, Is.InstanceOf<EffResult<int>.Failure>());
    Assert.That(
      ((EffResult<int>.Failure)result).Error.Message,
      Does.Contain("'Plain' has no efficient count")
    );
  }

  [Test]
  public void AStreamingView_GivesItsOriginsFacets()
  {
    var origin = TestItems.Bind(
      Item.Of<IEnumerable<int>>("Faceted")
        .Streamable()
        .Bind(_ => TestBindings.Streaming(new FacetedAdapter(canWrite: true)))
    );

    IItem view = origin.AsStream();

    Assert.That(view.StorageFacets, Is.EqualTo(((IItem)origin).StorageFacets));
  }

  private static EffResult<A> Success<A>(A value) => new EffResult<A>.Success(value);

  private sealed class FacetedAdapter(bool canWrite)
    : IStorageAdapter<IEnumerable<int>>,
      ISupportsStreamingView<int>,
      ISupportsFingerprint,
      IHasEfficientCount,
      IHasStorageKind,
      ISupportsStagedLeftoverCleanup
  {
    public StorageTraits Traits => new() { CanWrite = canWrite };

    public string StorageKind => "faceted";

    public FlowIO<IEnumerable<int>> Load() => FlowIO.Pure<IEnumerable<int>>([1, 2, 3]);

    public FlowIO<FlowUnit> Save(IEnumerable<int> data) => FlowIO.Pure(FlowUnit.Default);

    public FlowIO<bool> Exists() => FlowIO.Pure(true);

    public FlowIO<ValidationResult> ProbeSample(int sampleSize) =>
      FlowIO.Pure(ValidationResult.Success());

    public FlowIO<ValidationResult> ProbeAllRows() => FlowIO.Pure(ValidationResult.Success());

    public FlowIO<ValidationResult> ProbeWriteTarget() => FlowIO.Pure(ValidationResult.Success());

    public FlowIO<string> Fingerprint() => FlowIO.Pure("fp-1");

    public FlowIO<int> GetCountAsync() => FlowIO.Pure(3);

    public FlowIO<FlowUnit> RemoveStagedLeftovers() => FlowIO.Pure(FlowUnit.Default);

    public FlowSource<int> OpenStreamingSource() => FlowSource.FromEnumerable([1, 2, 3]);
  }
}
