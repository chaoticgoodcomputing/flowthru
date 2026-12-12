using System.Text;
using Flowthru.Data.Storage.S3.Local;

namespace Flowthru.Extensions.AWS.S3.Tests;

/// <summary>
/// Edge cases for the shipped <see cref="LocalFileS3Gateway"/> stub beyond the
/// backend-agnostic <see cref="Contract.S3GatewayLaws{TBackend}"/> coverage:
/// atomicity, missing-object reads, idempotent delete, and key-confinement.
/// </summary>
[TestFixture]
[Category("AwsS3")]
public class LocalFileS3GatewayTests
{
  private string _root = null!;
  private LocalFileS3Gateway _gateway = null!;

  [SetUp]
  public void SetUp()
  {
    _root = Path.Combine(Path.GetTempPath(), $"flowthru-s3-stub-{Guid.NewGuid():N}");
    Directory.CreateDirectory(_root);
    _gateway = new LocalFileS3Gateway(_root);
  }

  [TearDown]
  public void TearDown()
  {
    if (Directory.Exists(_root))
    {
      try
      {
        Directory.Delete(_root, recursive: true);
      }
      catch
      { /* best effort */
      }
    }
  }

  [Test]
  public async Task PutObject_StagesUnderAHiddenRecognizableName()
  {
    var seen = new List<string>();
    var content = new ObservingStream(
      Encoding.UTF8.GetBytes("staged"),
      () => seen.AddRange(Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories))
    );

    await _gateway.PutObject("b", "dir/obj.bin", content, default);

    Assert.Multiple(() =>
    {
      Assert.That(seen, Has.Count.EqualTo(1));
      Assert.That(Path.GetFileName(seen[0]), Does.StartWith(".obj.bin.flowthru-staged-"));
      Assert.That(
        Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories).Select(Path.GetFileName),
        Is.EqualTo(new[] { "obj.bin" })
      );
    });
  }

  // Runs a callback on the first read, while the gateway is writing.
  private sealed class ObservingStream(byte[] payload, Action onFirstRead) : MemoryStream(payload)
  {
    private bool _observed;

    public override Task<int> ReadAsync(
      byte[] buffer,
      int offset,
      int count,
      CancellationToken cancellationToken
    )
    {
      Observe();
      return base.ReadAsync(buffer, offset, count, cancellationToken);
    }

    public override ValueTask<int> ReadAsync(
      Memory<byte> buffer,
      CancellationToken cancellationToken = default
    )
    {
      Observe();
      return base.ReadAsync(buffer, cancellationToken);
    }

    private void Observe()
    {
      if (_observed)
        return;
      _observed = true;
      onFirstRead();
    }
  }

  [Test]
  public void GetObject_Missing_ThrowsFileNotFound()
  {
    Assert.That(
      async () => await _gateway.GetObject("b", "missing.bin", default),
      Throws.InstanceOf<FileNotFoundException>()
    );
  }

  [Test]
  public async Task GetObject_ReturnsForwardOnlyStream_MatchingRealS3()
  {
    // The stub deliberately models real S3's non-seekable response body rather
    // than the seekable file underneath it. A seekable read stream here is what
    // let a seek-required format (Parquet) pass every offline test yet fail
    // against live S3 (#105) — pin the forward-only contract so it can't drift back.
    var payload = Encoding.UTF8.GetBytes("forward-only");
    await _gateway.PutObject("b", "obj.bin", new MemoryStream(payload), default);

    await using var stream = await _gateway.GetObject("b", "obj.bin", default);

    Assert.That(
      stream.CanSeek,
      Is.False,
      "S3 object reads must be forward-only, as against real S3."
    );
    Assert.That(() => stream.Position, Throws.InstanceOf<NotSupportedException>());
    Assert.That(() => stream.Seek(0, SeekOrigin.Begin), Throws.InstanceOf<NotSupportedException>());

    // Forward-only does not mean unreadable: the bytes still stream through intact.
    using var sink = new MemoryStream();
    await stream.CopyToAsync(sink);
    Assert.That(sink.ToArray(), Is.EqualTo(payload));
  }

  [Test]
  public async Task Put_CreatesIntermediateDirectories()
  {
    await _gateway.PutObject("b", "deep/nested/key.bin", new MemoryStream([1, 2]), default);
    Assert.That(File.Exists(Path.Combine(_root, "b", "deep", "nested", "key.bin")), Is.True);
  }

  [Test]
  public async Task Put_LeavesNoTempArtifacts()
  {
    await _gateway.PutObject(
      "b",
      "x.bin",
      new MemoryStream(Encoding.UTF8.GetBytes("data")),
      default
    );
    var stray = Directory.EnumerateFiles(_root, "*.tmp.*", SearchOption.AllDirectories).ToList();
    Assert.That(stray, Is.Empty, "The atomic write should leave no .tmp artifacts behind.");
  }

  [Test]
  public async Task Delete_AbsentObject_IsNoOp()
  {
    Assert.That(async () => await _gateway.DeleteObject("b", "never.bin", default), Throws.Nothing);
  }

  [Test]
  public void ResolvePath_KeyEscapingRoot_Rejected()
  {
    Assert.That(
      async () => await _gateway.PutObject("b", "../../escape.bin", new MemoryStream([1]), default),
      Throws.InstanceOf<ArgumentException>(),
      "A key escaping the gateway root via '..' must be rejected."
    );
  }

  [Test]
  public async Task GetETag_ChangesWithContent_NullWhenAbsent()
  {
    Assert.That(await _gateway.GetETag("b", "e.bin", default), Is.Null);

    await _gateway.PutObject(
      "b",
      "e.bin",
      new MemoryStream(Encoding.UTF8.GetBytes("one")),
      default
    );
    var first = await _gateway.GetETag("b", "e.bin", default);

    await _gateway.PutObject(
      "b",
      "e.bin",
      new MemoryStream(Encoding.UTF8.GetBytes("two")),
      default
    );
    var second = await _gateway.GetETag("b", "e.bin", default);

    Assert.That(first, Is.Not.Null);
    Assert.That(second, Is.Not.EqualTo(first));
  }
}
