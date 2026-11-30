using Flowthru.Data.Storage;

namespace Flowthru.Core.Tests.Storage;

/// <summary>
/// The one temp-file-then-rename write behind <see cref="FileStorageMedium"/>
/// and <see cref="SingletonJsonAdapter{T}"/>: the target changes only once the
/// whole write lands, and the temp file is a hidden staging sibling that
/// pre-flight can sweep.
/// </summary>
[TestFixture]
public class AtomicFileWriteTests
{
  private string _dir = null!;

  [SetUp]
  public void SetUp()
  {
    _dir = Path.Combine(Path.GetTempPath(), $"flowthru-atomic-{Guid.NewGuid():N}");
    Directory.CreateDirectory(_dir);
  }

  [TearDown]
  public void TearDown()
  {
    if (Directory.Exists(_dir))
      Directory.Delete(_dir, recursive: true);
  }

  [Test]
  public async Task AWrite_ReplacesTheTarget_ThroughAHiddenStagingSibling()
  {
    var target = Path.Combine(_dir, "nested", "out.json");
    string[] duringWrite = [];

    await AtomicFileWrite.WriteAsync(
      target,
      async (stream, ct) =>
      {
        duringWrite = Directory.GetFiles(Path.GetDirectoryName(target)!);
        await stream.WriteAsync("new"u8.ToArray(), ct);
      },
      CancellationToken.None
    );

    Assert.That(File.ReadAllText(target), Is.EqualTo("new"));
    Assert.That(
      duringWrite.Select(Path.GetFileName),
      Has.Exactly(1).StartsWith(".out.json.flowthru-staged-")
    );
    Assert.That(Directory.GetFiles(Path.GetDirectoryName(target)!), Has.Length.EqualTo(1));
  }

  [Test]
  public void AFailedWrite_LeavesTheTargetAndNoTempFile()
  {
    var target = Path.Combine(_dir, "out.json");
    File.WriteAllText(target, "old");

    Assert.That(
      async () =>
        await AtomicFileWrite.WriteAsync(
          target,
          async (stream, ct) =>
          {
            await stream.WriteAsync("half"u8.ToArray(), ct);
            throw new IOException("disk full");
          },
          CancellationToken.None
        ),
      Throws.TypeOf<IOException>()
    );

    Assert.That(File.ReadAllText(target), Is.EqualTo("old"));
    Assert.That(Directory.GetFiles(_dir), Has.Length.EqualTo(1));
  }
}
