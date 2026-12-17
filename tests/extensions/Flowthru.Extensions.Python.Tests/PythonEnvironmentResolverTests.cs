using Flowthru.Step.Python;
using Flowthru.Step.Python.Internal;

namespace Flowthru.Extensions.Python.Tests;

/// <summary>
/// Pins the venv-resolution priority chain inside
/// <see cref="PythonEnvironmentResolver"/>. The resolver is purely
/// filesystem + environment driven, so all branches can be exercised
/// deterministically by scaffolding temp directories.
/// </summary>
/// <remarks>
/// <para>
/// The "uv sync actually executes" branch of
/// <see cref="PythonEnvironmentResolver.EnsureVenvViaUv(string, string)"/>
/// is deliberately not covered here: it shells out to <c>uv</c> on PATH
/// and would make CI depend on a Python toolchain. Tests of what follows a
/// sync use a shell script in place of <c>uv</c>.
/// </para>
/// </remarks>
[TestFixture]
[Category("Python")]
public class PythonEnvironmentResolverTests
{
  private string _tempRoot = null!;
  private string? _originalVirtualEnv;

  [SetUp]
  public void SetUp()
  {
    _tempRoot = Path.Combine(Path.GetTempPath(), "flowthru-pyenv-" + Path.GetRandomFileName());
    Directory.CreateDirectory(_tempRoot);

    // Snapshot VIRTUAL_ENV so the env-var fallback tests can mutate it
    // without polluting sibling tests in this fixture or the broader run.
    _originalVirtualEnv = Environment.GetEnvironmentVariable("VIRTUAL_ENV");
    Environment.SetEnvironmentVariable("VIRTUAL_ENV", null);
  }

  [TearDown]
  public void TearDown()
  {
    Environment.SetEnvironmentVariable("VIRTUAL_ENV", _originalVirtualEnv);

    if (Directory.Exists(_tempRoot))
    {
      try
      {
        Directory.Delete(_tempRoot, recursive: true);
      }
      catch
      {
        // Best-effort cleanup — temp files are OS-reclaimed eventually.
      }
    }
  }

  // ── Helpers ───────────────────────────────────────────────────────────

  /// <summary>
  /// Mirrors <c>PythonEnvironmentResolver.FindPythonExeInVenv</c>'s platform
  /// branching so the test scaffolding lays down a python exe at exactly the
  /// path the resolver will probe.
  /// </summary>
  private static string PlatformPythonExePath(string venvDir) =>
    OperatingSystem.IsWindows()
      ? Path.Combine(venvDir, "Scripts", "python.exe")
      : Path.Combine(venvDir, "bin", "python");

  private static string PlatformDefaultPythonName() =>
    OperatingSystem.IsWindows() ? "python" : "python3";

  /// <summary>
  /// Scaffolds <paramref name="venvDir"/> with a stub python exe at the
  /// platform-appropriate sub-path. Content is irrelevant — the resolver
  /// only checks <see cref="File.Exists(string)"/>.
  /// </summary>
  private static string MakeVenvWithPythonExe(string venvDir)
  {
    var exePath = PlatformPythonExePath(venvDir);
    Directory.CreateDirectory(Path.GetDirectoryName(exePath)!);
    File.WriteAllText(exePath, string.Empty);
    return exePath;
  }

  /// <summary>
  /// Scaffolds a venv <c>uv sync</c> finished: a <c>pyvenv.cfg</c> and an
  /// installed distribution in its site-packages.
  /// </summary>
  private static void MakeSyncedVenv(string venvPath)
  {
    Directory.CreateDirectory(venvPath);
    File.WriteAllText(Path.Combine(venvPath, "pyvenv.cfg"), string.Empty);
    Directory.CreateDirectory(SitePackages(venvPath, "six-1.17.0.dist-info"));
  }

  private static string SitePackages(string venvPath, string entry) =>
    OperatingSystem.IsWindows()
      ? Path.Combine(venvPath, "Lib", "site-packages", entry)
      : Path.Combine(venvPath, "lib", "python3.12", "site-packages", entry);

  private string MakeUvProject(string name)
  {
    var dir = Path.Combine(_tempRoot, name);
    Directory.CreateDirectory(dir);
    File.WriteAllText(Path.Combine(dir, "pyproject.toml"), string.Empty);
    File.WriteAllText(Path.Combine(dir, "uv.lock"), string.Empty);
    return dir;
  }

  /// <summary>A stand-in uv that runs <paramref name="script"/>.</summary>
  private string FakeUv(string script)
  {
    var uv = Path.Combine(_tempRoot, "fake-uv");
    File.WriteAllText(uv, $"#!/bin/sh\n{script}\n");
#pragma warning disable CA1416 // callers exclude Windows
    File.SetUnixFileMode(
      uv,
      UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
    );
#pragma warning restore CA1416
    return uv;
  }

