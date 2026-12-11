using Flowthru.Data.Catalog;

namespace Flowthru.Tests.Kits.Catalog;

/// <summary>
/// Shared laws every <see cref="IBinding{T}"/> description must satisfy:
/// its <see cref="IBinding{T}.Values"/> round-trip through
/// <see cref="IBinding{T}.WithValues"/>, unknown keys are ignored, and
/// constructing and inspecting it does no I/O. A two-half binding
/// (<see cref="IBinding{T, TFormat, TMedium}"/>) also keeps its halves
/// through <c>WithValues</c>, and its values are its halves' values.
/// </summary>
/// <remarks>
/// <para>
/// A subclass builds the description it tests with
/// <see cref="CreateBinding"/>. A file or URI binding should point somewhere
/// under <see cref="Scratch"/> that doesn't exist yet: the no-I/O law fails if
/// anything appears there.
/// </para>
/// <para>
/// A binding with configurable options overrides <see cref="ChangedValues"/>
/// with values that differ from its defaults, so the round-trip law covers
/// parsing them back.
/// </para>
/// </remarks>
/// <typeparam name="T">The item's container type.</typeparam>
[LawsFor(typeof(IBinding<>))]
[LawsFor(typeof(IBinding<,,>))]
public abstract class IBindingLaws<T>
  where T : notnull
{
  /// <summary>
  /// An empty directory, fresh per test, that the description may name but
  /// must not touch.
  /// </summary>
  protected string Scratch { get; private set; } = null!;

  [SetUp]
  public void CreateScratch()
  {
    Scratch = Path.Combine(Path.GetTempPath(), $"flowthru-binding-laws-{Guid.NewGuid():N}");
    Directory.CreateDirectory(Scratch);
  }

  [TearDown]
  public void DeleteScratch()
  {
    if (Directory.Exists(Scratch))
      Directory.Delete(Scratch, recursive: true);
  }

  /// <summary>Build the description under test. Called once per law.</summary>
  protected abstract IBinding<T> CreateBinding();

  /// <summary>
  /// Values, keyed by configuration key, that differ from what
  /// <see cref="CreateBinding"/>'s description holds. Defaults to none, for a
  /// description with no options.
  /// </summary>
  protected virtual IReadOnlyDictionary<string, string> ChangedValues() =>
    new Dictionary<string, string>();

  // ── Round-trip laws ───────────────────────────────────────────────────

  /// <summary>Re-valuing a description with its own values changes nothing.</summary>
  [Test]
  public void WithItsOwnValuesLaw()
  {
    var binding = CreateBinding();

    var revalued = binding.WithValues(binding.Values);

    Assert.That(revalued.Values, Is.EquivalentTo(binding.Values));
    Assert.That(revalued.Format, Is.EqualTo(binding.Format));
    Assert.That(revalued.Traits, Is.EqualTo(binding.Traits));
  }

  /// <summary>
  /// <see cref="IBinding{T}.WithValues"/> then <see cref="IBinding{T}.Values"/>
  /// gives back the values passed in: every configurable value round-trips.
  /// </summary>
  [Test]
  public void WithValuesRoundTripsValuesLaw()
  {
    var binding = CreateBinding();
    var expected = new Dictionary<string, string>(binding.Values);
    foreach (var (key, value) in ChangedValues())
      expected[key] = value;

    var revalued = binding.WithValues(expected);

    Assert.That(revalued.Values, Is.EquivalentTo(expected));
    Assert.That(revalued.WithValues(revalued.Values).Values, Is.EquivalentTo(expected));
  }

  /// <summary>A key the description doesn't know is ignored, not an error.</summary>
  [Test]
  public void WithValuesIgnoresUnknownKeysLaw()
  {
    var binding = CreateBinding();
    var values = new Dictionary<string, string>(binding.Values)
    {
      ["NoSuchBindingOption"] = "ignored",
    };

    var revalued = binding.WithValues(values);

    Assert.That(revalued.Values, Is.EquivalentTo(binding.Values));
  }

  // ── Resource-check law ────────────────────────────────────────────────

  /// <summary>
  /// Every resource check the description contributes is on a service it
  /// lists in <see cref="IBinding{T}.ServiceDependencies"/>.
  /// Resource checks are matched to the items they affect by those services,
  /// so a check on an unlisted service could never reach its items.
  /// <c>Declare(…)</c> also throws at run time as a backstop.
  /// </summary>
  [Test]
  public void ResourceChecksNameDeclaredServicesLaw()
  {
    var binding = CreateBinding();
    var declared = binding.ServiceDependencies;

    var undeclared = binding
      .ResourceChecks.Where(c => !declared.Contains(c.Resource))
      .Select(c => $"\"{c.Label}\" on {c.Resource.DisplayName}")
      .ToList();

    Assert.That(
      undeclared,
      Is.Empty,
      "Every resource check must be on a service listed in ServiceDependencies."
    );
  }

  // ── No-I/O law ────────────────────────────────────────────────────────

  /// <summary>
  /// Constructing, inspecting and re-valuing a description does no I/O
  /// (a binding's core invariant): nothing it names is created, and nothing
  /// throws because what it names doesn't exist yet.
  /// </summary>
  [Test]
  public void ConstructionAndInspectionDoNoIOLaw()
  {
    var binding = CreateBinding();

    _ = binding.Format;
    _ = binding.Values.ToList();
    _ = binding.ServiceDependencies.ToList();
    _ = binding.ResourceChecks.ToList();
    _ = binding.StructuralChecks;
    _ = binding.Traits;
    var revalued = binding.WithValues(binding.Values);
    _ = revalued.Values.ToList();

    Assert.That(
      Directory.EnumerateFileSystemEntries(Scratch),
      Is.Empty,
      "Construction and inspection must not create anything the description names."
    );
  }

  // ── Two-half laws ─────────────────────────────────────────────────────

  /// <summary>
  /// The binding as a two-half binding, or <c>null</c> when it implements
  /// only <see cref="IBinding{T}"/>. The halves are reference types, so the
  /// covariant view reads any binding's halves without knowing their types.
  /// </summary>
  private static IBinding<T, object, object>? Halves(IBinding<T> binding) =>
    binding as IBinding<T, object, object>;

  private static IBinding<T, object, object> TwoHalf(IBinding<T> binding) =>
    Halves(binding)
    ?? throw new SuccessException(
      $"{binding.GetType().Name} implements only IBinding<T>; the two-half laws don't apply."
    );

  /// <summary>
  /// A two-half binding has both halves, and reading them twice gives the
  /// same halves: capability opt-ins type-test them, and Core reads them
  /// again when it builds the item's capabilities.
  /// </summary>
  [Test]
  public void HalvesArePresentAndStableLaw()
  {
    var halves = TwoHalf(CreateBinding());

    Assert.That(halves.FormatPart, Is.Not.Null, "FormatPart must not be null.");
    Assert.That(halves.MediumPart, Is.Not.Null, "MediumPart must not be null.");
    Assert.That(halves.FormatPart, Is.EqualTo(halves.FormatPart), "FormatPart must be stable.");
    Assert.That(halves.MediumPart, Is.EqualTo(halves.MediumPart), "MediumPart must be stable.");
  }

  /// <summary>
  /// <c>WithValues</c> changes a binding's values, never its type: the typed
  /// <see cref="IBinding{T, TFormat, TMedium}.WithValues"/> keeps both halves'
  /// types (so capabilities fixed in code survive configuration), and agrees
  /// with the untyped <see cref="IBinding{T}.WithValues"/>.
  /// </summary>
  [Test]
  public void WithValuesKeepsTheHalvesLaw()
  {
    var binding = CreateBinding();
    var halves = TwoHalf(binding);
    var values = new Dictionary<string, string>(binding.Values);
    foreach (var (key, value) in ChangedValues())
      values[key] = value;

    var typed = halves.WithValues(values);
    var untyped = binding.WithValues(values);

    Assert.That(typed.FormatPart.GetType(), Is.EqualTo(halves.FormatPart.GetType()));
    Assert.That(typed.MediumPart.GetType(), Is.EqualTo(halves.MediumPart.GetType()));
    Assert.That(untyped, Is.InstanceOf(typed.GetType()), "Both WithValues give the same type.");
    Assert.That(typed.Values, Is.EquivalentTo(untyped.Values));
  }

  /// <summary>
  /// A store fills both halves itself, so both halves are the binding: a
  /// capability the store declares is then seen on whichever half an opt-in
  /// asks about.
  /// </summary>
  [Test]
  public void StoreIsBothHalvesLaw()
  {
    var binding = CreateBinding();
    var halves = TwoHalf(binding);
    if (
      !ReferenceEquals(halves.FormatPart, binding) && !ReferenceEquals(halves.MediumPart, binding)
    )
      Assert.Pass("The binding composes a separate format and medium; it isn't a store.");

    Assert.That(halves.FormatPart, Is.SameAs(binding), "A store is its own format half.");
    Assert.That(halves.MediumPart, Is.SameAs(binding), "A store is its own medium half.");
  }

  /// <summary>
  /// A binding composed of a separate format and medium describes itself by
  /// them: its format is the format half's, and every value of the medium
  /// half (its location) is one of the binding's values, before and after
  /// <c>WithValues</c>. Configuration overrides then reach the medium.
  /// </summary>
  [Test]
  public void ComposedBindingDescribesItselfByItsHalvesLaw()
  {
    var binding = CreateBinding();
    var halves = TwoHalf(binding);
    if (ReferenceEquals(halves.FormatPart, binding) || ReferenceEquals(halves.MediumPart, binding))
      Assert.Pass("The binding is a store that fills both halves itself.");

    if (FormatOf(halves.FormatPart) is { } format)
      Assert.That(binding.Format, Is.EqualTo(format), "The binding's format is its format half's.");
    AssertMediumValuesIncluded(halves);

    var values = new Dictionary<string, string>(binding.Values);
    foreach (var (key, value) in ChangedValues())
      values[key] = value;
    AssertMediumValuesIncluded(halves.WithValues(values));
  }

  private static void AssertMediumValuesIncluded(IBinding<T, object, object> halves)
  {
    if (MediumValuesOf(halves.MediumPart) is not { } mediumValues)
      return;
    foreach (var (key, value) in mediumValues)
    {
      Assert.That(
        halves.Values.TryGetValue(key, out var bound) ? bound : null,
        Is.EqualTo(value),
        $"The medium half's value '{key}' must be one of the binding's values."
      );
    }
  }

  /// <summary>A file format's <c>Format</c>, read off its public base.</summary>
  private static string? FormatOf(object formatPart) =>
    IsA(formatPart.GetType(), typeof(FileFormat<,>))
      ? formatPart.GetType().GetProperty(nameof(IBinding<T>.Format))?.GetValue(formatPart) as string
      : null;

  /// <summary>A medium's <c>Values</c>, read off its public base.</summary>
  private static IReadOnlyDictionary<string, string>? MediumValuesOf(object mediumPart) =>
    IsA(mediumPart.GetType(), typeof(Medium<>))
      ? mediumPart.GetType().GetProperty(nameof(IBinding<T>.Values))?.GetValue(mediumPart)
        as IReadOnlyDictionary<string, string>
      : null;

  private static bool IsA(Type type, Type genericBase)
  {
    for (var t = type; t is not null; t = t.BaseType)
    {
      if (t.IsGenericType && t.GetGenericTypeDefinition() == genericBase)
        return true;
    }
    return false;
  }
}
