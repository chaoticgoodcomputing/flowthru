using System.Reflection;
using System.Text.RegularExpressions;

namespace Flowthru.Tests.Kits.Validation;

/// <summary>
/// The laws an extension's error variants share, whichever phase they belong
/// to. <see cref="IExtensionPreFlightErrorLaws"/> and
/// <see cref="IExtensionRuntimeErrorLaws"/> bind them to their interface.
/// </summary>
internal static class ExtensionErrorLaws
{
  /// <summary>Every sampled variant has a message.</summary>
  public static void MessagesAreNonBlank(IReadOnlyList<(Type Type, string Message)> samples) =>
    Assert.That(
      samples.Where(s => string.IsNullOrWhiteSpace(s.Message)).Select(s => s.Type.Name),
      Is.Empty,
      "Every variant must describe the failure."
    );

  /// <summary>
  /// One category for the whole extension: a non-blank, lower-case token
  /// Core's classifier routes on.
  /// </summary>
  public static void OneCategoryPerExtension(IReadOnlyList<string> categories)
  {
    Assert.That(categories, Is.Not.Empty, "Supply one sample per variant.");
    Assert.That(
      categories.Distinct().Count(),
      Is.EqualTo(1),
      "Every variant of an extension shares one category."
    );
    var category = categories[0];
    Assert.That(
      category,
      Does.Match("^[a-z][a-z0-9.-]*$"),
      $"Category '{category}' should be a lower-case token."
    );
  }

  /// <summary>
  /// Each variant has its own code, in the phase's range (<paramref name="phaseDigit"/>)
  /// and in the extension's own namespace: bare <c>FT</c> is reserved for Core.
  /// </summary>
  public static void CodesAreDistinctAndNamespaced(
    IReadOnlyList<(Type Type, string Code)> samples,
    char phaseDigit
  )
  {
    var pattern = new Regex($"^FT[A-Z]+{phaseDigit}\\d{{3}}$");
    Assert.That(
      samples.Where(s => !pattern.IsMatch(s.Code)).Select(s => $"{s.Type.Name}: {s.Code}"),
      Is.Empty,
      $"Codes look like FT<EXT>{phaseDigit}nnn."
    );
    var byType = samples
      .GroupBy(s => s.Type)
      .Select(g => g.Select(s => s.Code).Distinct().ToList())
      .ToList();
    Assert.That(byType, Has.All.Count.EqualTo(1), "A variant's code doesn't depend on its data.");
    Assert.That(
      samples.Select(s => s.Code).Distinct().Count(),
      Is.EqualTo(samples.Select(s => s.Type).Distinct().Count()),
      "Each variant has its own code."
    );
  }

  /// <summary>
  /// Every concrete variant of the extension's error family is sampled, so a
  /// new variant can't skip these laws. The family is every concrete type in
  /// the samples' assembly assignable to the outermost base of the sampled
  /// types that still implements <paramref name="surface"/>.
  /// </summary>
  public static void EveryVariantIsSampled(IReadOnlyList<Type> sampled, Type surface)
  {
    Assert.That(sampled, Is.Not.Empty, "Supply one sample per variant.");
    var family = sampled[0];
    while (family.BaseType is { } parent && surface.IsAssignableFrom(parent))
      family = parent;
    var variants = LoadableTypes(family.Assembly)
      .Where(t => !t.IsAbstract && family.IsAssignableFrom(t))
      .Select(t => t.FullName!)
      .OrderBy(n => n, StringComparer.Ordinal);
    Assert.That(
      sampled.Select(t => t.FullName!).Distinct().OrderBy(n => n, StringComparer.Ordinal),
      Is.EquivalentTo(variants),
      $"Sample every variant of {family.Name}."
    );
  }

  // An extension assembly may reference build-time-only assemblies (an
  // analyzer's MSBuild task); its other types still load.
  private static IEnumerable<Type> LoadableTypes(Assembly assembly)
  {
    try
    {
      return assembly.GetTypes();
    }
    catch (ReflectionTypeLoadException e)
    {
      return e.Types.OfType<Type>();
    }
  }
}
