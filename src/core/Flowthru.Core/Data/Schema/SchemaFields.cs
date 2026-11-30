using System.Collections.Concurrent;
using System.Reflection;

namespace Flowthru.Data.Schema;

/// <summary>
/// One field of a schema record: its serialized name and the authoritative
/// definition it inherits from its column NewType
/// ([ADR-0016](/src/core/docs/adr/0016-catalog-metadata.md)).
/// </summary>
/// <param name="Name">
/// The serialized field name: <see cref="SerializedLabelAttribute.Label"/>
/// when present, otherwise the property name.
/// </param>
/// <param name="Definition">
/// The <see cref="ColumnDefinitionAttribute.Uri"/> of the field's NewType;
/// <c>null</c> when the field's type carries no definition.
/// </param>
public sealed record FieldMetadata(string Name, string? Definition);

/// <summary>Field metadata of schema record types.</summary>
public static class SchemaFields
{
  private static readonly ConcurrentDictionary<Type, IReadOnlyList<FieldMetadata>> _cache = new();

  /// <summary>
  /// The fields of <paramref name="rowType"/>, one per public instance
  /// property. Empty for scalar row types (primitives, strings, enums,
  /// arrays, <see cref="IScalar"/> NewTypes and other BCL types).
  /// </summary>
  public static IReadOnlyList<FieldMetadata> Of(Type rowType)
  {
    if (rowType is null)
    {
      throw new ArgumentNullException(nameof(rowType));
    }
    return _cache.GetOrAdd(rowType, Reflect);
  }

  private static IReadOnlyList<FieldMetadata> Reflect(Type rowType)
  {
    if (!IsSchemaRecord(rowType))
    {
      return Array.Empty<FieldMetadata>();
    }
    return rowType
      .GetProperties(BindingFlags.Public | BindingFlags.Instance)
      .Where(p => p.GetIndexParameters().Length == 0)
      .Select(p => new FieldMetadata(
        p.GetCustomAttribute<SerializedLabelAttribute>()?.Label ?? p.Name,
        DefinitionOf(Nullable.GetUnderlyingType(p.PropertyType) ?? p.PropertyType)
      ))
      .ToList();
  }

  private static string? DefinitionOf(Type fieldType) =>
    fieldType.GetCustomAttribute<ColumnDefinitionAttribute>(inherit: false)?.Uri;

  private static bool IsSchemaRecord(Type type) =>
    !type.IsPrimitive
    && !type.IsEnum
    && !type.IsArray
    && !type.IsInterface
    && type != typeof(string)
    && !typeof(IScalar).IsAssignableFrom(type)
    && !(type.Namespace ?? "").StartsWith("System", StringComparison.Ordinal);
}
