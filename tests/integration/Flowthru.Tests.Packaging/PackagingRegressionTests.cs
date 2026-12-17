using System.Diagnostics;
using System.Text;

namespace Flowthru.Tests.Packaging;

/// <summary>
/// Regression tests for the packaged Flowthru NuGet consumer path.
///
/// These tests do NOT reference Flowthru in-process. Each writes a small
/// consumer project to a hermetic temp directory, configures NuGet to
/// restore from the local dist/packages feed, and shells out to dotnet
/// build. The point is to exercise the exact code path an end user follows
/// when they `dotnet add package Flowthru` from a fresh project — the only
/// path that catches packaging regressions like "the source generator DLL
/// stopped shipping in 0.17.0".
///
/// Slow by design (~5–15s per test). Tagged [Category("Integration")] so the
/// fast `nx test` loop doesn't pay for it; runs under `tests:test:integration`.
/// </summary>
[TestFixture]
[Category("Integration")]
public class PackagingRegressionTests
{
  private static readonly string _workspaceRoot = FindWorkspaceRoot();
  private static readonly string _localFeed = Path.Combine(_workspaceRoot, "dist", "packages");

  /// <summary>
  /// The user's bug report (Flowthru 0.17.0–0.17.3): types annotated with
  /// `[FlowthruSchema]` failed to compile in downstream projects with CS0311
  /// because `Flowthru.Core.SourceGenerators.dll` was no longer shipped in
  /// the nupkg's `analyzers/dotnet/cs/` slot. This test reconstructs the
  /// exact minimal repro from the bug report and asserts it builds clean
  /// against the local feed.
  /// </summary>
  [Test]
  public async Task FlowthruSchema_OnDownstreamRecord_CompilesAgainstPackedMetaPackage()
  {
    using var sandbox = new ConsumerSandbox(TestContext.CurrentContext.Test);

    var version = sandbox.ResolveFlowthruVersionFromFeed();
    sandbox.WriteNuGetConfig();

    sandbox.WriteFile(
      "Repro.csproj",
      $"""
      <Project Sdk="Microsoft.NET.Sdk">
        <PropertyGroup>
          <TargetFramework>net10.0</TargetFramework>
          <ImplicitUsings>enable</ImplicitUsings>
          <Nullable>enable</Nullable>
        </PropertyGroup>
        <ItemGroup>
          <PackageReference Include="Flowthru" Version="{version}" />
        </ItemGroup>
      </Project>
      """
    );

    sandbox.WriteFile(
      "Program.cs",
      """
      using Flowthru.Data.Catalog;
      using Flowthru.Data.Schema;

      namespace Repro;

      [FlowthruSchema]
      public partial record AtlasPoint
      {
        [SerializedLabel("card_id")] public required Guid CardId { get; init; }
        [SerializedLabel("x")]       public required double X { get; init; }
        [SerializedLabel("y")]       public required double Y { get; init; }
      }

      public partial class Catalog : CatalogAbstract
      {
        public IItem<IEnumerable<AtlasPoint>> AtlasPoints =>
          Declare(Item.Of<IEnumerable<AtlasPoint>>("AtlasPoints")
            .Bind(b => b.Json().OnLocal(LocalRoot.Data).At("_03_Primary/Datasets/atlas-points.json")));
      }

      public class Program { public static void Main() { } }
      """
    );

    var result = await sandbox.RunDotnetAsync("build");

    Assert.That(
      result.ExitCode,
      Is.EqualTo(0),
      $"`dotnet build` against packed Flowthru {version} failed.\n"
        + $"Sandbox preserved at: {sandbox.Dir}\n\n"
        + $"stdout:\n{result.StdOut}\n\nstderr:\n{result.StdErr}"
    );
  }

