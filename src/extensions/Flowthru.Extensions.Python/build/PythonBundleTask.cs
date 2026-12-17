using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Text;
using Flowthru.Step.Python.Internal;
using Microsoft.Build.Framework;

namespace Flowthru.Extensions.Python.Build;

/// <summary>
/// MSBuild task that puts a standalone Python with the project's locked packages in the
/// publish directory, so the published app needs neither Python nor uv where it runs.
/// </summary>
/// <remarks>
/// The bundle is made from scratch each time, so it never keeps a package the lock dropped.
/// uv's cache makes that take seconds. A lambda here would compile to a nested type, which the
/// architecture tests can't load without MSBuild.
/// </remarks>
[ExcludeFromCodeCoverage] // Runs in the MSBuild process, which no test process profiles.
public class PythonBundleTask : Microsoft.Build.Utilities.Task
{
  private const string ErrorCode = "FTPY1504";

  /// <summary>The project directory, holding <c>pyproject.toml</c>, <c>uv.lock</c> and <c>.python-version</c>.</summary>
  [Required]
  public string ProjectDirectory { get; set; } = string.Empty;

  /// <summary>The publish directory.</summary>
  [Required]
  public string PublishDirectory { get; set; } = string.Empty;

  /// <summary>The runtime identifier the app is published for.</summary>
  [Required]
  public string RuntimeIdentifier { get; set; } = string.Empty;

  /// <summary>The runtime identifier of this machine.</summary>
  [Required]
  public string HostRuntimeIdentifier { get; set; } = string.Empty;

  /// <summary>The uv executable.</summary>
  [Required]
  public string UvPath { get; set; } = string.Empty;

  /// <inheritdoc/>
  public override bool Execute()
  {
    if (PythonBundle.Platform(RuntimeIdentifier) is not { } platform)
    {
      return Fail(
        $"Python can't be bundled for '{RuntimeIdentifier}'. Publish for one of: "
          + string.Join(", ", PythonBundle.RuntimeIdentifiers)
          + "."
      );
    }

    foreach (var name in new[] { "pyproject.toml", "uv.lock", ".python-version" })
    {
      if (!File.Exists(Path.Combine(ProjectDirectory, name)))
        return Fail($"Bundling Python needs a {name} in '{ProjectDirectory}'.");
    }

    var versionFile = File.ReadAllText(Path.Combine(ProjectDirectory, ".python-version"));
    if (PythonBundle.ParseVersionFile(versionFile) is not { } python)
      return Fail(
        $"Bundling Python needs a version such as 3.12 in .python-version, not '{versionFile.Trim()}'."
      );

    var bundle = Path.Combine(PublishDirectory, PythonBundle.DirectoryName);
    var work = bundle + ".tmp";
    try
    {
      Delete(bundle);
      Delete(work);
      Directory.CreateDirectory(work);
      if (Build(platform, python.Version, python.Minor, bundle, work))
        return true;
      // The app would take a half-made bundle for a working one.
      Delete(bundle);
      return false;
    }
    catch (Win32Exception ex)
    {
      return Fail(
        $"Couldn't start uv ('{UvPath}') to bundle Python: {ex.Message}. Install uv or set FlowthruUvPath."
      );
    }
    finally
    {
      Delete(work);
    }
  }

  private bool Build(
    (string Interpreter, string Wheels) platform,
    string version,
    string minor,
    string bundle,
    string work
  )
  {
    var windows = RuntimeIdentifier.StartsWith("win-", StringComparison.Ordinal);

    if (
      !Uv(
        "python",
        "install",
        $"cpython-{version}-{platform.Interpreter}",
        "--install-dir",
        work,
        "--no-bin",
        "--no-registry"
      )
    )
      return false;
    PythonBundle.InstalledInterpreter(work).MoveTo(bundle);

    // The lock as exact wheel URLs and hashes, so private indexes keep working.
    var packages = Path.Combine(work, "pylock.toml");
    if (
      !Uv(
        "export",
        "--frozen",
        "--no-dev",
        "--no-editable",
        "--format",
        "pylock.toml",
        "--output-file",
        packages
      )
    )
      return false;

    var sitePackages = PythonBundle.SitePackages(bundle, minor, windows);
    var install = new[]
    {
      "pip",
      "install",
      "--requirements",
      packages,
      "--target",
      sitePackages,
      "--python-platform",
      platform.Wheels,
      // Links into uv's cache would tie the bundle to this machine.
      "--link-mode",
      "copy",
    };
    // A package with no wheel is built by the interpreter it will run in. That
    // interpreter can't run here when it's for another platform, and another one
    // would build for the wrong platform without saying so.
    var sameMachine = RuntimeIdentifier == HostRuntimeIdentifier;
    var source = sameMachine
      ? new[] { "--python", PythonBundle.Interpreter(bundle, windows) }
      : new[] { "--python-version", minor, "--no-build" };
    if (!Uv(install.Concat(source).ToArray()))
      return false;

    if (!windows)
      MoveScripts(Path.Combine(sitePackages, "bin"), Path.Combine(bundle, "bin"));

    Log.LogMessage(
      MessageImportance.High,
      $"Bundled Python {version} for {RuntimeIdentifier} in {bundle}"
    );
    return true;
  }

  // Launchers look for scripts such as torchrun beside the interpreter.
  private static void MoveScripts(string from, string to)
  {
    if (!Directory.Exists(from))
      return;
    foreach (var script in Directory.GetFiles(from))
    {
      var target = Path.Combine(to, Path.GetFileName(script));
      // Deleted first: writing through a link would replace what it points at.
      File.Delete(target);
      File.Move(script, target);
      // Latin-1 keeps every byte, so a script's own encoding survives.
      if (PythonBundle.Relocate(File.ReadAllText(target, Encoding.Latin1)) is { } relocated)
        File.WriteAllText(target, relocated, Encoding.Latin1);
    }
    Directory.Delete(from, recursive: true);
  }

  private bool Uv(params string[] arguments)
  {
    var startInfo = new ProcessStartInfo
    {
      FileName = UvPath,
      WorkingDirectory = ProjectDirectory,
      UseShellExecute = false,
      RedirectStandardOutput = true,
      RedirectStandardError = true,
      CreateNoWindow = true,
    };
    foreach (var argument in arguments)
      startInfo.ArgumentList.Add(argument);

    using var process = Process.Start(startInfo)!;
    // Both pipes are read while waiting, or uv blocks once one fills.
    var stdout = process.StandardOutput.ReadToEndAsync();
    var stderr = process.StandardError.ReadToEndAsync();
    process.WaitForExit();
    _ = stdout.GetAwaiter().GetResult();
    var error = stderr.GetAwaiter().GetResult().Trim();
    if (process.ExitCode == 0)
      return true;

    return Fail(
      $"Bundling Python for {RuntimeIdentifier} failed at `uv {arguments[0]} {arguments[1]}`: {error}"
    );
  }

  private static void Delete(string directory)
  {
    if (Directory.Exists(directory))
      Directory.Delete(directory, recursive: true);
  }

  private bool Fail(string message)
  {
    Log.LogError(null, ErrorCode, null, null, 0, 0, 0, 0, message);
    return false;
  }
}