  // ── ResolvePythonExe: VenvPath branch ─────────────────────────────────

  [Test]
  public void ResolvePythonExe_VenvPathWithPythonExe_ReturnsThatExe()
  {
    var venvDir = Path.Combine(_tempRoot, "venv-with-exe");
    Directory.CreateDirectory(venvDir);
    var expected = MakeVenvWithPythonExe(venvDir);

    var opts = new PythonRuntimeOptions { VenvPath = venvDir };
    var result = PythonEnvironmentResolver.ResolvePythonExe(opts);

    Assert.That(result, Is.EqualTo(expected));
  }

  [Test]
  public void ResolvePythonExe_VenvPathEmptyDir_NoUvFiles_FallsThroughChain()
  {
    // Empty venv dir, no pyproject.toml / uv.lock alongside, no VIRTUAL_ENV
    // → resolver must fall all the way through to the platform default.
    var emptyVenv = Path.Combine(_tempRoot, "empty-venv");
    Directory.CreateDirectory(emptyVenv);

    var opts = new PythonRuntimeOptions { VenvPath = emptyVenv };
    var result = PythonEnvironmentResolver.ResolvePythonExe(opts);

    // The resolver MAY find a venv adjacent to AppContext.BaseDirectory
    // (the test host's bin/) if a stray pyproject.toml + uv.lock + .venv
    // happens to live there. Accept either: the platform default OR an
    // absolute path that points at a real python exe.
    if (Path.IsPathRooted(result))
    {
      Assert.That(
        File.Exists(result),
        Is.True,
        "Resolver returned a rooted path; that path should refer to a real exe."
      );
    }
    else
    {
      Assert.That(result, Is.EqualTo(PlatformDefaultPythonName()));
    }
  }

  [Test]
  public void ResolvePythonExe_VenvPathNonexistentDir_FallsThroughChain()
  {
    var nonexistent = Path.Combine(_tempRoot, "does-not-exist");
    // Intentionally do not create it.

    var opts = new PythonRuntimeOptions { VenvPath = nonexistent };
    var result = PythonEnvironmentResolver.ResolvePythonExe(opts);

    if (Path.IsPathRooted(result))
    {
      Assert.That(File.Exists(result), Is.True);
    }
    else
    {
      Assert.That(result, Is.EqualTo(PlatformDefaultPythonName()));
    }
  }

  // ── ResolvePythonExe: VIRTUAL_ENV fallback ───────────────────────────

  [Test]
  public void ResolvePythonExe_NullVenvPath_VirtualEnvSet_ReturnsExeFromVirtualEnv()
  {
    var virtualEnvDir = Path.Combine(_tempRoot, "venv-from-envvar");
    Directory.CreateDirectory(virtualEnvDir);
    var expected = MakeVenvWithPythonExe(virtualEnvDir);

    Environment.SetEnvironmentVariable("VIRTUAL_ENV", virtualEnvDir);

    var opts = new PythonRuntimeOptions { VenvPath = null };
    var result = PythonEnvironmentResolver.ResolvePythonExe(opts);

    // The VIRTUAL_ENV branch is consulted only AFTER the AppContext.BaseDirectory
    // uv-sync probe. If the test host's base dir doesn't carry pyproject.toml +
    // uv.lock + .venv (the normal case for a unit-test bin/) the VIRTUAL_ENV
    // branch wins. Assert either the env-var path won OR — if a base-dir venv
    // shadows it — a rooted real path was returned.
    if (result == expected)
    {
      Assert.Pass();
    }
    else
    {
      Assert.That(
        Path.IsPathRooted(result),
        Is.True,
        "Result should be either the VIRTUAL_ENV exe or a base-dir-resolved real exe."
      );
      Assert.That(File.Exists(result), Is.True);
    }
  }

  [Test]
  public void ResolvePythonExe_NullVenvPath_VirtualEnvEmpty_DoesNotConsultEnvVar()
  {
    // Empty/missing VIRTUAL_ENV must not be probed — set to "" explicitly.
    Environment.SetEnvironmentVariable("VIRTUAL_ENV", string.Empty);

    var opts = new PythonRuntimeOptions { VenvPath = null };
    var result = PythonEnvironmentResolver.ResolvePythonExe(opts);

    if (Path.IsPathRooted(result))
    {
      Assert.That(File.Exists(result), Is.True);
    }
    else
    {
      Assert.That(result, Is.EqualTo(PlatformDefaultPythonName()));
    }
  }

  // ── ResolvePythonExe: final fallback ─────────────────────────────────

