using System.Diagnostics;
using System.Text;

namespace Flowthru.Tests;

/// <summary>
/// The <c>Flowthru</c> meta-package brings Flowthru's analyzers to a project
/// that references it as a package.
/// </summary>
/// <remarks>
/// The meta-package and the Flowthru packages it depends on are packed from
/// their built output into a scratch feed, under a version no other build
/// uses. A project outside the repository, which none of the repository's
/// build files reach, references only <c>Flowthru</c> from that feed and
/// declares a schema that isn't <c>partial</c>. FT1001 in its build output
/// means the analyzers reached it through the packages alone:
/// <c>Flowthru.Core</c> ships them in its <c>analyzers/</c> folder, and the
/// meta-package brings <c>Flowthru.Core</c> in. Third-party packages come
/// from the local NuGet cache, used as a fallback folder, so nothing is
/// written to it.
/// </remarks>
[TestFixture]
[Category("Integration")]
[NonParallelizable]
public class MetaPackageTests
{
  private static readonly string[] _packed =
  [
    "src/core/Flowthru/Flowthru.csproj",
    "src/core/Flowthru.Core/Flowthru.Core.csproj",
    "src/extensions/Flowthru.Extensions.Csv/Flowthru.Extensions.Csv.csproj",
    "src/extensions/Flowthru.Extensions.Parquet/Flowthru.Extensions.Parquet.csproj",
    "src/extensions/Flowthru.Extensions.Excel/Flowthru.Extensions.Excel.csproj",
    "src/extensions/Flowthru.Extensions.Metadata.Json/Flowthru.Extensions.Metadata.Json.csproj",
    "src/extensions/Flowthru.Extensions.Metadata.Mermaid/Flowthru.Extensions.Metadata.Mermaid.csproj",
  ];

#if DEBUG
  private const string Configuration = "Debug";
#else
  private const string Configuration = "Release";
#endif

  [Test]
  public async Task AProjectReferencingTheMetaPackage_GetsFlowthrusAnalyzers()
  {
    using var scratch = new Scratch();
    var version = $"0.0.0-wiring-{Guid.NewGuid():N}";

    var pack = await scratch.PackAsync(version);
    Assert.That(pack.ExitCode, Is.Zero, $"Packing failed; scratch kept at {scratch.Dir}\n{pack}");

    scratch.WriteConsumer(
      version,
      """
      using Flowthru.Data.Schema;

      namespace Consumer;

      [FlowthruSchema]
      public record Company
      {
        public string Name { get; init; } = "";
      }
      """
    );
    var build = await scratch.DotnetAsync(scratch.ConsumerDir, "build");

    Assert.That(
      build.Output,
      Does.Contain("error FT1001"),
      $"The consumer's build didn't run Flowthru's analyzers; scratch kept at {scratch.Dir}\n{build}"
    );
    scratch.Succeeded = true;
  }

  /// <summary>
  /// A scratch directory holding the feed, the consumer and its package
  /// folder. Kept when a test fails, for inspection; removed otherwise.
  /// </summary>
  private sealed class Scratch : IDisposable
  {
    public string Dir { get; } =
      Path.Combine(Path.GetTempPath(), $"flowthru-meta-package-{Guid.NewGuid():N}");

    public string ConsumerDir => Path.Combine(Dir, "consumer");

    private string Feed => Path.Combine(Dir, "feed");

    public bool Succeeded { get; set; }

    public Scratch() => Directory.CreateDirectory(ConsumerDir);

    /// <summary>
    /// Packs the meta-package and its Flowthru dependencies at
    /// <paramref name="version"/> without building them again, so the
    /// repository's build output is read, never rewritten.
    /// </summary>
    public Task<Result> PackAsync(string version)
    {
      var root = WorkspaceRoot();
      var projects = string.Concat(
        _packed.Select(p => $"""    <Packed Include="{Path.Combine(root, p)}" />{"\n"}""")
      );
      var properties = string.Join(
        ';',
        $"Configuration={Configuration}",
        $"Version={version}",
        "NoBuild=true",
        $"PackageOutputPath={Feed}/",
        $"NuspecOutputPath={Path.Combine(Dir, "nuspec")}/"
      );
      File.WriteAllText(
        Path.Combine(Dir, "pack.proj"),
        $"""
        <Project>
          <ItemGroup>
        {projects}  </ItemGroup>
          <Target Name="PackAll">
            <MSBuild Projects="@(Packed)" Targets="Pack" BuildInParallel="true" Properties="{properties}" />
          </Target>
        </Project>
        """
      );
      return DotnetAsync(Dir, "msbuild", "pack.proj", "-t:PackAll");
    }

