using System.Reflection;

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
    var offenders = RuntimeSurface
      .PublicInterfaces()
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

  /// <summary>
  /// The test helpers follow the same convention: the laws kits and the
  /// backend interfaces test suites implement. This scans the test assemblies
  /// this project references, which include <c>tests/helpers</c>' kits.
  /// </summary>
  [Test]
  public void TestHelperInterfaces_DeclareNoMemberWithABody()
  {
    var runtime = RuntimeSurface.RuntimeProjectNames();
    var helpers = Directory
      .GetFiles(AppContext.BaseDirectory, "Flowthru*.dll")
      .Select(Path.GetFileNameWithoutExtension)
      .Where(n =>
        !runtime.Contains(n!)
        && n != typeof(InterfaceObligationTests).Assembly.GetName().Name
        && (
          n!.EndsWith(".Tests", StringComparison.Ordinal)
          || n.StartsWith("Flowthru.Tests.", StringComparison.Ordinal)
        )
      )
      .Select(n => Assembly.Load(new AssemblyName(n!)))
      .ToList();
    Assert.That(helpers.Select(a => a.GetName().Name), Has.Member("Flowthru.Tests.Kits"));

    var offenders = helpers
      .SelectMany(RuntimeSurface.Types)
      .Where(t => t.IsInterface && t.IsVisible)
      .SelectMany(t => t.GetMembers(Declared).Where(HasBody).Select(m => Describe(t, m)))
      .OrderBy(s => s, StringComparer.Ordinal)
      .ToList();

    Assert.That(
      offenders,
      Is.Empty,
      "Test-helper interfaces carry obligations only too. Give each of these no body, and "
        + "implement it in every backend:\n  "
        + string.Join("\n  ", offenders)
    );
  }

  [Test]
  public void EveryRuntimeProjectUnderSrc_IsScanned()
  {
    var scanned = RuntimeSurface.Assemblies().Select(a => a.GetName().Name).ToHashSet();
    var missing = RuntimeSurface.RuntimeProjectNames().Where(n => !scanned.Contains(n)).ToList();

    Assert.That(
      missing,
      Is.Empty,
      "Reference these projects from Flowthru.Core.Architecture.Tests so their "
        + "public interfaces are checked: "
        + string.Join(", ", missing)
    );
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
}
