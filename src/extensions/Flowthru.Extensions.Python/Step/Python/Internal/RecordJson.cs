using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;
using Flowthru.Data.Schema;

namespace Flowthru.Step.Python.Internal;

/// <summary>
/// Reads the JSON a Python step returns for a value that isn't a table: a
/// number or string, or a <c>dict</c> that becomes a C# record.
/// </summary>
/// <remarks>
/// <para>
/// A record's key may be the property's <see cref="SerializedLabelAttribute"/>
/// label, as in a table's columns, or its C# name, which is how a step
/// receives the same record as input. The rule holds at every depth: in nested
/// records, and in records held by lists and dictionaries.
/// </para>
/// <para>
/// A key that is neither is an error. The serializer on its own drops it and
/// leaves the property at its default, so a step that computed the right
/// values would report success and write zeros.
/// </para>
/// </remarks>
internal static class RecordJson
{
  private static readonly JsonSerializerOptions Options = JsonSerializerOptions.Default;

  /// <summary>Deserialize <paramref name="json"/> as <paramref name="type"/>.</summary>
  /// <exception cref="JsonException">
  /// A key matches no property, two keys name one property, or a required
  /// property is missing.
  /// </exception>
  public static object? Deserialize(string json, Type type)
  {
    if (Options.GetTypeInfo(type).Kind == JsonTypeInfoKind.None)
      return JsonSerializer.Deserialize(json, type, Options);

    var node = JsonNode.Parse(json);
    UsePropertyNames(node, type, path: "$");
    return node.Deserialize(type, Options);
  }

  /// <summary>
  /// Rename the keys of every record in <paramref name="node"/> to the names
  /// the serializer knows its properties by. <paramref name="path"/> is where
  /// the node is in what the step returned, in the step's own keys.
  /// </summary>
  private static void UsePropertyNames(JsonNode? node, Type type, string path)
  {
    var info = Options.GetTypeInfo(type);
    switch (info.Kind, node)
    {
      case (JsonTypeInfoKind.Object, JsonObject record):
        RenameKeys(record, info, path);
        break;
      case (JsonTypeInfoKind.Enumerable, JsonArray items) when info.ElementType is { } element:
        for (var i = 0; i < items.Count; i++)
          UsePropertyNames(items[i], element, $"{path}[{i}]");
        break;
      case (JsonTypeInfoKind.Dictionary, JsonObject entries) when info.ElementType is { } value:
        foreach (var (key, entry) in entries)
          UsePropertyNames(entry, value, $"{path}.{key}");
        break;
      // A null, a type with its own converter, or JSON of the wrong shape,
      // which the serializer reports itself.
      default:
        break;
    }
  }

  private static void RenameKeys(JsonObject record, JsonTypeInfo info, string path)
  {
    var properties = info.Properties.Where(p => !p.IsExtensionData).ToArray();
    var keepsUnknownKeys = properties.Length != info.Properties.Count;

    // Labels are added last, so a label that is also another property's name
    // means the property it labels.
    var byKey = new Dictionary<string, JsonPropertyInfo>(StringComparer.Ordinal);
    foreach (var property in properties)
      byKey[property.Name] = property;
    foreach (var property in properties)
    {
      if (Label(property) is { } label)
        byKey[label] = property;
    }

    var entries = record.ToArray();
    record.Clear();
    foreach (var (key, value) in entries)
    {
      if (!byKey.TryGetValue(key, out var property))
      {
        // "$type" and the like are the serializer's own.
        if (keepsUnknownKeys || (info.PolymorphismOptions is not null && key.StartsWith('$')))
        {
          record.Add(key, value);
          continue;
        }
        throw new JsonException(
          $"The Python step returned the key '{key}' at {path}, but {info.Type.Name} has no "
            + $"property with that label or name. It accepts: "
            + $"{string.Join(", ", properties.Select(p => Label(p) ?? p.Name))}."
        );
      }
      if (!record.TryAdd(property.Name, value))
        throw new JsonException(
          $"The Python step returned {info.Type.Name}'s property '{property.Name}' twice at "
            + $"{path}, by its label and by its name. Return one of them."
        );
      UsePropertyNames(value, property.PropertyType, $"{path}.{key}");
    }
  }

  private static string? Label(JsonPropertyInfo property) =>
    property
      .AttributeProvider?.GetCustomAttributes(typeof(SerializedLabelAttribute), inherit: true)
      .OfType<SerializedLabelAttribute>()
      .FirstOrDefault()
      ?.Label;
}
