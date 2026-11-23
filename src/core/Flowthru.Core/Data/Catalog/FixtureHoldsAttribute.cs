namespace Flowthru.Data.Catalog;

/// <summary>
/// The item shapes a fixture format can hold: rows
/// (<c>IEnumerable&lt;TRow&gt;</c>), a single value, or both.
/// </summary>
[Flags]
public enum FixtureShapes
{
  /// <summary>A row item, <c>IEnumerable&lt;TRow&gt;</c>.</summary>
  Rows = 1,

  /// <summary>A single-value item.</summary>
  Value = 2,
}

/// <summary>
/// Declares which items a <see cref="FixtureAttribute"/> subclass's format can
/// hold, so FUnit's analyzer can report a fixture that can't hold its item as
/// a build error (FU202) instead of a test-time failure (ADR 0015). Each
/// format extension puts one on its fixture attribute.
/// </summary>
/// <example>
/// <code>
/// [FixtureHolds(FixtureShapes.Rows, typeof(IFlatSchema), typeof(ITextSerializable),
///   Requirement = "a flat [FlowthruSchema] record")]
/// public sealed class CsvFixtureAttribute : FixtureAttribute { … }
/// </code>
/// </example>
/// <param name="shapes">Whether the format holds rows, a single value, or both.</param>
/// <param name="schemaInterfaces">
/// The interfaces the schema type (the row type of a row item, otherwise the
/// item's type) must implement, typically the markers <c>[FlowthruSchema]</c>
/// generates.
/// </param>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
public sealed class FixtureHoldsAttribute(FixtureShapes shapes, params Type[] schemaInterfaces)
  : Attribute
{
  /// <summary>Whether the format holds rows, a single value, or both.</summary>
  public FixtureShapes Shapes { get; } = shapes;

  /// <summary>The interfaces the schema type must implement.</summary>
  public IReadOnlyList<Type> SchemaInterfaces { get; } = schemaInterfaces;

  /// <summary>
  /// The schema requirement in words, for the diagnostic:
  /// <c>"a flat [FlowthruSchema] record"</c>.
  /// </summary>
  public string? Requirement { get; set; }
}
