using Flowthru.Step.Python;
using Flowthru.Tests.Kits;

namespace Flowthru.Extensions.Python.Tests.Laws;

/// <summary>
/// Laws every <see cref="IPythonLauncher"/> must satisfy. The executor talks
/// to the worker over stdin/stdout and reads diagnostics from stderr, passes
/// configuration in environment variables, and keys cached outputs on
/// <see cref="IPythonLauncher.Identity"/>; a launcher that drops any of these
/// breaks the worker or poisons the cache.
/// </summary>
/// <remarks>
/// The laws only build start info and call <see cref="IPythonLauncher.Probe"/>;
/// nothing is launched.
/// </remarks>
[LawsFor(typeof(IPythonLauncher))]
public abstract class IPythonLauncherLaws
{
  /// <summary>Build the launcher under test.</summary>
  protected abstract IPythonLauncher CreateLauncher();

  /// <summary>
  /// The same kind of launcher configured to launch differently (another
  /// process count, say), or <c>null</c> when it has no such options.
  /// </summary>
  protected abstract IPythonLauncher? CreateDifferentlyConfigured();

  private const string PyExe = "/opt/laws/venv/bin/python";
  private const string WorkerScript = "/opt/laws/flowthru_worker.py";

  private static System.Diagnostics.ProcessStartInfo Build(IPythonLauncher launcher) =>
    launcher.Build(
      PyExe,
      WorkerScript,
      new Dictionary<string, string> { ["FLOWTHRU_LAWS_PROBE"] = "probe-value" }
    );

  /// <summary>The process runs directly with all three standard streams redirected.</summary>
  [Test]
  public void BuildRedirectsStandardStreamsLaw()
  {
    var psi = Build(CreateLauncher());

    Assert.That(psi.UseShellExecute, Is.False);
    Assert.That(psi.RedirectStandardInput, Is.True);
    Assert.That(psi.RedirectStandardOutput, Is.True);
    Assert.That(psi.RedirectStandardError, Is.True);
    Assert.That(psi.FileName, Is.Not.Null.And.Not.Empty);
  }

  /// <summary>The worker script is an argument of the launched process.</summary>
  [Test]
  public void BuildRunsTheWorkerScriptLaw()
  {
    var psi = Build(CreateLauncher());

    Assert.That(psi.ArgumentList.Append(psi.Arguments), Has.Some.Contains(WorkerScript));
  }

  /// <summary>Every environment variable passed in reaches the process unchanged.</summary>
  [Test]
  public void BuildPassesTheEnvironmentLaw()
  {
    var psi = Build(CreateLauncher());

    Assert.That(psi.Environment["FLOWTHRU_LAWS_PROBE"], Is.EqualTo("probe-value"));
  }

  /// <summary>
  /// The identity is non-blank and the same for equally configured
  /// launchers, and differs when the launcher would launch differently.
  /// </summary>
  [Test]
  public void IdentityTracksConfigurationLaw()
  {
    var identity = CreateLauncher().Identity;

    Assert.That(identity, Is.Not.Null.And.Not.Empty);
    Assert.That(CreateLauncher().Identity, Is.EqualTo(identity));
    if (CreateDifferentlyConfigured() is { } other)
      Assert.That(other.Identity, Is.Not.EqualTo(identity));
  }

  /// <summary>Probing reports what's missing as a verdict, never by throwing.</summary>
  [Test]
  public void ProbeReturnsAVerdictLaw()
  {
    var launcher = CreateLauncher();

    Assert.That(() => launcher.Probe("python3"), Throws.Nothing);
  }

  /// <summary>Requirements name each package once, each with a reason.</summary>
  [Test]
  public void RequirementsAreWellFormedLaw()
  {
    var requirements = CreateLauncher().Requirements;

    Assert.That(requirements, Is.Not.Null);
    Assert.That(requirements.Select(r => r.Package), Is.Unique.And.All.Not.Null.And.All.Not.Empty);
    Assert.That(requirements.Select(r => r.Reason), Is.All.Not.Null.And.All.Not.Empty);
  }
}
