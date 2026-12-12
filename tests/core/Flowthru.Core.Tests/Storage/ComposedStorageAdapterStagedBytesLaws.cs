using Flowthru.Data.Storage;
using Flowthru.Prelude;
using Flowthru.Tests.Kits;
using Flowthru.Tests.Kits.Storage;

namespace Flowthru.Core.Tests.Storage;

/// <summary>
/// Runs <see cref="ISupportsStagedByteLocationLaws{T}"/> against
/// <see cref="ComposedStorageAdapter{TContainer, TRow}"/> over a
/// <see cref="FileStorageMedium"/>, with the "engine" writing JSON into the
/// located stage file.
/// </summary>
[LawsSubject(typeof(ComposedStorageAdapter<,>))]
[TestFixture]
public class ComposedStorageAdapterStagedBytesLaws
  : ISupportsStagedByteLocationLaws<IEnumerable<TestRow>>
{
  private string _root = null!;

  [SetUp]
  public void SetUp()
  {
    _root = Path.Combine(Path.GetTempPath(), $"flowthru-staged-bytes-{Guid.NewGuid():N}");
    Directory.CreateDirectory(_root);
  }

  [TearDown]
  public void TearDown()
  {
    if (Directory.Exists(_root))
      Directory.Delete(_root, recursive: true);
  }

  private static ComposedStorageAdapter<IEnumerable<TestRow>, TestRow> Json(string path) =>
    new(
      new FileStorageMedium(path),
      new JsonFormatSerializer<TestRow>(),
      new EnumerableContainerAdapter<TestRow>()
    );

  protected override IStorageAdapter<IEnumerable<TestRow>> CreateAdapter() =>
    Json(Path.Combine(_root, $"rows-{Guid.NewGuid():N}.json"));

  protected override IEnumerable<TestRow> Stored { get; } =
    [new TestRow { Id = 1, Name = "stored" }];

  protected override IEnumerable<TestRow> Staged { get; } =
    [new TestRow { Id = 2, Name = "engine" }, new TestRow { Id = 3, Name = "wrote" }];

  protected override async Task EngineWrite(ByteLocation location, IEnumerable<TestRow> value)
  {
    Assert.That(location, Is.InstanceOf<ByteLocation.LocalFile>());
    var result = await Json(((ByteLocation.LocalFile)location).Path).Save(value).Run();
    Assert.That(result, Is.InstanceOf<EffResult<FlowUnit>.Success>(), () => $"{result}");
  }
}
