using Flowthru.Data.Schema;
using Flowthru.Data.Storage;
using Flowthru.Prelude;

namespace Flowthru.Core.Tests.Storage;

/// <summary>
/// A file-backed composed adapter stages a write (temp file, then
/// rename), so an <c>AfterWrite</c> check can read what landed before the
/// write is published.
/// </summary>
[TestFixture]
public class ComposedStorageAdapterStagingTests
{
  private string _tempDir = null!;

  [SetUp]
  public void SetUp()
  {
    _tempDir = Path.Combine(Path.GetTempPath(), $"flowthru-staging-{Guid.NewGuid():N}");
    Directory.CreateDirectory(_tempDir);
  }

  [TearDown]
  public void TearDown()
  {
    if (Directory.Exists(_tempDir))
      Directory.Delete(_tempDir, recursive: true);
  }

  private ComposedStorageAdapter<IEnumerable<TestRow>, TestRow> Adapter(
    IStorageMedium? medium = null
  ) =>
    new(
      medium: medium ?? new FileStorageMedium(Path.Combine(_tempDir, "rows.json")),
      format: new JsonFormatSerializer<TestRow>(),
      container: new EnumerableContainerAdapter<TestRow>()
    );

  private static readonly TestRow[] Old = [new() { Id = 1, Name = "old" }];
  private static readonly TestRow[] New = [new() { Id = 2, Name = "new" }];

  private static async Task<T> Value<T>(FlowIO<T> io) =>
    ((EffResult<T>.Success)await io.Run()).Value;

  [Test]
  public async Task AStagedWrite_IsReadable_ButNotStoredUntilPublished()
  {
    var adapter = Adapter();
    await adapter.Save(Old).Run();

    var staged = await Value(adapter.Stage(New));

    Assert.That((await Value(staged.Load())).Select(r => r.Name), Is.EqualTo(new[] { "new" }));
    Assert.That((await Value(adapter.Load())).Select(r => r.Name), Is.EqualTo(new[] { "old" }));

    await staged.Publish().Run();

    Assert.That((await Value(adapter.Load())).Select(r => r.Name), Is.EqualTo(new[] { "new" }));
    Assert.That(Directory.GetFiles(_tempDir), Has.Length.EqualTo(1));
  }

  [Test]
  public async Task ADiscardedStagedWrite_LeavesTheStoredDataAndNoTempFile()
  {
    var adapter = Adapter();
    await adapter.Save(Old).Run();

    var staged = await Value(adapter.Stage(New));
    await staged.Discard().Run();

    Assert.That((await Value(adapter.Load())).Select(r => r.Name), Is.EqualTo(new[] { "old" }));
    Assert.That(Directory.GetFiles(_tempDir), Has.Length.EqualTo(1));
  }

  [Test]
  public void OnlyAMediumThatCanStage_LetsTheAdapterStage()
  {
    Assert.That(Adapter().CanStage, Is.True);
    Assert.That(Adapter(new UnstagedMedium()).CanStage, Is.False);
  }

  private sealed class UnstagedMedium : IStorageMedium
  {
    public global::Flowthru.Prelude.FlowIO<global::Flowthru.Data.Storage.ValidationResult> ProbeWriteTarget() =>
      global::Flowthru.Prelude.FlowIO<global::Flowthru.Data.Storage.ValidationResult>.Pure(
        global::Flowthru.Data.Storage.ValidationResult.Success()
      );

    public IReadOnlyList<global::Flowthru.Validation.Runtime.ServiceDependency> ServiceDependencies =>
      [];

    public StorageTraits Traits { get; } = new();

    public FlowIO<Stream> ReadStream() => FlowIO.Pure<Stream>(new MemoryStream());

    public FlowIO<FlowUnit> WriteStream(Stream stream) => FlowIO.Pure(FlowUnit.Default);

    public FlowIO<bool> Exists() => FlowIO.Pure(true);
  }
}
