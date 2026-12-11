using System.Text.Json;
using Flowthru.Data.Catalog;
using Flowthru.Data.Storage;
using Flowthru.Tests.Kits.Storage;
using Parquet;
using Parquet.Data;
using Parquet.Schema;

namespace Flowthru.Extensions.Parquet.Tests.Laws;

/// <summary>
/// Runs <see cref="IProbeSampleLaws{TContainer}"/> against the adapter a
/// Parquet binding builds: each JSON fixture becomes a one-row file with one
/// column per field (a GUID-shaped string as a GUID column, an integral
/// number as an int column).
/// </summary>
public sealed class ParquetProbeSampleLaws : IProbeSampleLaws<IEnumerable<ProbeSampleKitRow>>
{
  protected override async Task<byte[]> ProjectJsonPayloadAsync(string jsonPayload)
  {
    using var doc = JsonDocument.Parse(jsonPayload);
    var properties = doc.RootElement.EnumerateObject().ToList();
    var schema = new ParquetSchema(properties.Select(Field).ToArray());

    using var stream = new MemoryStream();
    using (var writer = await ParquetWriter.CreateAsync(schema, stream))
    using (var group = writer.CreateRowGroup())
    {
      for (var i = 0; i < properties.Count; i++)
        await group.WriteColumnAsync(Column(schema.DataFields[i], properties[i].Value));
    }
    return stream.ToArray();
  }

  private static Field Field(JsonProperty property) =>
    property.Value.ValueKind switch
    {
      JsonValueKind.Number when property.Value.TryGetInt32(out _) => new DataField<int>(
        property.Name
      ),
      JsonValueKind.Number => new DataField<double>(property.Name),
      JsonValueKind.String when Guid.TryParse(property.Value.GetString(), out _) =>
        new DataField<Guid>(property.Name),
      _ => new DataField<string>(property.Name),
    };

  private static DataColumn Column(DataField field, JsonElement value) =>
    field.ClrType == typeof(int) ? new DataColumn(field, new[] { value.GetInt32() })
    : field.ClrType == typeof(double) ? new DataColumn(field, new[] { value.GetDouble() })
    : field.ClrType == typeof(Guid) ? new DataColumn(field, new[] { value.GetGuid() })
    : new DataColumn(field, new[] { value.GetString() });

  protected override IStorageAdapter<IEnumerable<ProbeSampleKitRow>> CreateAdapter(
    string filePath
  ) =>
    Item.Of<IEnumerable<ProbeSampleKitRow>>("Rows")
      .Bind(b => b.Parquet().AtPath(filePath))
      .Binding!.CreateAdapter(BindingContext.Empty.ForItem("Rows"));

  protected override string FileExtension => ".parquet";
}
