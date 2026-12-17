using Flowthru.Step.Python.Internal;

namespace Flowthru.Extensions.Python.Tests;

/// <summary>Pins the layout rules of the Python that <c>dotnet publish</c> bundles.</summary>
[TestFixture]
[Category("Python")]
public class PythonBundleTests
{
  [TestCase("3.12\n", "3.12", "3.12")]
  [TestCase("3.12.4", "3.12.4", "3.12")]
  [TestCase("# pinned\n\n3.10\r\n", "3.10", "3.10")]
  public void ParseVersionFile_ReadsAPlainVersion(string content, string version, string minor) =>
    Assert.That(PythonBundle.ParseVersionFile(content), Is.EqualTo((version, minor)));

  [TestCase("")]
  [TestCase("pypy@3.10")]
  [TestCase(">=3.10")]
  public void ParseVersionFile_RejectsAnythingElse(string content) =>
    Assert.That(PythonBundle.ParseVersionFile(content), Is.Null);

  [TestCase("#!/home/ci/python/bin/python3.12\nimport sys\n")]
  [TestCase(
    "#!/bin/sh\n'''exec' '/home/ci/a long path/python3.12' \"$0\" \"$@\"\n' '''\nimport sys\n"
  )]
  public void Relocate_StartsThePythonBesideTheScript(string script)
  {
    var relocated = PythonBundle.Relocate(script)!;

    Assert.That(relocated, Does.StartWith("#!/bin/sh\n").And.EndWith("' '''\nimport sys\n"));
    Assert.That(relocated, Does.Not.Contain("/home/ci"));
  }

  [TestCase("#!/bin/bash\necho hi\n")]
  [TestCase("\u007fELF")]
  public void Relocate_LeavesOtherFilesAlone(string script) =>
    Assert.That(PythonBundle.Relocate(script), Is.Null);

  [Test]
  public void ResolveBundledPython_ForAnotherPlatform_SaysSo()
  {
    var bundle = Directory.CreateTempSubdirectory("flowthru-bundle-").FullName;
    try
    {
      Assert.That(
        () => PythonEnvironmentResolver.ResolveBundledPython(bundle),
        Throws.InvalidOperationException.With.Message.Contains("dotnet publish -r")
      );
    }
    finally
    {
      Directory.Delete(bundle, recursive: true);
    }
  }
}