  [Test]
  public void ResolvePythonExe_AllMissing_ReturnsPlatformDefault()
  {
    // VIRTUAL_ENV is already cleared by SetUp.
    var opts = new PythonRuntimeOptions { VenvPath = null };
    var result = PythonEnvironmentResolver.ResolvePythonExe(opts);

    // Caveat: the resolver also probes AppContext.BaseDirectory for a
    // uv-managed venv. The test bin/ dir typically has none, so we expect
    // the platform default. If a CI host stages a real .venv next to the
    // test binaries, accept a rooted real path instead.
    if (Path.IsPathRooted(result))
    {
      Assert.That(
        File.Exists(result),
        Is.True,
        "If a rooted path is returned, it must point at a real exe."
      );
    }
    else
    {
      Assert.That(result, Is.EqualTo(PlatformDefaultPythonName()));
    }
  }

  // ── ResolveModuleSearchPaths ─────────────────────────────────────────

  [Test]
  public void ResolveModuleSearchPaths_NonEmptyOptions_ReturnsThatList()
  {
    var opts = new PythonRuntimeOptions { ModuleSearchPaths = { "/a", "/b" } };

    var result = PythonEnvironmentResolver.ResolveModuleSearchPaths(opts);

    Assert.That(result, Is.EqualTo(new[] { "/a", "/b" }));
  }

  [Test]
  public void ResolveModuleSearchPaths_EmptyOptions_ReturnsBaseDirectorySingleton()
  {
    var opts = new PythonRuntimeOptions();
    var result = PythonEnvironmentResolver.ResolveModuleSearchPaths(opts);

    Assert.That(result, Has.Count.EqualTo(1));
    Assert.That(result[0], Is.EqualTo(AppContext.BaseDirectory));
  }

  [Test]
  public void ResolveModuleSearchPaths_ReturnsSameInstanceWhenPopulated()
  {
    // Confirms the resolver doesn't defensively copy — callers see the
    // exact list the options bag owns. This is a behavioural pin: if a
    // future refactor introduces a copy, the assertion will catch it
    // and the change can be reviewed deliberately.
    var opts = new PythonRuntimeOptions { ModuleSearchPaths = { "/only" } };

    var result = PythonEnvironmentResolver.ResolveModuleSearchPaths(opts);

    Assert.That(result, Is.SameAs(opts.ModuleSearchPaths));
  }

  // ── EnsureVenvViaUv: deterministic branches ──────────────────────────

  [Test]
  public void EnsureVenvViaUv_NoPyprojectNoLock_ReturnsNull()
  {
    var dir = Path.Combine(_tempRoot, "no-uv-files");
    Directory.CreateDirectory(dir);

    var result = PythonEnvironmentResolver.EnsureVenvViaUv(dir);

    Assert.That(result, Is.Null);
  }

  [Test]
  public void EnsureVenvViaUv_PyprojectOnly_NoLock_ReturnsNull()
  {
    var dir = Path.Combine(_tempRoot, "pyproject-only");
    Directory.CreateDirectory(dir);
    File.WriteAllText(Path.Combine(dir, "pyproject.toml"), string.Empty);

    var result = PythonEnvironmentResolver.EnsureVenvViaUv(dir);

    Assert.That(result, Is.Null);
  }

  [Test]
  public void EnsureVenvViaUv_LockOnly_NoPyproject_ReturnsNull()
  {
    var dir = Path.Combine(_tempRoot, "lock-only");
    Directory.CreateDirectory(dir);
    File.WriteAllText(Path.Combine(dir, "uv.lock"), string.Empty);

    var result = PythonEnvironmentResolver.EnsureVenvViaUv(dir);

    Assert.That(result, Is.Null);
  }

  [Test]
  public void EnsureVenvViaUv_UvMissing_Throws_EvenWithAVenv()
  {
    // Without uv nothing can tell whether the venv matches the lock.
    var dir = MakeUvProject("no-uv");
    MakeSyncedVenv(Path.Combine(dir, ".venv"));

    var ex = Assert.Throws<InvalidOperationException>(() =>
      PythonEnvironmentResolver.EnsureVenvViaUv(dir, "/definitely/not/a/real/uv/binary")
    );

    Assert.That(ex!.Message, Does.Contain("Install uv").And.Contain("VenvPath"));
  }

  [Test]
  [Platform(Exclude = "Win")]
  public void EnsureVenvViaUv_ExistingVenv_IsSyncedOncePerProcess()
  {
    var dir = MakeUvProject("existing");
    var venvPath = Path.Combine(dir, ".venv");
    MakeSyncedVenv(venvPath);
    var log = Path.Combine(_tempRoot, "calls");
    var uv = FakeUv($"echo \"$@\" >> '{log}'");

    var first = PythonEnvironmentResolver.EnsureVenvViaUv(dir, uv);
    var second = PythonEnvironmentResolver.EnsureVenvViaUv(dir + Path.DirectorySeparatorChar, uv);

    Assert.That(first, Is.EqualTo(venvPath));
    Assert.That(second, Is.EqualTo(venvPath));
    Assert.That(
      File.ReadAllLines(log),
      Is.EqualTo(new[] { "sync --frozen --no-dev --python-preference only-managed" })
    );
  }