  /// <summary>
  /// An example is sealed: its directory, copied out of the repo as it stands
  /// (no <c>dotnet new</c>), restores and runs. SpaceflightsStagingSchema uses
  /// an empty database that <c>ConnectionStrings__Spaceflights</c> names, or
  /// starts its own container.
  /// </summary>
  [TestCase("examples/advanced/FlowthruCoverage")]
  [TestCase("examples/advanced/MnistDistributed")]
  [TestCase("examples/advanced/RetailDataSplitFlow")]
  [TestCase("examples/advanced/SpaceflightsDistributed")]
  [TestCase("examples/advanced/SpaceflightsEnhanced")]
  [TestCase("examples/advanced/SpaceflightsGQL")]
  [TestCase("examples/advanced/SpaceflightsHybridCatalog")]
  [TestCase("examples/advanced/SpaceflightsNewTypes")]
  [TestCase("examples/advanced/SpaceflightsPythonEFCore")]
  [TestCase("examples/advanced/SpaceflightsStagingSchema", Category = "RequiresDocker")]
  [TestCase("examples/advanced/StreamingBulkLoad")]
  [TestCase("examples/advanced/WideTransformBenchmark")]
  [TestCase("examples/starter/Iris")]
  [TestCase("examples/starter/IrisFUnit")]
  [TestCase("examples/starter/IrisPython")]
  [TestCase("examples/starter/Minimal")]
  [TestCase("examples/starter/SimpleEffectsExample")]
  [TestCase("examples/starter/Spaceflights")]
  [TestCase("examples/starter/SpaceflightsDuckDB")]
  [TestCase("examples/starter/SpaceflightsEFCore")]
  [TestCase("examples/starter/SpaceflightsFUnit")]
  [TestCase("examples/starter/SpaceflightsPython")]
  public async Task Example_CopiedOutOfTheRepo_Runs(string example)
  {
    using var sandbox = new ConsumerSandbox(TestContext.CurrentContext.Test);
    sandbox.WriteNuGetConfig();
    var copy = CopyExample(example, sandbox);

    var result = await sandbox.RunDotnetAsync($"run --project src/{copy}", copy);

    Assert.That(
      result.ExitCode,
      Is.EqualTo(0),
      $"`dotnet run --project src/{copy}` in a copy of {example} failed.\n"
        + $"Sandbox preserved at: {sandbox.Dir}\n\n"
        + $"stdout:\n{result.StdOut}\n\nstderr:\n{result.StdErr}"
    );
  }

  /// <summary>
  /// <c>dotnet new</c> under another name gives a project that runs. The
  /// template engine replaces the starter's name inside files in lowercase
  /// too, but renames only files that match its case. So a path that contains
  /// the lowercase name (<c>01_Raw/iris.json</c> in Iris) stops matching its
  /// file, which a run under the starter's own name never shows.
  /// </summary>
  [TestCase("Iris")]
  [TestCase("IrisFUnit")]
  [TestCase("IrisPython")]
  [TestCase("Minimal")]
  [TestCase("SimpleEffectsExample")]
  [TestCase("Spaceflights")]
  [TestCase("SpaceflightsDuckDB")]
  [TestCase("SpaceflightsEFCore")]
  [TestCase("SpaceflightsFUnit")]
  [TestCase("SpaceflightsPython")]
  public async Task Starter_ScaffoldedUnderAnotherName_Runs(string starter)
  {
    using var sandbox = new ConsumerSandbox(TestContext.CurrentContext.Test);
    sandbox.WriteNuGetConfig();
    var version = sandbox.ResolveFlowthruVersionFromFeed();
    var package = Path.Combine(_localFeed, $"Flowthru.{version}.nupkg");

    await Succeeds($"new install \"{package}\"");
    await Succeeds($"new Flowthru.{starter} -n Renamed");
    await Succeeds("run --project src/Renamed", "Renamed");

    async Task Succeeds(string args, string directory = "")
    {
      var result = await sandbox.RunDotnetAsync(args, directory);
      Assert.That(
        result.ExitCode,
        Is.EqualTo(0),
        $"`dotnet {args}` for the {starter} starter failed.\n"
          + $"Sandbox preserved at: {sandbox.Dir}\n\n"
          + $"stdout:\n{result.StdOut}\n\nstderr:\n{result.StdErr}"
      );
    }
  }

