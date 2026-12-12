using Flowthru.Data.Storage;
using Flowthru.Tests.Kits;
using Flowthru.Tests.Kits.Storage;

namespace Flowthru.Core.Tests.Storage;

/// <summary>
/// Runs <see cref="IHasEfficientCountLaws{T}"/> against
/// <see cref="DirectoryStorageAdapter{T}"/>: the count is the number of
/// files its pattern matches, which is the number of entries it loads.
/// </summary>
[LawsSubject(typeof(DirectoryStorageAdapter<>))]
[TestFixture]
public class DirectoryStorageAdapterEfficientCountLaws : IHasEfficientCountLaws<DirectoryOf<byte[]>>
{
  private string _root = null!;

  [SetUp]
  public void SetUp() =>
    _root = Path.Combine(Path.GetTempPath(), $"flowthru-count-dir-{Guid.NewGuid():N}");

  [TearDown]
  public void TearDown()
  {
    if (Directory.Exists(_root))
      Directory.Delete(_root, recursive: true);
  }

  protected override IStorageAdapter<DirectoryOf<byte[]>> CreateAdapter() =>
    new DirectoryStorageAdapter<byte[]>(_root, "*.bin", path => new BinaryFileStorageAdapter(path));

  protected override DirectoryOf<byte[]> SampleData { get; } =
    new(
      new Dictionary<string, byte[]>
      {
        ["a.bin"] = [1, 2],
        ["b.bin"] = [3],
        ["c.bin"] = [4, 5, 6],
      }
    );

  protected override int CountOf(DirectoryOf<byte[]> value) => value.Count;
}
