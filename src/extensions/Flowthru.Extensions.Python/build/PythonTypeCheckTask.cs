using System;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Text.Json;
using Microsoft.Build.Framework;

namespace Flowthru.Extensions.Python.Build;

/// <summary>
/// MSBuild task that runs the project's Pyrefly over its Python steps and reports each
/// finding as a build diagnostic at its <c>.py</c> location.
/// </summary>
/// <remarks>
/// Pyrefly comes from the project's own <c>.venv</c>, at the version its <c>uv.lock</c> pins.
/// The task never installs anything.
/// </remarks>
[ExcludeFromCodeCoverage] // Runs in the MSBuild process, which no test process profiles.
public class PythonTypeCheckTask : Microsoft.Build.Utilities.Task
{
  private const string SetupCode = "FTPY1503";
  private const string TypeErrorCode = "FTPY2010";

  /// <summary>The project directory, holding <c>.venv</c> and the Pyrefly configuration.</summary>
  [Required]
  public string ProjectDirectory { get; set; } = string.Empty;

  /// <summary><c>warn</c> or <c>error</c>: the severity findings are reported at.</summary>
  [Required]
  public string Mode { get; set; } = string.Empty;

  /// <summary>
  /// Whether this is a CI build, where a check that can't run has to fail: nobody reads
  /// the warning there, and the steps would pass unchecked.
  /// </summary>
  public bool IsCI { get; set; }

  /// <inheritdoc/>
  public override bool Execute()
  {
    var isError = string.Equals(Mode, "error", StringComparison.OrdinalIgnoreCase);
    if (!isError && !string.Equals(Mode, "warn", StringComparison.OrdinalIgnoreCase))
    {
      Log.LogError($"FlowthruPythonTypeCheck is '{Mode}'. Use 'off', 'warn' or 'error'.");
      return false;
    }

    var venv = Path.Combine(ProjectDirectory, ".venv");
    if (!Directory.Exists(venv))
    {
      // On a developer's machine a fresh clone has no environment yet, and its C# should still build.
      Report(
        isError && IsCI,
        SetupCode,
        null,
        0,
        0,
        0,
        0,
        $"Python steps weren't type-checked: the project has no .venv. Run `uv sync --project \"{ProjectDirectory}\"`"
          + (IsCI ? " before the build." : ".")
      );
      return !Log.HasLoggedErrors;
    }

    var pyrefly = OperatingSystem.IsWindows()
      ? Path.Combine(venv, "Scripts", "pyrefly.exe")
      : Path.Combine(venv, "bin", "pyrefly");
    if (!File.Exists(pyrefly))
    {
      Report(
        isError,
        SetupCode,
        null,
        0,
        0,
        0,
        0,
        "Python steps weren't type-checked: Pyrefly isn't in the project's .venv. "
          + "Run `uv add --dev pyrefly==1.5.3`, or `uv sync` if pyproject.toml already lists it."
      );
      return !Log.HasLoggedErrors;
    }

    var start = new ProcessStartInfo(pyrefly, "check --output-format json")
    {
      WorkingDirectory = ProjectDirectory,
      RedirectStandardOutput = true,
      RedirectStandardError = true,
      UseShellExecute = false,
    };
    using var process = Process.Start(start)!;
    var stderr = process.StandardError.ReadToEndAsync();
    var stdout = process.StandardOutput.ReadToEnd();
    process.WaitForExit();

    try
    {
      using var report = JsonDocument.Parse(stdout);
      foreach (var finding in report.RootElement.GetProperty("errors").EnumerateArray())
      {
        var severity = finding.GetProperty("severity").GetString();
        if (severity is not ("error" or "warn"))
          continue;
        Report(
          isError && severity == "error",
          TypeErrorCode,
          Path.GetFullPath(finding.GetProperty("path").GetString()!, ProjectDirectory),
          finding.GetProperty("line").GetInt32(),
          finding.GetProperty("column").GetInt32(),
          finding.GetProperty("stop_line").GetInt32(),
          finding.GetProperty("stop_column").GetInt32(),
          $"{finding.GetProperty("concise_description").GetString()} [{finding.GetProperty("name").GetString()}]"
        );
      }
    }
    catch (JsonException)
    {
      Report(
        isError,
        SetupCode,
        null,
        0,
        0,
        0,
        0,
        $"Pyrefly failed (exit code {process.ExitCode}): {stderr.Result.Trim()}"
      );
    }
    return !Log.HasLoggedErrors;
  }

  private void Report(
    bool isError,
    string code,
    string? file,
    int line,
    int column,
    int endLine,
    int endColumn,
    string message
  )
  {
    if (isError)
      Log.LogError(null, code, null, file, line, column, endLine, endColumn, "{0}", message);
    else
      Log.LogWarning(null, code, null, file, line, column, endLine, endColumn, "{0}", message);
  }
}
