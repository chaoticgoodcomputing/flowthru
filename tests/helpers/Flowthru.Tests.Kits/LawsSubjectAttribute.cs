namespace Flowthru.Tests.Kits;

/// <summary>
/// Names the implementation a laws kit's subclass runs the kit against. Put it
/// on the concrete <c>*Laws</c> class in the implementation's mirror test
/// project, once per implementation the class covers; a generic type is named
/// by its definition (<c>typeof(CsvFormat&lt;&gt;)</c>).
/// </summary>
/// <remarks>
/// <para>
/// An architecture test pairs every concrete type under <c>src/</c> that
/// implements a kit's surface (see <see cref="LawsForAttribute"/>) with a
/// subclass of that kit naming it here, so every implementation runs the kits
/// of the surfaces it implements.
/// </para>
/// <para>
/// Naming a type also covers the types nested in it (the staged write an
/// adapter hands out is reached through the adapter) and, when the named type
/// is abstract, the cases that derive from it (a closed sum of errors).
/// </para>
/// </remarks>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = true)]
public sealed class LawsSubjectAttribute(Type implementation) : Attribute
{
  /// <summary>The implementation the subclass's laws run against.</summary>
  public Type Implementation { get; } = implementation;
}
