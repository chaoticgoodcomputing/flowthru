using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;

namespace Flowthru.Step.Python.Internal;

/// <summary>
/// Platform-detection utilities for locating the Python runtime and virtual environment.
/// </summary>
/// <remarks>
/// <para>
/// Separated from <see cref="PythonRuntimeOptions"/> so that options remains a plain data bag
/// while resolution logic (which involves filesystem I/O and process spawning) stays in
/// the runtime layer where it belongs.
/// </para>
/// <para>
/// All public methods are intentionally static — they operate on the values stored in
/// <see cref="PythonRuntimeOptions"/> and have no instance state of their own.
/// </para>
/// </remarks>
internal static class PythonEnvironmentResolver
{
  // How long a failed sync is reported again without rerunning uv. Every step
  // resolves the environment, so a dead network would otherwise cost each of
  // them uv's retries; a long-running host still recovers.
  private static readonly TimeSpan _failureMemory = TimeSpan.FromSeconds(30);

  private static readonly ConcurrentDictionary<string, ProjectEnvironment> _environments =
    new(StringComparer.Ordinal);

  /// <summary>
  /// Resolves the Python executable path for subprocess execution.
  /// </summary>
  /// <exception cref="InvalidOperationException">
  /// The directory has a uv project whose environment can't be brought in line
  /// with its <c>uv.lock</c>. Falling back to another Python would run the
  /// steps on packages the lock doesn't name.
  /// </exception>
  public static string ResolvePythonExe(PythonRuntimeOptions options)
  {
    if (!string.IsNullOrWhiteSpace(options.VenvPath))
    {
      var exe = FindPythonExeInVenv(options.VenvPath!);
      if (exe != null)
      {
        return exe;
      }
    }

    var bundle = Path.Combine(AppContext.BaseDirectory, PythonBundle.DirectoryName);
    if (Directory.Exists(bundle))
    {
      return ResolveBundledPython(bundle);
    }

    if (!string.IsNullOrWhiteSpace(options.VenvPath))
    {
      var uvVenvPath = EnsureVenvViaUv(options.VenvPath!, options.UvPath);
      if (uvVenvPath != null)
      {
        var exe = FindPythonExeInVenv(uvVenvPath);
        if (exe != null)
        {
          return exe;
        }
      }
    }

    var appBaseVenv = EnsureVenvViaUv(AppContext.BaseDirectory, options.UvPath);
    if (appBaseVenv != null)
    {
      var exe = FindPythonExeInVenv(appBaseVenv);
      if (exe != null)
      {
        return exe;
      }
    }

    var virtualEnv = Environment.GetEnvironmentVariable("VIRTUAL_ENV");
    if (!string.IsNullOrWhiteSpace(virtualEnv))
    {
      var exe = FindPythonExeInVenv(virtualEnv!);
      if (exe != null)
      {
        return exe;
      }
    }

    return OperatingSystem.IsWindows() ? "python" : "python3";
  }

  /// <summary>
  /// Resolves the module search paths from an options snapshot.
  /// </summary>
  public static List<string> ResolveModuleSearchPaths(PythonRuntimeOptions options)
  {
    if (options.ModuleSearchPaths.Count > 0)
    {
      return options.ModuleSearchPaths;
    }

    return new List<string> { AppContext.BaseDirectory };
  }

  // ── Internal helpers ─────────────────────────────────────────────────────────────────

  /// <summary>
  /// The interpreter of a published bundle. Its packages were fixed at publish
  /// time, so there is nothing to sync.
  /// </summary>
  internal static string ResolveBundledPython(string bundle)
  {
    var exe = PythonBundle.Interpreter(bundle, OperatingSystem.IsWindows());
    return File.Exists(exe)
      ? exe
      : throw new InvalidOperationException(
        $"The Python published in '{bundle}' isn't for this operating system. "
          + "Publish again with `dotnet publish -r` and this platform's runtime identifier."
      );
  }

