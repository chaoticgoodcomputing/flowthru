using Flowthru.Data.Catalog;

namespace Flowthru.Tests.Kits.Catalog;

/// <summary>
/// Laws every <see cref="IEnvironmentInvariantBinding"/> must satisfy. Pre-flight
/// compares the invariants every environment's arm reports, by type and then
/// by equality, so reporting is a function of the description: equal
/// descriptions report equal invariants, one of each type. A description
/// that declares the fact differently reports an unequal one, and the error
/// for arms that disagree names the item and every environment.
/// </summary>
/// <remarks>
/// A subclass builds a whole binding with <see cref="CreateBinding"/>; the
/// binding or one of its halves is the subject. When the binding can declare
/// the fact another way, <see cref="CreateDifferentBinding"/> returns a
/// binding of the same kind that does; otherwise it returns <c>null</c> and
/// the binding's invariants always agree.
/// </remarks>
/// <typeparam name="T">The item's container type.</typeparam>
[LawsFor(typeof(IEnvironmentInvariantBinding))]
public abstract class IEnvironmentInvariantBindingLaws<T>
  where T : notnull
{
  /// <summary>
  /// The binding under test. It, or one of its halves, is an
  /// <see cref="IEnvironmentInvariantBinding"/>.
  /// </summary>
  protected abstract IBinding<T> CreateBinding();

  /// <summary>
  /// A binding of the same kind that declares the fact differently, or
  /// <c>null</c> when the binding can't.
  /// </summary>
  protected abstract IBinding<T>? CreateDifferentBinding();

  private static IReadOnlyList<EnvironmentInvariant> Invariants(IBinding<T> binding)
  {
    var parts = new List<object> { binding };
    if (binding is IBinding<T, object, object> halves)
    {
      parts.Add(halves.FormatPart);
      parts.Add(halves.MediumPart);
    }
    var subjects = parts
      .Distinct(ReferenceEqualityComparer.Instance)
      .OfType<IEnvironmentInvariantBinding>()
      .ToList();
    Assert.That(
      subjects,
      Is.Not.Empty,
      "The binding, or one of its halves, must be an IEnvironmentInvariantBinding."
    );
    return subjects.SelectMany(s => s.EnvironmentInvariants).ToList();
  }

  /// <summary>The binding reports at least one invariant.</summary>
  [Test]
  public void ReportsAnInvariantLaw()
  {
    Assert.That(Invariants(CreateBinding()), Is.Not.Empty);
  }

  /// <summary>
  /// Equal descriptions report equal invariants: building the binding twice,
  /// or reading it twice, never makes its arms disagree.
  /// </summary>
  [Test]
  public void ReportingIsDeterministicLaw()
  {
    var binding = CreateBinding();
    var first = Invariants(binding);
    var again = Invariants(binding);
    var rebuilt = Invariants(CreateBinding());

    Assert.That(again, Is.EqualTo(first));
    Assert.That(rebuilt, Is.EqualTo(first));
  }

  /// <summary>
  /// At most one invariant of each type: pre-flight compares invariants of
  /// one type, so two from one arm would disagree with themselves.
  /// </summary>
  [Test]
  public void OneInvariantOfEachTypeLaw()
  {
    var types = Invariants(CreateBinding()).Select(i => i.GetType()).ToList();

    Assert.That(types, Is.Unique);
  }

  /// <summary>A binding that declares the fact differently reports an unequal invariant.</summary>
  [Test]
  public void ADifferentDeclarationDisagreesLaw()
  {
    if (CreateDifferentBinding() is not { } different)
    {
      Assert.Pass("The binding can't declare the fact differently.");
      return;
    }

    var mine = Invariants(CreateBinding());
    var theirs = Invariants(different);

    Assert.That(
      mine.Any(m => theirs.Any(t => t.GetType() == m.GetType() && !t.Equals(m))),
      Is.True,
      "The different binding must report an invariant of a type this one reports, unequal to it."
    );
  }

  /// <summary>
  /// The error for arms that disagree names the item and each environment,
  /// and carries a diagnostic code.
  /// </summary>
  [Test]
  public void VariesNamesTheItemAndEveryEnvironmentLaw()
  {
    var mine = Invariants(CreateBinding());
    var theirs = CreateDifferentBinding() is { } different ? Invariants(different) : mine;
    foreach (var invariant in mine)
    {
      var other = theirs.FirstOrDefault(t => t.GetType() == invariant.GetType()) ?? invariant;

      var error = invariant.Varies(
        "Orders",
        [new("Development", invariant), new("Production", other)]
      );

      Assert.That(error.Message, Does.Contain("Orders"));
      Assert.That(error.Message, Does.Contain("Development").And.Contain("Production"));
      Assert.That(error.DiagnosticCode, Is.Not.Empty);
    }
  }
}
