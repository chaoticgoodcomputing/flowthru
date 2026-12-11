using System.Reflection;
using System.Xml.Linq;

namespace Flowthru.Core.Architecture.Tests;

/// <summary>
/// Public interfaces are Flowthru's extension surface, and they carry
/// obligations only. A default interface member (an instance member with a
/// body, or an explicit implementation of a base interface's member) is a
/// convenience hidden on the surface: it belongs in an extension method, or
/// it's a real obligation and gets no body. Static members with a body are
/// conveniences too; static abstract members are obligations and stay.
/// </summary>
[TestFixture]
public class InterfaceObligationTests
{
  private const BindingFlags Declared =
    BindingFlags.DeclaredOnly
    | BindingFlags.Instance
    | BindingFlags.Static
    | BindingFlags.Public
    | BindingFlags.NonPublic;

  [Test]
  public void PublicInterfaces_DeclareNoMemberWithABody()
  {
    var offenders = FlowthruAssemblies()
      .SelectMany(PublicInterfaces)
      .SelectMany(t => t.GetMembers(Declared).Where(HasBody).Select(m => Describe(t, m)))
      .OrderBy(s => s, StringComparer.Ordinal)
      .ToList();

    Assert.That(
      offenders,
      Is.Empty,
      "Public interfaces carry obligations only. Move each of these to an extension "
        + "method, or make it a member without a body:\n  "
        + string.Join("\n  ", offenders)
    );
  }

  [Test]
  public void EveryRuntimeProjectUnderSrc_IsScanned()
  {
    var scanned = FlowthruAssemblies().Select(a => a.GetName().Name).ToHashSet();
    var missing = RuntimeProjectNames().Where(n => !scanned.Contains(n)).ToList();

    Assert.That(
      missing,
      Is.Empty,
      "Reference these projects from Flowthru.Core.Architecture.Tests so their "
        + "public interfaces are checked: "
        + string.Join(", ", missing)
    );
  }

  /// <summary>
  /// The assembly's public interfaces. An assembly can hold types whose base
  /// lives in a package that isn't deployed (Python's MSBuild task needs
  /// MSBuild), so types that fail to load are skipped: they aren't interfaces
  /// of Flowthru's own surface.
  /// </summary>
  private static IEnumerable<Type> PublicInterfaces(Assembly assembly)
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
    return types.OfType<Type>().Where(t => t.IsInterface && t.IsVisible);
  }

  private static bool HasBody(MemberInfo member) =>
    member switch
    {
      MethodInfo m => !m.IsAbstract,
      FieldInfo => true,
      ConstructorInfo => true,
      _ => false,
    };

  private static string Describe(Type type, MemberInfo member) =>
    $"{type.FullName}.{member.Name} ({type.Assembly.GetName().Name})";

  private static IReadOnlyList<Assembly> FlowthruAssemblies() =>
    Directory
      .GetFiles(AppContext.BaseDirectory, "Flowthru*.dll")
      .Select(Path.GetFileNameWithoutExtension)
      .Where(n => RuntimeProjectNames().Contains(n!))
      .Select(n => Assembly.Load(new AssemblyName(n!)))
      .ToList();

  /// <summary>
  /// Every project under <c>src/</c> that ships a library (not an analyzer,
  /// code-fix or source-generator assembly, and not the meta-package).
  /// </summary>
  private static IReadOnlySet<string> RuntimeProjectNames()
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

  private static string RepoRoot()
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
