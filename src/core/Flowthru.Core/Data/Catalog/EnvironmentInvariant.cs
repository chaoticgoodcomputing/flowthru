using Flowthru.Validation.PreFlight;

namespace Flowthru.Data.Catalog;

/// <summary>
/// A binding description, or one of its halves, that reports facts an item's
/// binding must keep in every environment: the
/// <see cref="EnvironmentInvariant"/>s pre-flight compares across the arms
/// of <c>.Bind((env, b) =&gt; env switch { … })</c>.
/// </summary>
/// <remarks>
/// <para>
/// Pre-flight evaluates every environment's arm of every declared item, not
/// only the selected environment's, and gathers the invariants each arm's
/// binding and halves report. Arms that report an invariant of the same type
/// must report equal ones; when they don't, the first arm's invariant
/// describes the failure (<see cref="EnvironmentInvariant.Varies"/>). An arm
/// that reports none of that type (a binding of another kind) doesn't take
/// part. A binding reports at most one invariant of each type.
/// </para>
/// <para>
/// Reporting is a description, like the binding: no I/O, no services.
/// The arms are the descriptions as declared, before configuration
/// overrides, so an invariant reads only what code fixes.
/// </para>
/// </remarks>
public interface IEnvironmentInvariantBinding
{
  /// <summary>
  /// The facts this binding requires of every environment's binding of its
  /// item that reports the same kind of fact. Equal invariants agree.
  /// </summary>
  IReadOnlyList<EnvironmentInvariant> EnvironmentInvariants { get; }
}

/// <summary>
/// A fact about an item's binding that must be the same in every
/// environment, reported by an <see cref="IEnvironmentInvariantBinding"/>.
/// Its type is the kind of fact and its value the fact: arms whose
/// invariants have one type are compared with <see cref="object.Equals(object)"/>.
/// </summary>
public abstract record EnvironmentInvariant
{
  /// <summary>
  /// The error that reports the item's arms disagreeing on this fact. Called
  /// on one of them, with every arm that reports an invariant of this type.
  /// </summary>
  /// <param name="itemLabel">The item whose arms disagree.</param>
  /// <param name="arms">
  /// Each environment that reports this kind of fact, with its invariant, in
  /// the order the environment type declares its cases.
  /// </param>
  public abstract IExtensionPreFlightError Varies(
    string itemLabel,
    IReadOnlyList<EnvironmentInvariantArm> arms
  );
}

/// <summary>One environment's <see cref="EnvironmentInvariant"/> of an item.</summary>
/// <param name="Environment">The environment's case name.</param>
/// <param name="Invariant">What the environment's binding reports.</param>
public sealed record EnvironmentInvariantArm(string Environment, EnvironmentInvariant Invariant);

/// <summary>
/// One environment's binding description of a declared item, with the
/// invariants it reports.
/// </summary>
/// <param name="Environment">
/// The environment's case name; <c>null</c> for a binding every environment
/// shares (<c>.Bind(b =&gt; …)</c>).
/// </param>
/// <param name="Binding">The binding description the arm returned.</param>
/// <param name="Invariants">What the binding and its halves report.</param>
internal sealed record BindingArm(
  string? Environment,
  object Binding,
  IReadOnlyList<EnvironmentInvariant> Invariants
)
{
  /// <summary>The arm of <paramref name="binding"/> in <paramref name="environment"/>.</summary>
  internal static BindingArm Of<T>(string? environment, IBinding<T> binding)
    where T : notnull => new(environment, binding, InvariantsOf(binding));

  // The binding and its halves; a store is both halves, so it counts once.
  private static List<EnvironmentInvariant> InvariantsOf<T>(IBinding<T> binding)
    where T : notnull
  {
    var parts = new List<object> { binding };
    if (binding is IBinding<T, object, object> halves)
    {
      parts.Add(halves.FormatPart);
      parts.Add(halves.MediumPart);
    }
    return parts
      .Distinct(ReferenceEqualityComparer.Instance)
      .OfType<IEnvironmentInvariantBinding>()
      .SelectMany(p => p.EnvironmentInvariants)
      .ToList();
  }
}

/// <summary>
/// A declared item's label and its arms, evaluated when asked: every
/// environment's binding description, with no adapter built and no service
/// resolved.
/// </summary>
/// <param name="Label">The item's label.</param>
/// <param name="Arms">Evaluates the item's arms.</param>
internal sealed record DeclaredArms(string Label, Func<IReadOnlyList<BindingArm>> Arms);
