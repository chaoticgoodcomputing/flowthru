using Flowthru.Data.Catalog;
using Flowthru.Data.Schema;
using Flowthru.Data.Storage;
using Flowthru.Prelude;
using Flowthru.Tests.Kits;
using Flowthru.Tests.Kits.Storage;

namespace Flowthru.Core.Tests.Storage;

/// <summary>
/// Runs <see cref="ISupportsStagedWriteLaws{T}"/> against the adapter a
/// single-document JSON binding builds over a file: a failed
/// <c>AfterWrite</c> check withholds the document.
/// </summary>
[LawsSubject(typeof(SingletonJsonAdapter<>))]
[TestFixture]
public class SingletonJsonStagedWriteLaws
  : ISupportsStagedWriteLaws<SingletonJsonStagedWriteLaws.Doc>
{
  public sealed record Doc(string Name, int Count) : IStructuredSerializable;

  private string _root = null!;

  [SetUp]
  public void SetUp()
  {
    _root = Path.Combine(Path.GetTempPath(), $"flowthru-staged-json-{Guid.NewGuid():N}");
    Directory.CreateDirectory(_root);
  }

  [TearDown]
  public void TearDown()
  {
    if (Directory.Exists(_root))
      Directory.Delete(_root, recursive: true);
  }

  protected override IStorageAdapter<Doc> CreateAdapter() =>
    new SingletonJsonAdapter<Doc>(Path.Combine(_root, $"doc-{Guid.NewGuid():N}.json"));

  protected override Doc Stored { get; } = new("stored", 1);

  protected override Doc Staged { get; } = new("staged", 2);

  [Test]
  public void ADocumentOverAMediumThatCantStage_DoesNotStage()
  {
    var adapter = new SingletonJsonAdapter<Doc>(new MemoryOnlyMedium());

    Assert.That(adapter.CanStage, Is.False);
  }

  [Test]
  public async Task Delete_RemovesTheDocument()
  {
    var path = Path.Combine(_root, "doc.json");
    var adapter = new SingletonJsonAdapter<Doc>(path);
    await adapter.Save(Stored).Run();

    Assert.That(adapter.CanDelete, Is.True);
    Assert.That(await adapter.Delete().Run(), Is.InstanceOf<EffResult<FlowUnit>.Success>());
    Assert.That(File.Exists(path), Is.False);
  }

  /// <summary>A medium that holds bytes but can't stage or delete them.</summary>
  private sealed class MemoryOnlyMedium : IStorageMedium
  {
    public StorageTraits Traits { get; } = new();

    public FlowIO<bool> Exists() => FlowIO.Pure(false);

    public FlowIO<Stream> ReadStream() => FlowIO.Pure<Stream>(new MemoryStream());

    public FlowIO<FlowUnit> WriteStream(Stream stream) => FlowIO.Pure(FlowUnit.Default);

    public FlowIO<ValidationResult> ProbeWriteTarget() => FlowIO.Pure(ValidationResult.Success());

    public IReadOnlyList<Flowthru.Validation.Runtime.ServiceDependency> ServiceDependencies => [];
  }
}
