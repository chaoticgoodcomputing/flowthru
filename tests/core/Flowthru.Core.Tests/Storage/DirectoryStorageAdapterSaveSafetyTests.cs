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
