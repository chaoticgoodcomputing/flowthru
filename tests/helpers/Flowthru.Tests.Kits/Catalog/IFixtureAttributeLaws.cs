using System.Reflection;
using Flowthru.Data.Catalog;

namespace Flowthru.Tests.Kits.Catalog;

/// <summary>
/// Shared laws every <see cref="FixtureAttribute"/> subclass must satisfy:
/// it builds its binding from the fixture file, without I/O; the
/// item shapes and schemas it accepts come from the
/// <see cref="FixtureHoldsAttribute"/> it declares, so the binding and FUnit's
/// FU202 analyzer can't drift; and a relative path resolves against the
/// directory of the source file the attribute is written in.
/// </summary>
/// <remarks>
/// <para>
/// A subclass builds the attribute under test with <see cref="CreateFixture"/>
/// and names the binding format it expects in <see cref="ExpectedFormat"/>.
/// <typeparamref name="TSchema"/> is a schema the format can hold, as a row
/// type or a single value, whichever shapes its rule allows.
/// </para>
/// <para>
/// The laws read the rule from the attribute's own
/// <see cref="FixtureHoldsAttribute"/> rather than restating it, so a format
/// that changes its rule needs no change to its laws subclass.
/// </para>
/// </remarks>
/// <typeparam name="TSchema">A schema type the fixture's rule accepts.</typeparam>
[LawsFor(typeof(FixtureAttribute))]
public abstract class IFixtureAttributeLaws<TSchema>
  where TSchema : notnull
{
  /// <summary>A type that implements none of a rule's schema interfaces.</summary>
  public sealed class NotASchema { }

  /// <summary>An empty directory, fresh per test, that the fixture may name but must not touch.</summary>
  protected string Scratch { get; private set; } = null!;

  [SetUp]
  public void CreateScratch()
  {
    Scratch = Path.Combine(Path.GetTempPath(), $"flowthru-fixture-laws-{Guid.NewGuid():N}");
    Directory.CreateDirectory(Scratch);
  }

  [TearDown]
  public void DeleteScratch()
  {
    if (Directory.Exists(Scratch))
      Directory.Delete(Scratch, recursive: true);
  }

  /// <summary>
  /// Build the attribute under test, as the compiler would for
  /// <c>[XFixture(path)]</c> written in <paramref name="sourceFilePath"/>.
  /// </summary>
  protected abstract FixtureAttribute CreateFixture(string path, string sourceFilePath);

  /// <summary>The <see cref="IBinding{T}.Format"/> the fixture's binding reports.</summary>
  protected abstract string ExpectedFormat { get; }

  /// <summary>The fixture file name the laws use; override to give it the format's extension.</summary>
  protected virtual string FixtureFileName => "fixture.dat";

  private string SourceFile => Path.Combine(Scratch, "Tests", "SampleTests.cs");

  private FixtureAttribute Fixture() =>
    CreateFixture(Path.Combine("Fixtures", FixtureFileName), SourceFile);

  private FixtureHoldsAttribute Rule(FixtureAttribute fixture) =>
    fixture.GetType().GetCustomAttribute<FixtureHoldsAttribute>()
    ?? throw new AssertionException(
      $"{fixture.GetType().Name} declares no [FixtureHolds] rule; FU202 can't check it."
    );

  // ── Rule law ──────────────────────────────────────────────────────────

  /// <summary>
  /// The attribute declares a <see cref="FixtureHoldsAttribute"/> rule that
  /// admits at least one shape, and the subclass's schema satisfies it.
  /// </summary>
  [Test]
  public void DeclaresAFormatRuleLaw()
  {
    var rule = Rule(Fixture());

    Assert.That(rule.Shapes, Is.Not.EqualTo((FixtureShapes)0), "The rule admits no shape.");
    foreach (var required in rule.SchemaInterfaces)
    {
      Assert.That(
        required.IsAssignableFrom(typeof(TSchema)),
        Is.True,
        $"{typeof(TSchema).Name} must implement {required.Name} for the laws to bind it."
      );
    }
  }

  // ── Binding laws ──────────────────────────────────────────────────────

  /// <summary>
  /// For every shape the rule admits, the binding reads the fixture: it
  /// reports the format and points at <see cref="FixtureAttribute.ResolvedPath"/>,
  /// and building it does no I/O.
  /// </summary>
  [Test]
  public void BindsTheFixtureForEveryAdmittedShapeLaw()
  {
    var fixture = Fixture();
    var rule = Rule(fixture);

    if (rule.Shapes.HasFlag(FixtureShapes.Rows))
      AssertBindsFixture(fixture, fixture.CreateBinding<IEnumerable<TSchema>>());
    if (rule.Shapes.HasFlag(FixtureShapes.Value))
      AssertBindsFixture(fixture, fixture.CreateBinding<TSchema>());

    Assert.That(
      Directory.EnumerateFileSystemEntries(Scratch),
      Is.Empty,
      "Building a fixture's binding must not create anything."
    );
  }

  private void AssertBindsFixture<T>(FixtureAttribute fixture, IBinding<T> binding)
    where T : notnull
  {
    Assert.That(binding.Format, Is.EqualTo(ExpectedFormat), $"Format of {typeof(T).Name}");
    Assert.That(
      binding.Values,
      Does.ContainKey(BindingKeys.Path).WithValue(fixture.ResolvedPath),
      $"The {typeof(T).Name} binding must point at the fixture."
    );
  }

  /// <summary>A shape the rule doesn't admit is refused with <see cref="NotSupportedException"/>.</summary>
  [Test]
  public void RefusesAShapeTheRuleExcludesLaw()
  {
    var fixture = Fixture();
    var rule = Rule(fixture);

    if (rule.Shapes.HasFlag(FixtureShapes.Rows) && rule.Shapes.HasFlag(FixtureShapes.Value))
      Assert.Pass("The rule admits both shapes.");
    if (!rule.Shapes.HasFlag(FixtureShapes.Rows))
      Assert.That(
        () => fixture.CreateBinding<IEnumerable<TSchema>>(),
        Throws.TypeOf<NotSupportedException>()
      );
    if (!rule.Shapes.HasFlag(FixtureShapes.Value))
      Assert.That(() => fixture.CreateBinding<TSchema>(), Throws.TypeOf<NotSupportedException>());
  }

  /// <summary>
  /// A schema missing an interface the rule requires is refused with
  /// <see cref="NotSupportedException"/> in the rule's own words, whatever
  /// shape it comes in.
  /// </summary>
  [Test]
  public void RefusesASchemaTheRuleExcludesLaw()
  {
    var fixture = Fixture();
    var rule = Rule(fixture);
    if (rule.SchemaInterfaces.Count == 0)
      Assert.Pass("The rule requires no schema interface.");
    var words = rule.Requirement is null
      ? $"doesn't implement {rule.SchemaInterfaces[0].Name}"
      : $"isn't {rule.Requirement}";

    if (rule.Shapes.HasFlag(FixtureShapes.Rows))
      Assert.That(
        () => fixture.CreateBinding<IEnumerable<NotASchema>>(),
        Throws.TypeOf<NotSupportedException>().With.Message.Contains(words)
      );
    if (rule.Shapes.HasFlag(FixtureShapes.Value))
      Assert.That(
        () => fixture.CreateBinding<NotASchema>(),
        Throws.TypeOf<NotSupportedException>().With.Message.Contains(words)
      );
  }

  // ── Path laws ─────────────────────────────────────────────────────────

  /// <summary>A relative path resolves against the source file's directory, normalized.</summary>
  [Test]
  public void RelativePathResolvesAgainstTheSourceFileLaw()
  {
    var fixture = CreateFixture(Path.Combine("..", "Shared", FixtureFileName), SourceFile);

    Assert.That(fixture.Path, Is.EqualTo(Path.Combine("..", "Shared", FixtureFileName)));
    Assert.That(fixture.SourceFilePath, Is.EqualTo(SourceFile));
    Assert.That(fixture.ResolvedPath, Is.EqualTo(Path.Combine(Scratch, "Shared", FixtureFileName)));
  }

  /// <summary>A rooted path stands as written.</summary>
  [Test]
  public void RootedPathStandsAsWrittenLaw()
  {
    var rooted = Path.Combine(Scratch, "Elsewhere", FixtureFileName);

    var fixture = CreateFixture(rooted, SourceFile);

    Assert.That(fixture.ResolvedPath, Is.EqualTo(rooted));
  }

  /// <summary>With no source file to resolve against, the path stands as written.</summary>
  [Test]
  public void PathWithNoSourceFileStandsAsWrittenLaw()
  {
    var fixture = CreateFixture(FixtureFileName, "");

    Assert.That(fixture.ResolvedPath, Is.EqualTo(FixtureFileName));
  }
}
