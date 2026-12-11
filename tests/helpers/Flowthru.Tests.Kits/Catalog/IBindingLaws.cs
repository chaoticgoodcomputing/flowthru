using Flowthru.Data.Catalog;

namespace Flowthru.Tests.Kits.Catalog;

/// <summary>
/// Shared laws every <see cref="IBinding{T}"/> description must satisfy:
/// its <see cref="IBinding{T}.Values"/> round-trip through
/// <see cref="IBinding{T}.WithValues"/>, unknown keys are ignored, and
/// constructing and inspecting it does no I/O.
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
}
