using System.Text.RegularExpressions;

namespace Flowthru.Step.Python.Internal;

/// <summary>
/// The layout of the Python that <c>FlowthruBundlePython</c> publishes beside an app:
/// a whole interpreter with the locked packages installed in it, so it runs from
/// wherever the publish directory is copied.
/// </summary>
internal static class PythonBundle
{
  /// <summary>The bundle's directory name in the publish output.</summary>
  public const string DirectoryName = "flowthru-python";

  private static readonly Regex _pythonVersion = new(@"^(\d+\.\d+)(\.\d+)?$");

  // .NET runtime identifier → uv's names for the platform's interpreter and its wheels.
  private static readonly Dictionary<string, (string Interpreter, string Wheels)> _platforms =
    new()
    {
      ["linux-x64"] = ("linux-x86_64-gnu", "x86_64-unknown-linux-gnu"),
      ["linux-arm64"] = ("linux-aarch64-gnu", "aarch64-unknown-linux-gnu"),
      ["linux-musl-x64"] = ("linux-x86_64-musl", "x86_64-unknown-linux-musl"),
      ["linux-musl-arm64"] = ("linux-aarch64-musl", "aarch64-unknown-linux-musl"),
      ["osx-x64"] = ("macos-x86_64-none", "x86_64-apple-darwin"),
      ["osx-arm64"] = ("macos-aarch64-none", "aarch64-apple-darwin"),
      ["win-x64"] = ("windows-x86_64-none", "x86_64-pc-windows-msvc"),
      ["win-arm64"] = ("windows-aarch64-none", "aarch64-pc-windows-msvc"),
    };

  /// <summary>The runtime identifiers a bundle can be made for.</summary>
  public static IEnumerable<string> RuntimeIdentifiers => _platforms.Keys;

  /// <summary>uv's platform names for a .NET runtime identifier, or <c>null</c>.</summary>
  public static (string Interpreter, string Wheels)? Platform(string runtimeIdentifier) =>
    _platforms.TryGetValue(runtimeIdentifier, out var platform) ? platform : null;

  /// <summary>
  /// The version a <c>.python-version</c> file pins and its <c>major.minor</c>, or
  /// <c>null</c> when it isn't a plain version number.
  /// </summary>
  public static (string Version, string Minor)? ParseVersionFile(string content)
  {
    var line = content
      .Split('\n')
      .Select(l => l.Trim())
      .FirstOrDefault(l => l.Length > 0 && l[0] != '#');
    var match = _pythonVersion.Match(line ?? string.Empty);
    return match.Success ? (match.Value, match.Groups[1].Value) : null;
  }

  /// <summary>
  /// The interpreter <c>uv python install</c> put in <paramref name="directory"/>. uv
  /// also leaves a link named after the minor version, which isn't it.
  /// </summary>
  public static DirectoryInfo InstalledInterpreter(string directory) =>
    new DirectoryInfo(directory)
      .EnumerateDirectories("cpython-*")
      .Single(d => d.LinkTarget is null);

  /// <summary>The interpreter inside a bundle made for Windows or for Unix.</summary>
  public static string Interpreter(string bundle, bool windows) =>
    windows ? Path.Combine(bundle, "python.exe") : Path.Combine(bundle, "bin", "python");

  /// <summary>The directory packages are installed to inside a bundle.</summary>
  public static string SitePackages(string bundle, string minor, bool windows) =>
    windows
      ? Path.Combine(bundle, "Lib", "site-packages")
      : Path.Combine(bundle, "lib", $"python{minor}", "site-packages");

  /// <summary>
  /// An installed console script that starts the Python beside it, or <c>null</c> when
  /// <paramref name="script"/> isn't a Python script. Installers write the path the
  /// interpreter has on the build machine.
  /// </summary>
  public static string? Relocate(string script)
  {
    var lines = script.Split('\n');
    int header;
    if (lines[0].StartsWith("#!", StringComparison.Ordinal) && lines[0].Contains("python"))
      header = 1;
    // The form for a path too long for a #! line: sh runs line 2, Python reads 2-3 as a string.
    else if (
      lines.Length > 2
      && lines[0].StartsWith("#!/bin/sh", StringComparison.Ordinal)
      && lines[1].StartsWith("'''exec'", StringComparison.Ordinal)
    )
      header = 3;
    else
      return null;

    return "#!/bin/sh\n"
      + "'''exec' \"$(dirname -- \"$(realpath -- \"$0\")\")/python\" \"$0\" \"$@\"\n"
      + "' '''\n"
      + string.Join('\n', lines.Skip(header));
  }
}
