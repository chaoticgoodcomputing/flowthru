using Flowthru.Data.Storage;
using Flowthru.Prelude;
using SysIO = System.IO;

namespace Flowthru.Core.Tests.Storage;

/// <summary>
/// Pins what a <see cref="DirectoryStorageAdapter{T}"/> save may touch: only
/// the bound directory, and only once every entry has been written.
/// </summary>
[TestFixture]
public class DirectoryStorageAdapterSaveSafetyTests
{
  private string _root = null!;
  private string _dir = null!;

  [SetUp]
  public void SetUp()
  {
    _root = SysIO.Path.Combine(SysIO.Path.GetTempPath(), $"flowthru-dirsafe-{Guid.NewGuid():N}");
    _dir = SysIO.Path.Combine(_root, "bound");
    SysIO.Directory.CreateDirectory(_dir);
  }

  [TearDown]
  public void TearDown()
  {
    if (SysIO.Directory.Exists(_root))
    {
      try
      {
        SysIO.Directory.Delete(_root, recursive: true);
      }
      catch
      { /* best effort */
      }
    }
  }

  private DirectoryStorageAdapter<string> Adapter() =>
    new(_dir, "*.txt", path => new TextFileStorageAdapter(path));

  private static DirectoryOf<string> Entries(params (string Key, string Text)[] entries) =>
    new(entries.ToDictionary(e => e.Key, e => e.Text, StringComparer.Ordinal));

  [TestCase("../escaped.txt")]
  [TestCase("sub/../../escaped.txt")]
  public async Task Save_KeyEscapingTheDirectory_FailsAndWritesNothingOutside(string key)
  {
    var result = await Adapter().Save(Entries((key, "x"))).Run();

    Assert.That(result, Is.InstanceOf<EffResult<FlowUnit>.Failure>());
    Assert.That(SysIO.File.Exists(SysIO.Path.Combine(_root, "escaped.txt")), Is.False);
  }

  [Test]
  public async Task Save_RootedKeyOutsideTheDirectory_FailsAndWritesNothingThere()
  {
    var outside = SysIO.Path.Combine(_root, "escaped.txt");

    var result = await Adapter().Save(Entries((outside, "x"))).Run();

    Assert.That(result, Is.InstanceOf<EffResult<FlowUnit>.Failure>());
    Assert.That(SysIO.File.Exists(outside), Is.False);
  }

  [Test]
  public async Task Save_RootedKeyInsideTheDirectory_StillWrites()
  {
    // Load keys entries by full path, so a load-then-save round trip passes
    // rooted keys that resolve inside the directory.
    var inside = SysIO.Path.Combine(_dir, "a.txt");

    var result = await Adapter().Save(Entries((inside, "x"), ("sub/b.txt", "y"))).Run();

    Assert.That(result, Is.InstanceOf<EffResult<FlowUnit>.Success>());
    Assert.That(SysIO.File.ReadAllText(inside), Is.EqualTo("x"));
    Assert.That(SysIO.File.ReadAllText(SysIO.Path.Combine(_dir, "sub", "b.txt")), Is.EqualTo("y"));
  }

  [Test]
  public async Task Save_KeyThatIsADirectorySibling_WithTheSamePrefix_Fails()
  {
    // "/…/bound-evil/x.txt" starts with "/…/bound" as a string; it is still outside.
    var sibling = _dir + "-evil";

    var result = await Adapter().Save(Entries((SysIO.Path.Combine(sibling, "x.txt"), "x"))).Run();

    Assert.That(result, Is.InstanceOf<EffResult<FlowUnit>.Failure>());
    Assert.That(SysIO.Directory.Exists(sibling), Is.False);
  }
}

/// <summary>
/// A directory save is all or nothing: until every entry is written, the
/// directory keeps what it held before.
/// </summary>
[TestFixture]
public class DirectoryStorageAdapterAtomicSaveTests
{
  private string _dir = null!;

  [SetUp]
  public void SetUp()
  {
    _dir = SysIO.Path.Combine(SysIO.Path.GetTempPath(), $"flowthru-diratomic-{Guid.NewGuid():N}");
    SysIO.Directory.CreateDirectory(_dir);
    SysIO.File.WriteAllText(SysIO.Path.Combine(_dir, "a.txt"), "old a");
    SysIO.File.WriteAllText(SysIO.Path.Combine(_dir, "stale.txt"), "old stale");
  }

