using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Flowthru.Data.Storage;

/// <summary>
/// Writes a <c>default</c> <see cref="ImmutableArray{T}"/> as JSON null and
/// reads null back as <c>default</c>, the way the Python Arrow marshaller
/// stores it as a null cell. System.Text.Json's own handling throws on a
/// <c>default</c> instance, which a struct property without an initializer
/// holds. An empty array stays an empty JSON array.
/// </summary>
internal sealed class ImmutableArrayJsonConverterFactory : JsonConverterFactory
{
  public override bool CanConvert(Type typeToConvert) =>
    typeToConvert.IsGenericType
    && typeToConvert.GetGenericTypeDefinition() == typeof(ImmutableArray<>);

  public override JsonConverter CreateConverter(
    Type typeToConvert,
    JsonSerializerOptions options
  ) =>
    (JsonConverter)
      Activator.CreateInstance(
        typeof(Converter<>).MakeGenericType(typeToConvert.GetGenericArguments()[0])
      )!;

  private sealed class Converter<T> : JsonConverter<ImmutableArray<T>>
  {
    public override ImmutableArray<T> Read(
      ref Utf8JsonReader reader,
      Type typeToConvert,
      JsonSerializerOptions options
    ) =>
      reader.TokenType == JsonTokenType.Null
        ? default
        : ImmutableArray.Create(JsonSerializer.Deserialize<T[]>(ref reader, options) ?? []);

    public override void Write(
      Utf8JsonWriter writer,
      ImmutableArray<T> value,
      JsonSerializerOptions options
    )
    {
      if (value.IsDefault)
      {
        writer.WriteNullValue();
        return;
      }
      writer.WriteStartArray();
      foreach (var item in value)
        JsonSerializer.Serialize(writer, item, options);
      writer.WriteEndArray();
    }
  }
}