  /// <summary>
  /// <c>dotnet publish</c> output has the Python steps, so it runs after their
  /// source is gone.
  /// </summary>
  [Test]
  public async Task PythonExample_Published_RunsWithoutTheStepSource()
  {
    using var sandbox = new ConsumerSandbox(TestContext.CurrentContext.Test);
    sandbox.WriteNuGetConfig();
    var copy = CopyExample("examples/starter/SpaceflightsPython", sandbox);
    var app = Path.Combine(sandbox.Dir, "app");

    var publish = await sandbox.RunDotnetAsync($"publish src/{copy} -c Release -o \"{app}\"", copy);
    Assert.That(publish.ExitCode, Is.EqualTo(0), publish.StdOut + publish.StdErr);
    foreach (var source in new[] { "Flows", "bin", "obj" })
      Directory.Delete(Path.Combine(sandbox.Dir, copy, "src", copy, source), recursive: true);

    // data/ stays where the example's catalog looks for it: the working directory.
    var result = await sandbox.RunDotnetAsync(
      $"\"{Path.Combine(app, "SpaceflightsPython.dll")}\"",
      copy
    );

    Assert.That(
      result.ExitCode,
      Is.EqualTo(0),
      $"The published app failed.\nSandbox preserved at: {sandbox.Dir}\n\n"
        + $"stdout:\n{result.StdOut}\n\nstderr:\n{result.StdErr}"
    );
  }

  /// <summary>
  /// With <c>FlowthruBundlePython</c> the publish directory carries its own
  /// Python: it runs where there is no uv, from a directory it wasn't built in.
  /// </summary>
  [Test]
  public async Task PythonExample_PublishedWithItsPython_RunsWithoutUv()
  {
    using var sandbox = new ConsumerSandbox(TestContext.CurrentContext.Test);
    sandbox.WriteNuGetConfig();
    var copy = CopyExample("examples/starter/SpaceflightsPython", sandbox);
    var built = Path.Combine(sandbox.Dir, "built");
    var deployed = Path.Combine(sandbox.Dir, "deployed");

    var publish = await sandbox.RunDotnetAsync(
      $"publish src/{copy} -c Release -p:FlowthruBundlePython=true -o \"{built}\"",
      copy
    );
    Assert.That(publish.ExitCode, Is.EqualTo(0), publish.StdOut + publish.StdErr);
    Directory.Move(built, deployed);

    var result = await sandbox.RunDotnetAsync(
      $"\"{Path.Combine(deployed, "SpaceflightsPython.dll")}\"",
      copy,
      withoutUv: true
    );

    Assert.That(
      result.ExitCode,
      Is.EqualTo(0),
      $"The published app failed.\nSandbox preserved at: {sandbox.Dir}\n\n"
        + $"stdout:\n{result.StdOut}\n\nstderr:\n{result.StdErr}"
    );
  }

