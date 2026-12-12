using System.Reflection;
using Flowthru.Tests.Kits;

namespace Flowthru.Core.Architecture.Tests;

/// <summary>
/// Every extension surface has a laws kit. A public interface that declares
/// a member is something an Extension Developer implements, and a kit (an
/// abstract <c>*Laws</c> class marked <see cref="LawsForAttribute"/>) states
/// what every implementation must do. The kits are the list of surfaces: this
/// test reads them and fails on an interface no kit names. Every
/// implementation also runs the kits of its surfaces: a concrete laws subclass
/// in its mirror test project names it with <see cref="LawsSubjectAttribute"/>.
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
  /// Every implementation runs its kits: each concrete type under
  /// <c>src/</c> that implements a kit's surface has a subclass of that kit,
  /// in its mirror test project, naming it with
  /// <see cref="LawsSubjectAttribute"/>. A kit with no subclass for an
  /// implementation checks nothing about it.
  /// </summary>
  [Test]
  public void EveryImplementation_RunsTheKitsOfItsSurfaces()
  {
    var surfaces = KitSurfaces().Select(s => s.Surface).ToHashSet();
    var subclasses = LawsSubclasses();

    var missing = Implementations(surfaces)
      .Where(p => !Exemptions.ContainsKey((p.Implementation, p.Surface)))
      .Where(p => !subclasses.Any(l => l.Covers(p.Implementation, p.Surface)))
      .Select(p =>
        $"{Name(p.Implementation)} ({p.Implementation.Assembly.GetName().Name}) "
        + $"implements {Name(p.Surface)}: subclass its kit in {MirrorOf(p.Implementation)}"
      )
      .OrderBy(s => s, StringComparer.Ordinal)
      .ToList();

    Assert.That(
      missing,
      Is.Empty,
      "Every implementation of an extension surface runs that surface's laws kit: a "
        + "concrete *Laws subclass in the implementation's mirror test project, marked "
        + "[LawsSubject(typeof(TheImplementation))]. The mirror test project needs a "
        + "reference from Flowthru.Core.Architecture.Tests so this test sees it:\n  "
        + string.Join("\n  ", missing)
    );
  }

  /// <summary>
  /// An exemption names an implementation that still implements the surface
  /// and still has no subclass for it; otherwise it's stale and goes.
  /// </summary>
  [Test]
  public void EveryExemption_IsStillNeeded()
  {
    var surfaces = KitSurfaces().Select(s => s.Surface).ToHashSet();
    var subclasses = LawsSubclasses();
    var pairs = Implementations(surfaces).ToHashSet();

    var stale = Exemptions
      .Keys.Where(e =>
        !pairs.Contains(e) || subclasses.Any(l => l.Covers(e.Implementation, e.Surface))
      )
      .Select(e => $"{Name(e.Implementation)} → {Name(e.Surface)}")
      .OrderBy(s => s, StringComparer.Ordinal)
      .ToList();

    Assert.That(
      stale,
      Is.Empty,
      "These exemptions are covered now, or the type no longer implements the surface:\n  "
        + string.Join("\n  ", stale)
    );
  }

  /// <summary>
  /// Implementations that don't subclass a kit, each with the reason. Keep it
  /// short: a kit that can't be run against an implementation usually means
  /// the kit or the implementation needs changing.
  /// </summary>
  private static readonly IReadOnlyDictionary<
    (Type Implementation, Type Surface),
    string
  > Exemptions = new Dictionary<(Type, Type), string>();

  /// <summary>
  /// Every (implementation, surface) pair: a concrete type in a runtime
  /// assembly and each kit surface it implements or derives from.
  /// </summary>
  private static IEnumerable<(Type Implementation, Type Surface)> Implementations(
    IReadOnlySet<Type> surfaces
  ) =>
    RuntimeSurface
      .Assemblies()
      .SelectMany(RuntimeSurface.Types)
      .Where(IsImplementation)
      .SelectMany(t =>
        t.GetInterfaces()
          .Concat(BaseTypes(t))
          .Select(Definition)
          .Where(surfaces.Contains)
          .Distinct()
          .Select(s => (Definition(t), s))
      );

  private static bool IsImplementation(Type type) =>
    !type.IsAbstract
    && !type.IsInterface
    && (type.IsClass || type.IsValueType)
    && !IsCompilerGenerated(type);

  private static bool IsCompilerGenerated(Type type)
  {
    for (Type? t = type; t is not null; t = t.DeclaringType)
    {
      if (
        t.IsDefined(typeof(System.Runtime.CompilerServices.CompilerGeneratedAttribute), false)
        || t.Name.Contains('<', StringComparison.Ordinal)
      )
        return true;
    }
    return false;
  }

  /// <summary>The test project that mirrors an implementation's runtime project.</summary>
  private static string MirrorOf(Type implementation) =>
    $"{implementation.Assembly.GetName().Name}.Tests";

  /// <summary>
  /// A concrete subclass of one or more kits: the surfaces its kits cover,
  /// the implementations it names, and the test assembly it lives in.
  /// </summary>
  private sealed record LawsSubclass(
    string Assembly,
    IReadOnlySet<Type> Surfaces,
    IReadOnlyList<Type> Subjects
  )
  {
    /// <summary>
    /// Whether this subclass runs a kit for <paramref name="surface"/>
    /// against <paramref name="implementation"/>: it lives in the
    /// implementation's mirror test project and names the implementation,
    /// a type the implementation is nested in, or an abstract base of it.
    /// </summary>
    public bool Covers(Type implementation, Type surface) =>
      Assembly == MirrorOf(implementation)
      && Surfaces.Contains(surface)
      && Subjects.Any(s => Names(s, implementation));

    private static bool Names(Type subject, Type implementation)
    {
      for (Type? t = implementation; t is not null; t = t.DeclaringType)
      {
        if (Definition(t) == subject)
          return true;
      }
      return subject.IsAbstract && BaseTypes(implementation).Select(Definition).Contains(subject);
    }
  }

  /// <summary>
  /// Every concrete kit subclass in the test assemblies this project
  /// references.
  /// </summary>
  private static IReadOnlyList<LawsSubclass> LawsSubclasses() =>
    TestAssemblies()
      .SelectMany(RuntimeSurface.Types)
      .Where(t => t.IsClass && !t.IsAbstract && (!t.IsGenericTypeDefinition || IsBackendMatrix(t)))
      .Select(t => new LawsSubclass(
        t.Assembly.GetName().Name!,
        BaseTypes(t)
          .Prepend(t)
          .SelectMany(b => b.GetCustomAttributes<LawsForAttribute>(inherit: false))
          .Select(a => Definition(a.Surface))
          .ToHashSet(),
        t.GetCustomAttributes<LawsSubjectAttribute>(inherit: true)
          .Select(a => Definition(a.Implementation))
          .ToList()
      ))
      .Where(l => l.Surfaces.Count > 0)
      .ToList();

  /// <summary>
  /// A generic laws class NUnit closes over its backends
  /// (<c>[TestFixture(typeof(…))]</c>): it runs once per backend.
  /// </summary>
  private static bool IsBackendMatrix(Type type) =>
    type.GetCustomAttributes<TestFixtureAttribute>(inherit: false)
      .Any(f => f.TypeArgs.Length > 0 || f.Arguments.OfType<Type>().Any());

  private static IEnumerable<Type> BaseTypes(Type type)
  {
    for (var t = type.BaseType; t is not null; t = t.BaseType)
      yield return t;
  }

  private static string Name(Type type) => type.FullName ?? type.Name;

  /// <summary>
  /// Every (kit, surface) pair in the test assemblies this project
  /// references: Flowthru.Tests.Kits and the extensions' mirror test
  /// projects that hold kits for an extension's own interfaces.
  /// </summary>
  private static IReadOnlyList<(Type Kit, Type Surface)> KitSurfaces() =>
    TestAssemblies()
      .SelectMany(RuntimeSurface.Types)
      .SelectMany(k =>
        k.GetCustomAttributes<LawsForAttribute>(inherit: false)
          .Select(a => (k, Definition(a.Surface)))
      )
      .ToList();

  /// <summary>
  /// The test assemblies this project references: Flowthru.Tests.Kits and
  /// the mirror test projects.
  /// </summary>
  private static IEnumerable<Assembly> TestAssemblies()
  {
    var runtime = RuntimeSurface.RuntimeProjectNames();
    return Directory
      .GetFiles(AppContext.BaseDirectory, "Flowthru*.dll")
      .Select(Path.GetFileNameWithoutExtension)
      .Where(n =>
        !runtime.Contains(n!) && n != typeof(LawsKitCoverageTests).Assembly.GetName().Name
      )
      .Select(n => Assembly.Load(new AssemblyName(n!)));
  }

  private static Type Definition(Type type) =>
    type.IsGenericType ? type.GetGenericTypeDefinition() : type;
}
