using System.Collections.Immutable;
using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Options;

namespace Flowthru.Step.Python.Internal;

/// <summary>
/// Default <see cref="IInstalledPackageProbe"/> — one-shot subprocess
/// that lists the venv's installed Python packages through the stdlib
/// <c>importlib.metadata</c> (<c>python -c …</c>). Reading the
/// distribution metadata directly, rather than shelling to
/// <c>python -m pip list</c>, keeps the probe working in venvs that have
/// no <c>pip</c>: <c>uv sync</c> prunes it from the venvs it manages.
/// Mirrors the short-lived
/// <c>--version</c> probe in <see cref="SubprocessPythonExecutor"/> —
/// the result feeds the requirements algebra's pre-flight check
/// so the user sees missing or wrong-version Python deps
/// before any Step's logic runs.
/// </summary>
internal sealed class SubprocessInstalledPackageProbe : IInstalledPackageProbe
{
  private static readonly TimeSpan _defaultTimeout = TimeSpan.FromSeconds(30);

  // Emits the same [{"name": ..., "version": ...}] array `pip list
  // --format=json` does, in sys.path order. Distributions with no Name
  // metadata are skipped (`.get`: indexing a missing key is deprecated and
  // raises on newer Pythons).
  internal const string ListDistributionsScript =
    "import importlib.metadata as m, json; "
    + "print(json.dumps([{'name': d.metadata.get('Name'), 'version': d.version} "
    + "for d in m.distributions() if d.metadata.get('Name')]))";

  private readonly PythonRuntimeOptions _options;
  private readonly TimeSpan _timeout;

  public SubprocessInstalledPackageProbe(IOptions<PythonRuntimeOptions> options)
    : this(options, _defaultTimeout) { }

  // Internal seam for tests that want to tighten the timeout.
  internal SubprocessInstalledPackageProbe(IOptions<PythonRuntimeOptions> options, TimeSpan timeout)
  {
    _options = options?.Value ?? throw new ArgumentNullException(nameof(options));
    _timeout = timeout;
  }

  /// <inheritdoc/>
  public ImmutableDictionary<string, string>? TryProbe()
  {
    string pyExe;
    try
    {
      pyExe = PythonEnvironmentResolver.ResolvePythonExe(_options);
    }
    catch
    {
      return null;
    }

    try
    {
      var psi = new ProcessStartInfo
      {
        FileName = pyExe,
        UseShellExecute = false,
        RedirectStandardOutput = true,
        RedirectStandardError = true,
        CreateNoWindow = true,
      };
      psi.ArgumentList.Add("-c");
      psi.ArgumentList.Add(ListDistributionsScript);

      using var proc = Process.Start(psi);
      if (proc is null)
        return null;

      // Read both pipes before waiting: a child whose output fills a pipe
      // buffer blocks until someone reads it, so waiting first deadlocks.
      var stdoutTask = proc.StandardOutput.ReadToEndAsync();
      var stderrTask = proc.StandardError.ReadToEndAsync();
      if (!proc.WaitForExit(_timeout))
      {
        try
        {
          proc.Kill(entireProcessTree: true);
        }
        catch
        { /* best-effort */
        }
        return null;
      }
      if (proc.ExitCode != 0)
        return null;

      var stdout = stdoutTask.GetAwaiter().GetResult();
      _ = stderrTask.GetAwaiter().GetResult();
      return Parse(stdout);
    }
    catch
    {
      return null;
    }
  }

  /// <summary>
  /// The installed distributions in <paramref name="stdout"/> (the script's
  /// JSON array), keyed by PEP 503 normalized name; <c>null</c> when it
  /// isn't such an array. A distribution listed twice keeps its first copy:
  /// the list is in <c>sys.path</c> order, and that is the one Python imports.
  /// </summary>
  internal static ImmutableDictionary<string, string>? Parse(string stdout)
  {
    if (string.IsNullOrWhiteSpace(stdout))
      return ImmutableDictionary<string, string>.Empty;

    // Inspect the parsed JsonNode rather than binding to a fixed type so a
    // malformed payload fails soft (null).
    JsonNode? node;
    try
    {
      node = JsonNode.Parse(stdout);
    }
    catch (JsonException)
    {
      return null;
    }
    var array = node as JsonArray ?? (node?["packages"] as JsonArray);
    if (array is null)
      return null;

    var builder = ImmutableDictionary.CreateBuilder<string, string>(StringComparer.Ordinal);
    foreach (var entry in array)
    {
      var name = entry?["name"]?.GetValue<string>();
      var version = entry?["version"]?.GetValue<string>();
      if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(version))
        continue;
      builder.TryAdd(PythonPackageNames.Normalize(name), version);
    }
    return builder.ToImmutable();
  }
}
