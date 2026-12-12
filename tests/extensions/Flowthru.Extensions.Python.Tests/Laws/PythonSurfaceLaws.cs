using Flowthru.Step.Python;
using Flowthru.Step.Python.Internal;
using Flowthru.Tests.Kits;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Flowthru.Extensions.Python.Tests.Laws;

/// <summary>Runs <see cref="IPythonLauncherLaws"/> against <see cref="DirectPythonLauncher"/>.</summary>
[LawsSubject(typeof(DirectPythonLauncher))]
[TestFixture]
[Category("Python")]
public class DirectPythonLauncherLaws : IPythonLauncherLaws
{
  protected override IPythonLauncher CreateLauncher() => new DirectPythonLauncher();

  protected override IPythonLauncher? CreateDifferentlyConfigured() => null;
}

/// <summary>Runs <see cref="IPythonLauncherLaws"/> against <see cref="TorchrunLauncher"/>.</summary>
[LawsSubject(typeof(TorchrunLauncher))]
[TestFixture]
[Category("Python")]
public class TorchrunLauncherLaws : IPythonLauncherLaws
{
  protected override IPythonLauncher CreateLauncher() => new TorchrunLauncher { NProcPerNode = 1 };

  protected override IPythonLauncher? CreateDifferentlyConfigured() =>
    new TorchrunLauncher { NProcPerNode = 2 };
}

/// <summary>Runs <see cref="IPythonLauncherLaws"/> against <see cref="AccelerateLauncher"/>.</summary>
[LawsSubject(typeof(AccelerateLauncher))]
[TestFixture]
[Category("Python")]
public class AccelerateLauncherLaws : IPythonLauncherLaws
{
  protected override IPythonLauncher CreateLauncher() =>
    new AccelerateLauncher { NumProcesses = 2 };

  protected override IPythonLauncher? CreateDifferentlyConfigured() =>
    new AccelerateLauncher { NumProcesses = 4 };
}

/// <summary>Runs <see cref="IPythonCapabilityLaws"/> against the extension's base capability.</summary>
[LawsSubject(typeof(BasePythonExtensionCapability))]
[TestFixture]
[Category("Python")]
public class BasePythonExtensionCapabilityLaws : IPythonCapabilityLaws
{
  protected override IPythonCapability CreateCapability() => new BasePythonExtensionCapability();
}

/// <summary>Runs <see cref="IPythonServiceInspectorRegistryLaws"/> against the options-backed registry.</summary>
[LawsSubject(typeof(PythonServiceInspectorRegistry))]
[TestFixture]
[Category("Python")]
public class PythonServiceInspectorRegistryLaws : IPythonServiceInspectorRegistryLaws
{
  protected override IPythonServiceInspectorRegistry CreateRegistry(PythonRuntimeOptions options) =>
    new PythonServiceInspectorRegistry(Options.Create(options));
}

/// <summary>
/// Runs <see cref="IPythonExecutorLaws"/> against the subprocess executor in a
/// hermetic venv; ignored where <c>uv</c> can't provision one.
/// </summary>
[LawsSubject(typeof(SubprocessPythonExecutor))]
[TestFixture]
[Category("Python")]
[Category("RequiresPython")]
public class SubprocessPythonExecutorLaws : IPythonExecutorLaws
{
  private HermeticVenv? _venv;

  private sealed class NullFlattener : IPythonConfigurationFlattener
  {
    public IReadOnlyDictionary<string, string> Flatten() => new Dictionary<string, string>();
  }

  [OneTimeSetUp]
  public void ProvisionVenv() =>
    _venv = PythonHermeticVenv.Provision("flowthru-python-laws", "pyarrow>=18.0.0");

  [OneTimeTearDown]
  public void DeleteVenv() => PythonHermeticVenv.TryDelete(_venv?.TempProjectDir);

  protected override IPythonExecutor CreateExecutor(string moduleRoot) =>
    new SubprocessPythonExecutor(
      Options.Create(
        new PythonRuntimeOptions { VenvPath = _venv!.VenvPath, ModuleSearchPaths = [moduleRoot] }
      ),
      new NullFlattener(),
      new DirectPythonLauncher(),
      NullLogger.Instance
    );
}
