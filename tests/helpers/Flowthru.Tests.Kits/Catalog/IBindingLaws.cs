using Flowthru.Data.Catalog;
using Flowthru.Data.Storage;
using Flowthru.Prelude;

namespace Flowthru.Tests.Kits.Catalog;

/// <summary>
/// Shared laws every <see cref="IBinding{T}"/> description must satisfy:
/// its <see cref="IBinding{T}.Values"/> round-trip through
/// <see cref="IBinding{T}.WithValues"/>, unknown keys are ignored, every key
/// <c>WithValues</c> reads is one of its <see cref="IBinding{T}.AcceptedKeys"/>,
/// and constructing and inspecting it does no I/O. A two-half binding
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
/// <para>
/// The laws also build the binding's adapter with <see cref="Context"/>
/// (override it for a binding that needs services). Whether the binding can
/// be written is declared twice: by its halves (an
/// <see cref="IWritableFormat"/> on an <see cref="IWritableMedium"/>) and by
/// the adapter's <see cref="StorageTraits.CanWrite"/>. The two must agree. A
/// writable binding supplies <see cref="SampleValues"/>, which the adapter
/// saves and loads back.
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

  /// <summary>
  /// The resolved context Core hands the binding when it builds the adapter.
  /// Override it for a binding whose adapter needs services.
  /// </summary>
  protected virtual BindingContext Context => BindingContext.Empty.ForItem("Laws");

  /// <summary>
  /// The context the round-trip law builds adapters in. Defaults to
  /// <see cref="Context"/>; a binding whose adapter needs a live store
  /// overrides it to provide one (reporting Inconclusive where the store is
  /// absent), so the laws that only build the adapter still run offline.
  /// </summary>
  protected virtual Task<BindingContext> RoundTripContextAsync() => Task.FromResult(Context);

  /// <summary>
  /// Values a writable binding's adapter saves and loads back, each under a
  /// fresh <see cref="CreateBinding"/>. A read-only binding supplies none; a
  /// writable one must supply at least one.
  /// </summary>
  protected virtual IEnumerable<T> SampleValues() => [];

  /// <summary>
  /// Asserts a loaded value equals the saved one. The default compares with
  /// NUnit's equality, which compares sequences element by element.
  /// </summary>
  protected virtual void AssertSameValue(T expected, T actual) =>
    Assert.That(actual, Is.EqualTo(expected));

  // ── Adapter laws ──────────────────────────────────────────────────────

  /// <summary>
  /// The binding builds its adapter, and whether the adapter can be written
  /// (<see cref="StorageTraits.CanWrite"/>) is what the binding declares:
  /// writable exactly when its halves are an <see cref="IWritableFormat"/> on
  /// an <see cref="IWritableMedium"/> (a binding without halves when its
  /// <see cref="BindingTraits.ReadOnlyReason"/> is unset). Pre-flight trusts
  /// the declaration, so an adapter that disagrees fails or refuses at run time.
  /// </summary>
  [Test]
  public void DeclaredWritabilityIsTheAdaptersLaw()
  {
    var binding = CreateBinding();

    var adapter = binding.CreateAdapter(Context);

    Assert.That(adapter, Is.Not.Null);
    Assert.That(
      adapter.Traits.CanWrite,
      Is.EqualTo(DeclaredWritable(binding)),
      $"{binding.GetType().Name} declares it {(DeclaredWritable(binding) ? "can" : "can't")} be "
        + $"written (IWritableFormat/IWritableMedium on its halves), but its adapter "
        + $"{adapter.GetType().Name} says CanWrite = {adapter.Traits.CanWrite}."
    );
  }

  /// <summary>
  /// A writable binding's adapter loads back what it saved. Passes for a
  /// read-only binding.
  /// </summary>
  [Test]
  public async Task WritableBindingRoundTripsLaw()
  {
    if (!DeclaredWritable(CreateBinding()))
      Assert.Pass("The binding is read-only.");

    var samples = SampleValues().ToList();
    Assert.That(
      samples,
      Is.Not.Empty,
      "A writable binding supplies SampleValues for its adapter to save and load back."
    );

    var context = await RoundTripContextAsync();
    foreach (var sample in samples)
    {
      var adapter = CreateBinding().CreateAdapter(context);

      var saved = await adapter.Save(sample).Run();
      Assert.That(saved, Is.InstanceOf<EffResult<FlowUnit>.Success>(), $"Save: {saved}");

      var loaded = await adapter.Load().Run();
      Assert.That(loaded, Is.InstanceOf<EffResult<T>.Success>(), $"Load: {loaded}");
      AssertSameValue(sample, ((EffResult<T>.Success)loaded).Value);
    }
  }

  /// <summary>
  /// Whether the binding declares it can be written: by its halves' markers,
  /// or for a binding without halves by its traits.
  /// </summary>
  private static bool DeclaredWritable(IBinding<T> binding)
  {
    if (binding.Traits.ReadOnlyReason is not null)
      return false;
    if (Halves(binding) is not { } halves)
      return true;
    return halves.FormatPart is IWritableFormat && halves.MediumPart is IWritableMedium;
  }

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

  // ── Accepted-key laws ─────────────────────────────────────────────────

  /// <summary>
  /// <see cref="IBinding{T}.AcceptedKeys"/> names each key once (ignoring
  /// case, as configuration does), as one configuration key segment: a list
  /// option by its bare key (<c>NullValues</c>), never an entry
  /// (<c>NullValues:0</c>).
  /// </summary>
  [Test]
  public void AcceptedKeysAreDistinctBareKeysLaw()
  {
    var accepted = CreateBinding().AcceptedKeys;

    Assert.That(accepted, Is.Not.Null);
    Assert.That(accepted, Has.None.Null.And.None.Empty, "An accepted key is never blank.");
    Assert.That(
      accepted.Where(k => k is not null && k.Contains(':', StringComparison.Ordinal)),
      Is.Empty,
      "An accepted key is one segment: name a list by its bare key."
    );
    Assert.That(
      accepted.GroupBy(k => k, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1),
      Is.Empty,
      "An accepted key is named once."
    );
  }

  /// <summary>
  /// Every key <see cref="IBinding{T}.WithValues"/> reads is one of the
  /// binding's <see cref="IBinding{T}.AcceptedKeys"/>. Pre-flight fails a
  /// configured key that isn't accepted, so a key read but not declared could
  /// never be overridden. Read keys are recorded from <c>WithValues</c> given
  /// no values (so every key is looked up and missed) and given its own values
  /// with <see cref="ChangedValues"/> (so options read only beside others are
  /// reached too).
  /// </summary>
  [Test]
  public void EveryKeyReadIsAcceptedLaw()
  {
    var binding = CreateBinding();
    var values = new Dictionary<string, string>(binding.Values);
    foreach (var (key, value) in ChangedValues())
      values[key] = value;

    var none = new RecordingValues(new Dictionary<string, string>());
    _ = binding.WithValues(none);
    var some = new RecordingValues(values);
    _ = binding.WithValues(some);

    var undeclared = none
      .Read.Concat(some.Read)
      .Select(BareKey)
      .Where(k => !binding.AcceptedKeys.Contains(k, StringComparer.OrdinalIgnoreCase))
      .Distinct(StringComparer.OrdinalIgnoreCase)
      .ToList();
    Assert.That(
      undeclared,
      Is.Empty,
      $"{binding.GetType().Name}.WithValues reads keys its AcceptedKeys doesn't declare."
    );
  }

  /// <summary>
  /// Every key in <see cref="ChangedValues"/> is accepted: those are the
  /// options an operator configures.
  /// </summary>
  [Test]
  public void ChangedValuesAreAcceptedLaw()
  {
    var binding = CreateBinding();

    var undeclared = ChangedValues()
      .Keys.Select(BareKey)
      .Where(k => !binding.AcceptedKeys.Contains(k, StringComparer.OrdinalIgnoreCase))
      .Distinct(StringComparer.OrdinalIgnoreCase)
      .ToList();

    Assert.That(undeclared, Is.Empty, "Every changed value's key must be accepted.");
  }

  // A list entry (NullValues:0) is configured under its bare key.
  private static string BareKey(string key) =>
    System.Text.RegularExpressions.Regex.Replace(key, @":\d+$", "");

  /// <summary>
  /// Values that record every key looked up in them, ignoring case as Core's
  /// resolved values do. Enumerating them records nothing.
  /// </summary>
  private sealed class RecordingValues(IReadOnlyDictionary<string, string> values)
    : IReadOnlyDictionary<string, string>
  {
    private readonly Dictionary<string, string> _values =
      new(values, StringComparer.OrdinalIgnoreCase);

    public List<string> Read { get; } = [];

    public string this[string key]
    {
      get
      {
        Read.Add(key);
        return _values[key];
      }
    }

    public IEnumerable<string> Keys => _values.Keys;

    public IEnumerable<string> Values => _values.Values;

    public int Count => _values.Count;

    public bool ContainsKey(string key)
    {
      Read.Add(key);
      return _values.ContainsKey(key);
    }

    public bool TryGetValue(string key, out string value)
    {
      Read.Add(key);
      return _values.TryGetValue(key, out value!);
    }

    public IEnumerator<KeyValuePair<string, string>> GetEnumerator() => _values.GetEnumerator();

    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() =>
      GetEnumerator();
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