    public void WriteConsumer(string version, string source)
    {
      var userPackages =
        Environment.GetEnvironmentVariable("NUGET_PACKAGES")
        ?? Path.Combine(
          Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
          ".nuget",
          "packages"
        );
      File.WriteAllText(
        Path.Combine(ConsumerDir, "NuGet.Config"),
        $"""
        <?xml version="1.0" encoding="utf-8"?>
        <configuration>
          <config>
            <add key="globalPackagesFolder" value="{Path.Combine(Dir, "packages")}" />
          </config>
          <fallbackPackageFolders>
            <clear />
            <add key="local-cache" value="{userPackages}" />
          </fallbackPackageFolders>
          <packageSources>
            <clear />
            <add key="scratch" value="{Feed}" />
            <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
          </packageSources>
          <packageSourceMapping>
            <packageSource key="scratch">
              <package pattern="Flowthru" />
              <package pattern="Flowthru.*" />
            </packageSource>
            <packageSource key="nuget.org">
              <package pattern="*" />
            </packageSource>
          </packageSourceMapping>
        </configuration>
        """
      );
      File.WriteAllText(
        Path.Combine(ConsumerDir, "Consumer.csproj"),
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
      File.WriteAllText(Path.Combine(ConsumerDir, "Company.cs"), source);
    }

    /// <summary>
    /// Runs <c>dotnet</c> in <paramref name="workingDirectory"/> with no build
    /// servers left behind and none of the test host's MSBuild settings.
    /// </summary>
    public async Task<Result> DotnetAsync(string workingDirectory, params string[] args)
    {
      var psi = new ProcessStartInfo("dotnet")
      {
        WorkingDirectory = workingDirectory,
        RedirectStandardOutput = true,
        RedirectStandardError = true,
        UseShellExecute = false,
      };
      foreach (var arg in args)
        psi.ArgumentList.Add(arg);
      psi.ArgumentList.Add("-nodeReuse:false");
      psi.ArgumentList.Add("-p:UseSharedCompilation=false");
      foreach (var key in psi.Environment.Keys.ToList())
        if (key.StartsWith("MSBUILD", StringComparison.OrdinalIgnoreCase))
          psi.Environment.Remove(key);
      psi.Environment["DOTNET_CLI_HOME"] = Path.Combine(Dir, "dotnet-home");
      psi.Environment["DOTNET_NOLOGO"] = "1";
      psi.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";

      using var process = Process.Start(psi)!;
      var output = new StringBuilder();
      process.OutputDataReceived += (_, e) => Append(output, e.Data);
      process.ErrorDataReceived += (_, e) => Append(output, e.Data);
      process.BeginOutputReadLine();
      process.BeginErrorReadLine();
      using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(5));
      try
      {
        await process.WaitForExitAsync(timeout.Token);
      }
      catch (OperationCanceledException)
      {
        process.Kill(entireProcessTree: true);
        throw new TimeoutException($"dotnet {string.Join(' ', args)} ran past five minutes.");
      }
      return new Result(process.ExitCode, output.ToString());
    }

    private static void Append(StringBuilder output, string? line)
    {
      if (line is null)
        return;
      lock (output)
        output.AppendLine(line);
    }

    private static string WorkspaceRoot()
    {
      for (
        var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        dir is not null;
        dir = dir.Parent
      )
        if (File.Exists(Path.Combine(dir.FullName, "nx.json")))
          return dir.FullName;
      throw new InvalidOperationException("No nx.json above the test directory.");
    }

    public void Dispose()
    {
      if (!Succeeded)
        return;
      try
      {
        Directory.Delete(Dir, recursive: true);
      }
      catch (IOException) { }
    }
  }

  private sealed record Result(int ExitCode, string Output)
  {
    public override string ToString() => $"exit code {ExitCode}\n{Output}";
  }
}