  [TearDown]
  public void TearDown()
  {
    if (SysIO.Directory.Exists(_dir))
    {
      try
      {
        SysIO.Directory.Delete(_dir, recursive: true);
      }
      catch
      { /* best effort */
      }
    }
  }

  private DirectoryStorageAdapter<string> Adapter() =>
    new(_dir, "*.txt", path => new FailOnBoomAdapter(path));

  private static DirectoryOf<string> Entries(params (string Key, string Text)[] entries) =>
    new(entries.ToDictionary(e => e.Key, e => e.Text, StringComparer.Ordinal));

  private string Read(string name) => SysIO.File.ReadAllText(SysIO.Path.Combine(_dir, name));

  private void AssertOldContentsIntact()
  {
    Assert.That(
      SysIO.Directory.EnumerateFileSystemEntries(_dir).Select(SysIO.Path.GetFileName),
      Is.EquivalentTo(new[] { "a.txt", "stale.txt" }),
      "the directory should hold exactly its old entries, with no staging left behind"
    );
    Assert.That(Read("a.txt"), Is.EqualTo("old a"));
    Assert.That(Read("stale.txt"), Is.EqualTo("old stale"));
  }

  [Test]
  public async Task Save_EntryFailsMidway_LeavesTheOldContents()
  {
    var result = await Adapter().Save(Entries(("a.txt", "new a"), ("b.txt", "boom"))).Run();

    Assert.That(result, Is.InstanceOf<EffResult<FlowUnit>.Failure>());
    AssertOldContentsIntact();
  }

  [Test]
  public async Task Save_EscapingKey_LeavesTheOldContents()
  {
    var result = await Adapter().Save(Entries(("a.txt", "new a"), ("../x.txt", "x"))).Run();

    Assert.That(result, Is.InstanceOf<EffResult<FlowUnit>.Failure>());
    AssertOldContentsIntact();
  }

  [Test]
  public async Task Save_Succeeds_ReplacesTheContentsAndLeavesNoStaging()
  {
    var result = await Adapter()
      .Save(Entries(("a.txt", "new a"), ("b.txt", "new b"), ("sub/c.txt", "new c")))
      .Run();

    Assert.That(result, Is.InstanceOf<EffResult<FlowUnit>.Success>());
    Assert.That(
      SysIO.Directory.EnumerateFileSystemEntries(_dir).Select(SysIO.Path.GetFileName),
      Is.EquivalentTo(new[] { "a.txt", "b.txt", "sub" })
    );
    Assert.That(Read("a.txt"), Is.EqualTo("new a"));
    Assert.That(Read("b.txt"), Is.EqualTo("new b"));
    Assert.That(Read(SysIO.Path.Combine("sub", "c.txt")), Is.EqualTo("new c"));
  }

  [Test]
  public async Task Save_LeavesFilesOutsideThePatternAlone()
  {
    SysIO.File.WriteAllText(SysIO.Path.Combine(_dir, "notes.md"), "keep");

    var result = await Adapter().Save(Entries(("a.txt", "new a"))).Run();

    Assert.That(result, Is.InstanceOf<EffResult<FlowUnit>.Success>());
    Assert.That(Read("notes.md"), Is.EqualTo("keep"));
    Assert.That(SysIO.File.Exists(SysIO.Path.Combine(_dir, "stale.txt")), Is.False);
  }

  /// <summary>A text adapter whose save fails when the text is "boom".</summary>
  private sealed class FailOnBoomAdapter(string path) : IStorageAdapter<string>
  {
    private readonly TextFileStorageAdapter _inner = new(path);

    public StorageTraits Traits => _inner.Traits;

    public FlowIO<string> Load() => _inner.Load();

    public FlowIO<FlowUnit> Save(string data) =>
      data == "boom"
        ? FlowIO.Lift<FlowUnit>(() => throw new SysIO.IOException("boom"))
        : _inner.Save(data);

    public FlowIO<bool> Exists() => _inner.Exists();

    public FlowIO<ValidationResult> ProbeSample(int sampleSize) => _inner.ProbeSample(sampleSize);

    public FlowIO<ValidationResult> ProbeAllRows() => _inner.ProbeAllRows();

    public FlowIO<ValidationResult> ProbeWriteTarget() => _inner.ProbeWriteTarget();
  }
}
