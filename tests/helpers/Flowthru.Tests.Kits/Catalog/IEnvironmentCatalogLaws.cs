using Flowthru.Data.Catalog;

namespace Flowthru.Tests.Kits.Catalog;

/// <summary>
/// Laws every <see cref="IEnvironmentCatalog"/> must satisfy: its
/// environment names are exactly the cases of its closed environment type,
/// it selects each by name ignoring case, and it refuses a name that matches
/// no case, listing the valid ones.
/// </summary>
/// <remarks>
/// A subclass builds a fresh catalog, with no item declared yet, from
/// <see cref="CreateCatalog"/>. Every <c>CatalogAbstract&lt;TEnv&gt;</c>
/// implements the interface, so a Catalog Developer can run this kit
/// against their own catalog.
/// </remarks>
[LawsFor(typeof(IEnvironmentCatalog))]
public abstract class IEnvironmentCatalogLaws
{
  /// <summary>Build a fresh catalog with no item declared yet. Called once per selection.</summary>
  protected abstract IEnvironmentCatalog CreateCatalog();

  private static IReadOnlyList<string> CaseNames(Type environment) =>
    environment
      .GetNestedTypes(
        System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic
      )
      .Where(t => t.IsClass && !t.IsAbstract && environment.IsAssignableFrom(t))
      .Select(t => t.Name)
      .ToList();

  /// <summary>
  /// <see cref="IEnvironmentCatalog.EnvironmentNames"/> are the case names
  /// of <see cref="IEnvironmentCatalog.EnvironmentType"/>, none repeated
  /// (ignoring case, since selection ignores it).
  /// </summary>
  [Test]
  public void EnvironmentNamesAreTheCasesLaw()
  {
    var catalog = CreateCatalog();

    Assert.That(catalog.EnvironmentNames, Is.Not.Empty);
    Assert.That(catalog.EnvironmentNames, Is.EquivalentTo(CaseNames(catalog.EnvironmentType)));
    Assert.That(
      catalog.EnvironmentNames.Select(n => n.ToUpperInvariant()),
      Is.Unique,
      "Two environments differing only in case can't be told apart by name."
    );
  }

  /// <summary>Every environment name selects, in any case.</summary>
  [Test]
  public void EachNameSelectsIgnoringCaseLaw()
  {
    foreach (var name in CreateCatalog().EnvironmentNames)
    {
      Assert.DoesNotThrow(() => CreateCatalog().SelectEnvironment(name), name);
      Assert.DoesNotThrow(() => CreateCatalog().SelectEnvironment(name.ToUpperInvariant()), name);
      Assert.DoesNotThrow(() => CreateCatalog().SelectEnvironment(name.ToLowerInvariant()), name);
    }
  }

  /// <summary>
  /// A name that matches no case is refused, and the refusal lists the valid
  /// names so the host can say what to use.
  /// </summary>
  [Test]
  public void AnUnknownNameIsRefusedListingTheValidOnesLaw()
  {
    var catalog = CreateCatalog();

    var refused = Assert.Throws<InvalidOperationException>(
      () => catalog.SelectEnvironment("NoSuchEnvironmentInThisKit")
    );

    foreach (var name in catalog.EnvironmentNames)
      Assert.That(refused!.Message, Does.Contain(name));
  }

  /// <summary>A blank name is an argument error, not a lookup.</summary>
  [Test]
  public void ABlankNameIsAnArgumentErrorLaw()
  {
    Assert.Throws<ArgumentException>(() => CreateCatalog().SelectEnvironment(" "));
  }
}
