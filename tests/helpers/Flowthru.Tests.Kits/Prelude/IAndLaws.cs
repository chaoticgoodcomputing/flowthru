using System.Reflection;
using Flowthru.Data.Catalog;
using Flowthru.Prelude;

namespace Flowthru.Tests.Kits.Prelude;

/// <summary>
/// Laws every <see cref="IAnd{A, B}"/> implementer must satisfy. A binding
/// half (a format, a medium, or a store that fills both) implements
/// <c>IAnd&lt;Self, Self&gt;</c>, and an anchor's opt-ins read capabilities
/// off its covariant view (<c>IAnd&lt;IStreamableBinding&lt;TRow&gt;, …&gt;</c>).
/// That view is honest only when both halves are the subject itself: then
/// what the compiler sees on a half is what the binding implements.
/// </summary>
/// <remarks>
/// A subclass returns the subject from <see cref="CreateSubject"/>. A format
/// or medium is reached through a binding that composes it
/// (<see cref="FormatHalf{T}"/>, <see cref="MediumHalf{T}"/>); a store is the
/// binding itself. A project with several implementers can run them all from
/// one <c>[TestFixtureSource]</c> fixture.
/// </remarks>
[LawsFor(typeof(IAnd<,>))]
public abstract class IAndLaws
{
  /// <summary>Build the subject: an object implementing at least one <see cref="IAnd{A, B}"/>.</summary>
  protected abstract object CreateSubject();

  /// <summary>The format half of a two-half binding.</summary>
  protected static object FormatHalf<T>(IBinding<T> binding)
    where T : notnull => TwoHalf(binding).FormatPart;

  /// <summary>The medium half of a two-half binding.</summary>
  protected static object MediumHalf<T>(IBinding<T> binding)
    where T : notnull => TwoHalf(binding).MediumPart;

  private static IBinding<T, object, object> TwoHalf<T>(IBinding<T> binding)
    where T : notnull =>
    binding as IBinding<T, object, object>
    ?? throw new ArgumentException(
      $"{binding.GetType().Name} isn't a two-half binding.",
      nameof(binding)
    );

  /// <summary>The subject implements <see cref="IAnd{A, B}"/>; otherwise there is nothing to test.</summary>
  [Test]
  public void ImplementsIAndLaw()
  {
    Assert.That(
      Intersections(CreateSubject()),
      Is.Not.Empty,
      "The subject must implement IAnd<A, B>."
    );
  }

  /// <summary>
  /// Each half is present and has the type the interface names, so a
  /// conversion to an opt-in's requirement never meets a null or a wrong half.
  /// </summary>
  [Test]
  public void HalvesHaveTheirDeclaredTypesLaw()
  {
    var subject = CreateSubject();
    foreach (var and in Intersections(subject))
    {
      var (left, right) = Halves(subject, and);
      var types = and.GetGenericArguments();
      Assert.That(left, Is.Not.Null.And.InstanceOf(types[0]), $"{Name(and)}.Left");
      Assert.That(right, Is.Not.Null.And.InstanceOf(types[1]), $"{Name(and)}.Right");
    }
  }

  /// <summary>Reading a half twice gives the same half: it is a view, not a new object.</summary>
  [Test]
  public void HalvesAreStableLaw()
  {
    var subject = CreateSubject();
    foreach (var and in Intersections(subject))
    {
      var first = Halves(subject, and);
      var second = Halves(subject, and);
      Assert.That(second.Left, Is.SameAs(first.Left), $"{Name(and)}.Left");
      Assert.That(second.Right, Is.SameAs(first.Right), $"{Name(and)}.Right");
    }
  }

  /// <summary>
  /// The diagonal encoding: an <c>IAnd&lt;S, S&gt;</c> whose subject is an
  /// <c>S</c> answers both halves with the subject itself. A half that were a
  /// different object could claim a capability the binding doesn't have.
  /// </summary>
  [Test]
  public void DiagonalHalvesAreTheSubjectLaw()
  {
    var subject = CreateSubject();
    var diagonal = Intersections(subject)
      .Where(and =>
        and.GetGenericArguments() is [var left, var right]
        && left == right
        && left.IsInstanceOfType(subject)
      )
      .ToList();
    if (diagonal.Count == 0)
      Assert.Pass("The subject implements no IAnd<S, S> over its own type.");

    foreach (var and in diagonal)
    {
      var (left, right) = Halves(subject, and);
      Assert.That(left, Is.SameAs(subject), $"{Name(and)}.Left must be the subject.");
      Assert.That(right, Is.SameAs(subject), $"{Name(and)}.Right must be the subject.");
    }
  }

  private static IReadOnlyList<Type> Intersections(object subject) =>
    subject
      .GetType()
      .GetInterfaces()
      .Where(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IAnd<,>))
      .ToList();

  private static (object? Left, object? Right) Halves(object subject, Type and) =>
    (
      Read(subject, and, nameof(IAnd<object, object>.Left)),
      Read(subject, and, nameof(IAnd<object, object>.Right))
    );

  private static object? Read(object subject, Type and, string property)
  {
    try
    {
      return and.GetProperty(property)!.GetValue(subject);
    }
    catch (TargetInvocationException e) when (e.InnerException is not null)
    {
      throw e.InnerException;
    }
  }

  private static string Name(Type and) =>
    $"IAnd<{string.Join(", ", and.GetGenericArguments().Select(a => a.Name))}>";
}
