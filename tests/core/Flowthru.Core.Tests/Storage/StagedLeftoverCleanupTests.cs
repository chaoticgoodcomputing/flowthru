using Flowthru.Data.Catalog;
using Flowthru.Data.Storage;
using Flowthru.Prelude;

namespace Flowthru.Core.Tests.Storage;

/// <summary>
/// A crash between staging a write and promoting it leaves the staging
/// behind. Staging uses a hidden, recognizable name, so file storage can
/// find and remove what an earlier run left.
/// </summary>
[TestFixture]
public class StagedLeftoverCleanupTests
{
  private string _dir = null!;

  [SetUp]
  public void SetUp()
  {
    _dir = Path.Combine(Path.GetTempPath(), $"flowthru-leftover-{Guid.NewGuid():N}");
    Directory.CreateDirectory(_dir);
  }

  [TearDown]
  public void TearDown()
  {
    if (Directory.Exists(_dir))
      Directory.Delete(_dir, recursive: true);
  }

  private string PathOf(string name) => Path.Combine(_dir, name);

  private ComposedStorageAdapter<IEnumerable<TestRow>, TestRow> Adapter(string name) =>
    new(
      medium: new FileStorageMedium(PathOf(name)),
      format: new JsonFormatSerializer<TestRow>(),
      container: new EnumerableContainerAdapter<TestRow>()
    );

  private static async Task<T> Value<T>(FlowIO<T> io) =>
    ((EffResult<T>.Success)await io.Run()).Value;

  [Test]
  public async Task AStagedWrite_IsAHiddenSiblingThatNamesItsTarget()
  {
    var staged = await Value(Adapter("rows.json").Stage([new TestRow { Id = 1, Name = "a" }]));

    var name = Path.GetFileName(Directory.GetFiles(_dir).Single());
    Assert.That(name, Does.StartWith(".rows.json.flowthru-staged-"));

    await staged.Discard().Run();
  }

  [Test]
  public async Task AFileMedium_RemovesItsOwnLeftoverStaging_AndNothingElse()
  {
    File.WriteAllText(PathOf("rows.json"), "[]");
    File.WriteAllText(PathOf(".rows.json.flowthru-staged-0123"), "[]");
    File.WriteAllText(PathOf(".other.json.flowthru-staged-0123"), "[]");
    File.WriteAllText(PathOf(".rows.json.keep"), "");

    await Value(new FileStorageMedium(PathOf("rows.json")).RemoveStagedLeftovers());

    Assert.That(
      Directory.GetFiles(_dir).Select(Path.GetFileName),
      Is.EquivalentTo(new[] { "rows.json", ".other.json.flowthru-staged-0123", ".rows.json.keep" })
    );
  }

  [Test]
  public async Task AFileMedium_WithNoDirectoryYet_HasNothingToRemove()
  {
    var medium = new FileStorageMedium(Path.Combine(_dir, "missing", "rows.json"));

    var result = await medium.RemoveStagedLeftovers().Run();

    Assert.That(result, Is.InstanceOf<EffResult<FlowUnit>.Success>());
  }

  [Test]
  public async Task AComposedAdapter_RemovesItsMediumsLeftovers()
  {
    File.WriteAllText(PathOf(".rows.json.flowthru-staged-0123"), "[]");

    var adapter = Adapter("rows.json");
    Assert.That(adapter, Is.InstanceOf<ISupportsStagedLeftoverCleanup>());
    await Value(((ISupportsStagedLeftoverCleanup)adapter).RemoveStagedLeftovers());

    Assert.That(Directory.GetFiles(_dir), Is.Empty);
  }

  [Test]
  public async Task ADirectoryAdapter_RemovesLeftoverStagingDirectories_AndNothingElse()
  {
    Directory.CreateDirectory(PathOf(".flowthru-staged-0123"));
    File.WriteAllText(Path.Combine(PathOf(".flowthru-staged-0123"), "a.txt"), "half");
    Directory.CreateDirectory(PathOf(".flowthru-staged-0123.replaced"));
    Directory.CreateDirectory(PathOf("sub"));
    File.WriteAllText(PathOf("a.txt"), "kept");

    var adapter = new DirectoryStorageAdapter<string>(
      _dir,
      "*.txt",
      path => new TextFileStorageAdapter(path)
    );
    await Value(adapter.RemoveStagedLeftovers());

    Assert.That(
      Directory.EnumerateFileSystemEntries(_dir).Select(Path.GetFileName),
      Is.EquivalentTo(new[] { "a.txt", "sub" })
    );
  }

  [Test]
  public void AnItem_ExposesItsStoragesCleanup()
  {
    var item = new Item<IEnumerable<TestRow>>("Rows", Adapter("rows.json"));
    var memory = new Item<IEnumerable<TestRow>>(
      "Memory",
      new MemoryStorageAdapter<IEnumerable<TestRow>>()
    );

    Assert.That(((IItem)item).TryGetStagedLeftoverCleanup(), Is.Not.Null);
    Assert.That(((IItem)memory).TryGetStagedLeftoverCleanup(), Is.Null);
  }
}