  /// <summary>
  /// The packed targets type-check Python steps against the C# schemas. On CI a
  /// build that can't check them fails, instead of passing them unchecked.
  /// </summary>
  [Test]
  public async Task PythonExample_Build_ChecksItsStepsOrFailsOnCI()
  {
    using var sandbox = new ConsumerSandbox(TestContext.CurrentContext.Test);
    sandbox.WriteNuGetConfig();
    var copy = CopyExample("examples/starter/SpaceflightsPython", sandbox);
    var project = $"src/{copy}";
    const string onCI = "-p:ContinuousIntegrationBuild=true";

    var local = await sandbox.RunDotnetAsync($"build {project}", copy);
    Assert.That(local.ExitCode, Is.EqualTo(0), local.StdOut + local.StdErr);
    Assert.That(local.StdOut, Does.Contain("warning FTPY1503"));

    var unchecked_ = await sandbox.RunDotnetAsync($"build {project} {onCI}", copy);
    Assert.That(unchecked_.ExitCode, Is.Not.EqualTo(0));
    Assert.That(unchecked_.StdOut, Does.Contain("error FTPY1503"));

    var sync = await sandbox.RunAsync("uv", $"sync --frozen --project {project}", copy);
    Assert.That(sync.ExitCode, Is.EqualTo(0), sync.StdErr);
    var clean = await sandbox.RunDotnetAsync($"build {project} {onCI}", copy);
    Assert.That(clean.ExitCode, Is.EqualTo(0), clean.StdOut + clean.StdErr);
    Assert.That(clean.StdOut, Does.Not.Contain("FTPY1503"));

    var step = Path.Combine(
      sandbox.Dir,
      copy,
      "src",
      copy,
      "Flows/DataProcessing/Steps/preprocess_companies.py"
    );
    File.WriteAllText(
      step,
      File.ReadAllText(step).Replace("\"company_location\"", "\"company_locaton\"")
    );
    var misspelled = await sandbox.RunDotnetAsync($"build {project} {onCI}", copy);
    Assert.That(misspelled.ExitCode, Is.Not.EqualTo(0));
    Assert.That(misspelled.StdOut, Does.Match("preprocess_companies\\.py\\(\\d+.*error FTPY2010"));
  }

  /// <summary>
  /// The template package ships each starter's committable files and nothing a
  /// run generated. The skill files injected at pack time are the one addition.
  /// </summary>
  [Test]
  public void TemplatePackage_ShipsExactlyTheCommittableStarterFiles()
  {
    const string starters = "examples/starter/";
    var expected = CommittableFiles(starters)
      .Select(f => f[starters.Length..])
      .Where(f => f.Contains('/'))
      .ToHashSet();
    var names = expected.Select(f => f.Split('/')[0]).ToHashSet();

    var nupkg = Directory
      .GetFiles(_localFeed, "Flowthru.*.nupkg")
      .Where(f =>
        System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(f), @"^Flowthru\.\d+\.")
      )
      .OrderByDescending(File.GetLastWriteTimeUtc)
      .First();
    using var package = System.IO.Compression.ZipFile.OpenRead(nupkg);
    var packed = package
      .Entries.Select(e => Uri.UnescapeDataString(e.FullName))
      .Where(f => f.StartsWith("content/", StringComparison.Ordinal))
      .Select(f => f["content/".Length..])
      .Where(f => names.Contains(f.Split('/')[0]) && !f.Contains("/.agents/skills/flowthru/"))
      .ToHashSet();

