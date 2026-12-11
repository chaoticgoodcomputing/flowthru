using System.Reflection;
using Flowthru.Tests.Kits;

namespace Flowthru.Core.Architecture.Tests;

/// <summary>
/// Every extension surface has a laws kit. A public interface that declares
/// a member is something an Extension Developer implements, and a kit (an
/// abstract <c>*Laws</c> class marked <see cref="LawsForAttribute"/>) states
/// what every implementation must do. The kits are the list of surfaces: this
/// test reads them and fails on an interface no kit names.
/// </summary>
/// <remarks>
/// An interface that declares no member of its own (a marker, or one that
/// only combines others) adds no obligation, so the kits of the interfaces
/// it combines cover it. An interface only Core implements is made internal
/// rather than given a kit.
/// </remarks>
[TestFixture]
public class LawsKitCoverageTests
{
  private const BindingFlags Declared =
    BindingFlags.DeclaredOnly
    | BindingFlags.Instance
    | BindingFlags.Static
    | BindingFlags.Public
    | BindingFlags.NonPublic;

  [Test]
  public void EveryPublicInterfaceWithObligations_HasALawsKit()
  {
    var covered = KitSurfaces().Select(s => s.Surface).ToHashSet();

    var missing = RuntimeSurface
      .PublicInterfaces()
      .Where(t => t.GetMembers(Declared).Length > 0)
      .Select(Definition)
      .Where(t => !covered.Contains(t))
      .Select(t => $"{t.FullName} ({t.Assembly.GetName().Name})")
      .OrderBy(s => s, StringComparer.Ordinal)
      .ToList();

    Assert.That(
      missing,
      Is.Empty,
      "Every public interface with members is an extension surface and needs a laws kit: "
        + "an abstract *Laws class marked [LawsFor(typeof(…))], in Flowthru.Tests.Kits for a "
        + "Core interface, or in the extension's mirror test project (referenced from "
        + "Flowthru.Core.Architecture.Tests) for an extension's own. If only its own assembly "
        + "implements it, make it internal instead:\n  "
        + string.Join("\n  ", missing)
    );
  }

  [Test]
  public void EveryLawsKit_NamesAPublicRuntimeType()
  {
    var runtime = RuntimeSurface.Assemblies().ToHashSet();

    var stale = KitSurfaces()
      .Where(s =>
        !runtime.Contains(s.Surface.Assembly)
        || !s.Surface.IsVisible
        || !(s.Surface.IsInterface || s.Surface.IsAbstract)
      )
      .Select(s => $"{s.Kit.FullName} → {s.Surface.FullName}")
      .OrderBy(s => s, StringComparer.Ordinal)
      .ToList();

    Assert.That(
      stale,
      Is.Empty,
      "A kit's [LawsFor] must name a public interface or abstract class of a runtime "
        + "assembly under src/:\n  "
        + string.Join("\n  ", stale)
    );
  }

  [Test]
  public void EveryLawsKit_IsAnAbstractLawsClass()
  {
    var misplaced = KitSurfaces()
      .Select(s => s.Kit)
      .Distinct()
      .Where(k =>
        !(k.IsAbstract || k.IsGenericTypeDefinition)
        || !k.Name.Split('`')[0].EndsWith("Laws", StringComparison.Ordinal)
      )
      .Select(k => k.FullName!)
      .OrderBy(s => s, StringComparer.Ordinal)
      .ToList();

    Assert.That(
      misplaced,
      Is.Empty,
      "[LawsFor] goes on a kit's *Laws class: an abstract base the implementations' tests "
        + "subclass, or a backend-matrix class generic over its backends:\n  "
        + string.Join("\n  ", misplaced)
    );
  }

  /// <summary>
  /// Every (kit, surface) pair in the test assemblies this project
  /// references: Flowthru.Tests.Kits and the extensions' mirror test
  /// projects that hold kits for an extension's own interfaces.
  /// </summary>
  private static IReadOnlyList<(Type Kit, Type Surface)> KitSurfaces()
  {
    var runtime = RuntimeSurface.RuntimeProjectNames();
    return Directory
      .GetFiles(AppContext.BaseDirectory, "Flowthru*.dll")
      .Select(Path.GetFileNameWithoutExtension)
      .Where(n =>
        !runtime.Contains(n!) && n != typeof(LawsKitCoverageTests).Assembly.GetName().Name
      )
      .Select(n => Assembly.Load(new AssemblyName(n!)))
      .SelectMany(RuntimeSurface.Types)
      .SelectMany(k =>
        k.GetCustomAttributes<LawsForAttribute>(inherit: false)
          .Select(a => (k, Definition(a.Surface)))
      )
      .ToList();
  }

  private static Type Definition(Type type) =>
    type.IsGenericType ? type.GetGenericTypeDefinition() : type;
}
