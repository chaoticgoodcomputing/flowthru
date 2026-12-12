using System.Reflection;
using System.Xml.Linq;

namespace Flowthru.Core.Architecture.Tests;

/// <summary>
/// The runtime assemblies under <c>src/</c> and their public interfaces: what
/// an Extension Developer can implement.
/// </summary>
internal static class RuntimeSurface
{
  /// <summary>
  /// Every runtime assembly under <c>src/</c> this project references (see
  /// <see cref="RuntimeProjectNames"/>).
  /// </summary>
  public static IReadOnlyList<Assembly> Assemblies() =>
    Directory
      .GetFiles(AppContext.BaseDirectory, "Flowthru*.dll")
      .Select(Path.GetFileNameWithoutExtension)
      .Where(n => RuntimeProjectNames().Contains(n!))
      .Select(n => Assembly.Load(new AssemblyName(n!)))
      .ToList();

  /// <summary>Every public interface of every runtime assembly.</summary>
  public static IEnumerable<Type> PublicInterfaces() =>
    Assemblies().SelectMany(Types).Where(t => t.IsInterface && t.IsVisible);

  /// <summary>
  /// The assembly's types. An assembly can hold types whose base lives in a
  /// package that isn't deployed (Python's MSBuild task needs MSBuild), so
  /// types that fail to load are skipped: they aren't part of Flowthru's own
  /// surface.
  /// </summary>
  public static IEnumerable<Type> Types(Assembly assembly)
  {
    Type?[] types;
    try
    {
      types = assembly.GetTypes();
    }
    catch (ReflectionTypeLoadException e)
    {
      types = e.Types;
    }
    return types.OfType<Type>();
  }

  /// <summary>
  /// Every project under <c>src/</c> that ships a library (not an analyzer,
  /// code-fix or source-generator assembly, and not the meta-package).
  /// </summary>
  public static IReadOnlySet<string> RuntimeProjectNames()
  {
    var src = Path.Combine(RepoRoot(), "src");
    return Directory
      .GetFiles(src, "*.csproj", SearchOption.AllDirectories)
      .Where(p => !p.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
      .Where(IsRuntimeLibrary)
      .Select(Path.GetFileNameWithoutExtension)
      .ToHashSet()!;
  }

  private static bool IsRuntimeLibrary(string csproj)
  {
    var name = Path.GetFileNameWithoutExtension(csproj);
    if (
      name.EndsWith(".SourceGenerators", StringComparison.Ordinal)
      || name.EndsWith(".CodeFixes", StringComparison.Ordinal)
    )
    {
      return false;
    }
    var project = XDocument.Load(csproj);
    var isAnalyzer = project
      .Descendants("IsRoslynComponent")
      .Any(e => string.Equals(e.Value.Trim(), "true", StringComparison.OrdinalIgnoreCase));
    var isMetaPackage = !Directory
      .EnumerateFiles(Path.GetDirectoryName(csproj)!, "*.cs", SearchOption.AllDirectories)
      .Any(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"));
    return !isAnalyzer && !isMetaPackage && name.StartsWith("Flowthru", StringComparison.Ordinal);
  }

  /// <summary>The repository root (the directory holding <c>Flowthru.slnx</c>).</summary>
  public static string RepoRoot()
  {
    for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
    {
      if (File.Exists(Path.Combine(dir.FullName, "Flowthru.slnx")))
      {
        return dir.FullName;
      }
    }
    throw new InvalidOperationException(
      $"No Flowthru.slnx above {AppContext.BaseDirectory}; run the tests from the repository."
    );
  }
}