    Assert.Multiple(() =>
    {
      Assert.That(packed.Except(expected), Is.Empty, $"generated files in {nupkg}");
      Assert.That(expected.Except(packed), Is.Empty, $"committed files missing from {nupkg}");
    });
  }

  /// <summary>Copies an example's committable files into the sandbox; returns the copy's directory name.</summary>
  private static string CopyExample(string example, ConsumerSandbox sandbox)
  {
    var copy = Path.GetFileName(example);
    foreach (var file in CommittableFiles(example))
    {
      var target = Path.Combine(sandbox.Dir, copy, Path.GetRelativePath(example, file));
      Directory.CreateDirectory(Path.GetDirectoryName(target)!);
      File.Copy(Path.Combine(_workspaceRoot, file), target);
    }
    return copy;
  }

  /// <summary>The files git tracks or would track under <paramref name="directory"/>, so no run output is copied.</summary>
  private static string[] CommittableFiles(string directory)
  {
    var psi = new ProcessStartInfo("git")
    {
      WorkingDirectory = _workspaceRoot,
      RedirectStandardOutput = true,
    };
    foreach (
      var arg in new[] { "ls-files", "--cached", "--others", "--exclude-standard", "--", directory }
    )
      psi.ArgumentList.Add(arg);
    using var git =
      Process.Start(psi) ?? throw new InvalidOperationException("Failed to start git");
    var files = git
      .StandardOutput.ReadToEnd()
      .Split('\n', StringSplitOptions.RemoveEmptyEntries)
      .Where(f => File.Exists(Path.Combine(_workspaceRoot, f)))
      .ToArray();
    git.WaitForExit();
    Assert.That(files, Is.Not.Empty, $"git lists no files under {directory}");
    return files;
  }

  private static string FindWorkspaceRoot()
  {
    var dir = TestContext.CurrentContext.TestDirectory;
    while (dir != null)
    {
      if (File.Exists(Path.Combine(dir, "nx.json")))
        return dir;
      dir = Directory.GetParent(dir)?.FullName;
    }
    throw new InvalidOperationException("Workspace root (nx.json) not found");
  }

  /// <summary>
  /// One hermetic consumer build per test: scratch directory under
  /// <c>{tempPath}/flowthru-pkg-tests/{testName}-{guid}</c>, isolated
  /// DOTNET_CLI_HOME and NuGet globalPackagesFolder so the test never
  /// touches the developer's global state and parallel test runs can't
  /// collide. Preserved on failure for post-mortem; deleted on success.
  /// </summary>
  private sealed class ConsumerSandbox : IDisposable
  {
    public string Dir { get; }
    private readonly string _packagesDir;
    private readonly string _dotnetHome;
    private bool _success;

    public ConsumerSandbox(TestContext.TestAdapter test)
    {
      var slug = string.Concat(test.Name.Where(c => char.IsLetterOrDigit(c) || c == '_'))
        .Substring(0, Math.Min(40, test.Name.Length));
      Dir = Path.Combine(
        Path.GetTempPath(),
        "flowthru-pkg-tests",
        $"{slug}-{Guid.NewGuid():N}"[..Math.Min(64, slug.Length + 33)]
      );
      _packagesDir = Path.Combine(Dir, ".nuget-packages");
      _dotnetHome = Path.Combine(Dir, ".dotnet-home");
      Directory.CreateDirectory(Dir);
      Directory.CreateDirectory(_packagesDir);
      Directory.CreateDirectory(_dotnetHome);
    }

    public void WriteFile(string relativePath, string content)
    {
      var full = Path.Combine(Dir, relativePath);
      Directory.CreateDirectory(Path.GetDirectoryName(full)!);
      File.WriteAllText(full, content);
    }

    public void WriteNuGetConfig()
    {
      WriteFile(
        "NuGet.Config",
        $"""
        <?xml version="1.0" encoding="utf-8"?>
        <configuration>
          <config>
            <add key="globalPackagesFolder" value="{_packagesDir}" />
          </config>
          <packageSources>
            <clear />
            <add key="local-flowthru" value="{_localFeed}" />
            <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
          </packageSources>
          <packageSourceMapping>
            <packageSource key="local-flowthru">
              <package pattern="Flowthru*" />
            </packageSource>
            <packageSource key="nuget.org">
              <package pattern="*" />
            </packageSource>
          </packageSourceMapping>
        </configuration>
        """
      );
    }

    /// <summary>
    /// Returns the version stamp of the <c>Flowthru</c> meta-package nupkg in
    /// the local feed. If none is present the suite has been misconfigured —
    /// project.json's <c>dependsOn</c> names the packages to pack, so NX
    /// should have ensured an up-to-date pack before this test runs.
    /// </summary>
    public string ResolveFlowthruVersionFromFeed()
    {
      if (!Directory.Exists(_localFeed))
      {
        throw new InvalidOperationException(
          $"Local feed '{_localFeed}' does not exist. "
            + "Run `nx run flowthru:pack` (or `nx test flowthru.tests.packaging` "
            + "which packs it first) to populate it."
        );
      }
      var matches = Directory
        .GetFiles(_localFeed, "Flowthru.*.nupkg")
        // An older version can be left over from an earlier pack.
        .OrderByDescending(File.GetLastWriteTimeUtc)
        .Select(Path.GetFileName)
        .Where(n =>
          n != null
          && System.Text.RegularExpressions.Regex.IsMatch(n, @"^Flowthru\.\d+\.\d+\.\d+.*\.nupkg$")
        )
        .ToList();
      if (matches.Count == 0)
      {
        throw new InvalidOperationException(
          $"No Flowthru.<version>.nupkg found under {_localFeed}. "
            + "Run `nx run flowthru:pack` to populate it."
        );
      }
      // Filenames look like `Flowthru.0.17.2.nupkg` (or `Flowthru.0.17.2-preview.X.nupkg`).
      var first = matches[0]!;
      var stripped = first.Substring("Flowthru.".Length);
      stripped = stripped.Substring(0, stripped.Length - ".nupkg".Length);
      return stripped;
    }

    public Task<DotnetResult> RunDotnetAsync(
      string args,
      string directory = "",
      bool withoutUv = false
    ) => RunAsync("dotnet", args, directory, withoutUv);

    public async Task<DotnetResult> RunAsync(
      string program,
      string args,
      string directory = "",
      bool withoutUv = false
    )
    {
      var psi = new ProcessStartInfo
      {
        FileName = program,
        Arguments = args,
        WorkingDirectory = Path.Combine(Dir, directory),
        RedirectStandardOutput = true,
        RedirectStandardError = true,
        UseShellExecute = false,
        CreateNoWindow = true,
      };
      psi.Environment["DOTNET_CLI_HOME"] = _dotnetHome;
      psi.Environment["DOTNET_NOLOGO"] = "1";
      // The sandbox is a user's machine, wherever this suite runs.
      psi.Environment.Remove("CI");
      psi.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
      // SimpleEffectsExample: the local clock instead of timeapi.io.
      psi.Environment["RemoteTime__Source"] = "SystemClock";
      // SpaceflightsHybridCatalog reads a connection string of the same name.
      if (directory != "SpaceflightsStagingSchema")
      {
        psi.Environment.Remove("ConnectionStrings__Spaceflights");
      }

      if (withoutUv)
      {
        var uv = OperatingSystem.IsWindows() ? "uv.exe" : "uv";
        psi.Environment["PATH"] = string.Join(
          Path.PathSeparator,
          (Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
            .Split(Path.PathSeparator)
            .Where(d => !File.Exists(Path.Combine(d, uv)))
        );
      }

      using var p =
        Process.Start(psi) ?? throw new InvalidOperationException($"Failed to start {program}");
      var stdOut = new StringBuilder();
      var stdErr = new StringBuilder();
      p.OutputDataReceived += (_, e) =>
      {
        if (e.Data != null)
          stdOut.AppendLine(e.Data);
      };
      p.ErrorDataReceived += (_, e) =>
      {
        if (e.Data != null)
          stdErr.AppendLine(e.Data);
      };
      p.BeginOutputReadLine();
      p.BeginErrorReadLine();
      await p.WaitForExitAsync();

      var result = new DotnetResult(p.ExitCode, stdOut.ToString(), stdErr.ToString());
      // The last command decides: a test can run several.
      _success = result.ExitCode == 0;
      return result;
    }

    public void Dispose()
    {
      // Preserve the sandbox on failure so the assertion message's path
      // resolves to something inspectable. Clean up on success.
      if (_success)
      {
        try
        {
          Directory.Delete(Dir, recursive: true);
        }
        catch
        { /* best-effort */
        }
      }
    }
  }

  private readonly record struct DotnetResult(int ExitCode, string StdOut, string StdErr);
}