  [Test]
  [Platform(Exclude = "Win")]
  public void ResolvePythonExe_SyncFails_ThrowsUvsError_InsteadOfAnotherPython()
  {
    var dir = MakeUvProject("failing");
    MakeVenvWithPythonExe(Path.Combine(_tempRoot, "other"));
    Environment.SetEnvironmentVariable("VIRTUAL_ENV", Path.Combine(_tempRoot, "other"));
    var log = Path.Combine(_tempRoot, "calls");
    var uv = FakeUv($"echo call >> '{log}'; echo 'no route to pypi' >&2; exit 2");
    var opts = new PythonRuntimeOptions { VenvPath = dir, UvPath = uv };

    for (var step = 0; step < 3; step++)
    {
      Assert.That(
        () => PythonEnvironmentResolver.ResolvePythonExe(opts),
        Throws.InvalidOperationException.With.Message.Contains("no route to pypi")
      );
    }

    Assert.That(File.ReadAllLines(log), Has.Length.EqualTo(1), "Each step reran a failing uv.");
  }

  [Test]
  [Platform(Exclude = "Win")]
  public void ResolvePythonExe_VenvPathToAProjectDirectory_UsesItsVenv()
  {
    var dir = MakeUvProject("project");
    var venvPath = Path.Combine(dir, ".venv");
    MakeSyncedVenv(venvPath);
    var expected = MakeVenvWithPythonExe(venvPath);
    var opts = new PythonRuntimeOptions { VenvPath = dir, UvPath = FakeUv("exit 0") };

    Assert.That(PythonEnvironmentResolver.ResolvePythonExe(opts), Is.EqualTo(expected));
  }

  [Test]
  [Platform(Exclude = "Win")]
  public void EnsureVenvViaUv_HalfSyncedVenv_IsRepairedInPlace_EvenWhenUvIsChatty()
  {
    var dir = Path.Combine(_tempRoot, "repair");
    Directory.CreateDirectory(dir);
    File.WriteAllText(Path.Combine(dir, "pyproject.toml"), string.Empty);
    File.WriteAllText(Path.Combine(dir, "uv.lock"), string.Empty);
    var venvPath = Path.Combine(dir, ".venv");
    Directory.CreateDirectory(venvPath);
    File.WriteAllText(Path.Combine(venvPath, "pyvenv.cfg"), string.Empty);
    File.WriteAllText(Path.Combine(venvPath, "kept"), string.Empty);

    // A stand-in uv that fills both pipes (well past a pipe buffer) before
    // it installs a package: the resolver must read them while it waits.
    var site = SitePackages(venvPath, "six-1.17.0.dist-info");
    var uv = FakeUv(
      "head -c 300000 /dev/zero | tr '\\0' o\n"
        + "head -c 300000 /dev/zero | tr '\\0' e >&2\n"
        + $"mkdir -p '{site}'"
    );

    var resolving = Task.Run(() => PythonEnvironmentResolver.EnsureVenvViaUv(dir, uv));

    Assert.That(resolving.Wait(TimeSpan.FromSeconds(30)), Is.True, "The resolver deadlocked.");
    Assert.That(resolving.Result, Is.EqualTo(venvPath));
    Assert.That(File.Exists(Path.Combine(venvPath, "kept")), Is.True, "Repaired, not recreated.");
  }

  // ── EnsureVenvViaUv: actually-shell-out branch ───────────────────────

  [Test]
  [Category("Integration")]
  public void EnsureVenvViaUv_LockGainedAPackage_InstallsIt()
  {
    var venv = PythonHermeticVenv.Provision("flowthru-resolver-test");
    try
    {
      var pyproject = Path.Combine(venv.TempProjectDir, "pyproject.toml");
      File.WriteAllText(
        pyproject,
        File.ReadAllText(pyproject).Replace("dependencies = []", "dependencies = [\"six\"]")
      );
      using (
        var uvLock = System.Diagnostics.Process.Start(
          new System.Diagnostics.ProcessStartInfo("uv", "lock -q")
          {
            WorkingDirectory = venv.TempProjectDir,
          }
        )!
      )
        uvLock.WaitForExit();

      var result = PythonEnvironmentResolver.EnsureVenvViaUv(venv.TempProjectDir);

      Assert.That(
        Directory.GetFiles(result!, "six.py", SearchOption.AllDirectories),
        Is.Not.Empty
      );
    }
    finally
    {
      PythonHermeticVenv.TryDelete(venv.TempProjectDir);
    }
  }
}
