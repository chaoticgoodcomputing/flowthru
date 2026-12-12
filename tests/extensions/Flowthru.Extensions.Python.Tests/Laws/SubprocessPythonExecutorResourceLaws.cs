using Flowthru.Prelude;
using Flowthru.Step.Python;
using Flowthru.Step.Python.Internal;
using Flowthru.Tests.Kits;
using Flowthru.Tests.Kits.Prelude;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Flowthru.Extensions.Python.Tests.Laws;

/// <summary>
/// Runs <see cref="IFlowResourceProviderLaws"/> against
/// <see cref="SubprocessPythonExecutor"/>, whose resource is the run's
/// transit directory. No Python process starts: the resource only makes and
/// removes the directory.
/// </summary>
[LawsSubject(typeof(SubprocessPythonExecutor))]
[TestFixture]
public class SubprocessPythonExecutorResourceLaws : IFlowResourceProviderLaws
{
  private static readonly string TransitRoot = Path.Combine(
    Path.GetTempPath(),
    "flowthru",
    "transit"
  );

  private readonly List<SubprocessPythonExecutor> _executors = [];
  private HashSet<string> _transitBefore = [];

  protected override bool HasResource => true;

  [SetUp]
  public void NoteTransitDirectories() => _transitBefore = TransitDirectories();

  [TearDown]
  public void RemoveExecutorsAndTheirTransitDirectories()
  {
    foreach (var executor in _executors)
      executor.Dispose();
    _executors.Clear();
    // A release after a failed body keeps the transit directory for debugging.
    foreach (var dir in TransitDirectories().Except(_transitBefore))
      Directory.Delete(dir, recursive: true);
  }

  protected override IFlowResourceProvider CreateProvider()
  {
    var executor = new SubprocessPythonExecutor(
      Options.Create(new PythonRuntimeOptions { VenvPath = Path.GetTempPath() }),
      new NoConfiguration(),
      new DirectPythonLauncher(),
      NullLogger.Instance
    );
    _executors.Add(executor);
    return executor;
  }

  private static HashSet<string> TransitDirectories() =>
    Directory.Exists(TransitRoot) ? [.. Directory.GetDirectories(TransitRoot)] : [];

  private sealed class NoConfiguration : IPythonConfigurationFlattener
  {
    public IReadOnlyDictionary<string, string> Flatten() => new Dictionary<string, string>();
  }
}