  private static string? FindPythonExeInVenv(string venvPath)
  {
    var exe = OperatingSystem.IsWindows()
      ? Path.Combine(venvPath, "Scripts", "python.exe")
      : Path.Combine(venvPath, "bin", "python");
    return File.Exists(exe) ? exe : null;
  }

  /// <summary>
  /// The <c>.venv</c> of the uv project in <paramref name="directory"/>, synced
  /// to its <c>uv.lock</c> once per process; <c>null</c> when the directory has
  /// no uv project.
  /// </summary>
  /// <remarks>
  /// uv decides whether the environment is current: a sync with nothing to do
  /// takes milliseconds and needs neither the network nor a writable directory.
  /// </remarks>
  /// <exception cref="InvalidOperationException">uv is missing or the sync failed.</exception>
  internal static string? EnsureVenvViaUv(string directory, string uvPath = "uv")
  {
    if (
      !File.Exists(Path.Combine(directory, "pyproject.toml"))
      || !File.Exists(Path.Combine(directory, "uv.lock"))
    )
    {
      return null;
    }

    directory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
    var environment = _environments.GetOrAdd(directory, _ => new ProjectEnvironment());
    lock (environment)
    {
      if (environment.Synced)
        return Path.Combine(directory, ".venv");

      if (environment.Error is null || environment.FailedFor.Elapsed > _failureMemory)
      {
        environment.Error = Sync(directory, uvPath);
        environment.Synced = environment.Error is null;
        environment.FailedFor.Restart();
      }

      return environment.Error is null
        ? Path.Combine(directory, ".venv")
        : throw new InvalidOperationException(environment.Error);
    }
  }

  /// <summary>Runs <c>uv sync</c>; returns what went wrong, or <c>null</c>.</summary>
  private static string? Sync(string directory, string uvPath)
  {
    var venvPath = Path.Combine(directory, ".venv");
    var pyvenvCfg = Path.Combine(venvPath, "pyvenv.cfg");

    // uv repairs a half-made venv in place, but a .venv with no pyvenv.cfg isn't a venv at all.
    if (Directory.Exists(venvPath) && !File.Exists(pyvenvCfg))
    {
      try
      {
        Directory.Delete(venvPath, recursive: true);
      }
      catch
      {
        // Deletion failed — let uv sync handle it
      }
    }

    var startInfo = new ProcessStartInfo
    {
      FileName = uvPath,
      Arguments = "sync --frozen --no-dev --python-preference only-managed",
      WorkingDirectory = directory,
      UseShellExecute = false,
      RedirectStandardOutput = true,
      RedirectStandardError = true,
      CreateNoWindow = true,
    };

    try
    {
      using var process = Process.Start(startInfo)!;

      // Drain both pipes while waiting: uv blocks once a pipe buffer fills,
      // so waiting before reading deadlocks on a chatty sync.
      var stdout = process.StandardOutput.ReadToEndAsync();
      var stderr = process.StandardError.ReadToEndAsync();
      process.WaitForExit();
      _ = stdout.GetAwaiter().GetResult();
      var error = stderr.GetAwaiter().GetResult().Trim();

      if (process.ExitCode != 0)
        return $"`uv sync` failed in '{directory}' (exit code {process.ExitCode}): {error}";
      return File.Exists(pyvenvCfg)
        ? null
        : $"`uv sync` succeeded in '{directory}' but made no .venv there. "
          + "Check whether UV_PROJECT_ENVIRONMENT points somewhere else.";
    }
    catch (Win32Exception ex)
    {
      return $"Couldn't start uv ('{uvPath}') to sync the Python environment in '{directory}': "
        + $"{ex.Message}. Install uv, set PythonRuntimeOptions.UvPath, or set "
        + "PythonRuntimeOptions.VenvPath to an environment you manage yourself.";
    }
  }

  private sealed class ProjectEnvironment
  {
    public bool Synced;
    public string? Error;
    public readonly Stopwatch FailedFor = new();
  }
}
