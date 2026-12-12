using Flowthru.Step.Python;
using Flowthru.Step.Python.Internal;
using Microsoft.Extensions.Options;

namespace Flowthru.Extensions.Python.Tests;

/// <summary>
/// End-to-end coverage for <see cref="SubprocessInstalledPackageProbe"/>
/// against a real <c>uv</c>-provisioned venv. <c>uv sync</c> prunes
/// <c>pip</c> from the venvs it manages, so the probe must list installed
/// distributions without relying on <c>pip</c> being installed.
/// </summary>
/// <remarks>
/// Gated by <c>Category("RequiresPython")</c> like the sibling
/// integration fixtures; venv provisioning failures surface as
/// <c>Assert.Ignore</c>.
/// </remarks>
[TestFixture]
[Category("Python")]
[Category("RequiresPython")]
public class InstalledPackageProbeIntegrationTests
{
  private string _tempProjectDir = string.Empty;
  private string _venvPath = string.Empty;

  [OneTimeSetUp]
  public void ProvisionPythonEnvironment()
  {
    var venv = PythonHermeticVenv.Provision(tempDirPrefix: "flowthru-pkgprobe", "six");
    _tempProjectDir = venv.TempProjectDir;
    _venvPath = venv.VenvPath;
  }

  [OneTimeTearDown]
  public void TeardownPythonEnvironment() => PythonHermeticVenv.TryDelete(_tempProjectDir);

  [Test]
  public void TryProbe_UvSyncedVenvWithoutPip_ListsInstalledPackages()
  {
    var pip = Path.Combine(_venvPath, "bin", "pip");
    Assume.That(File.Exists(pip), Is.False, "Precondition: uv sync leaves pip out of the venv.");

    var probe = new SubprocessInstalledPackageProbe(
      Options.Create(new PythonRuntimeOptions { VenvPath = _venvPath })
    );

    var installed = probe.TryProbe();

    Assert.That(installed, Is.Not.Null, "Probe must work in a venv that has no pip.");
    Assert.That(installed!.ContainsKey("six"), Is.True, "Installed distribution must be listed.");
  }
}
