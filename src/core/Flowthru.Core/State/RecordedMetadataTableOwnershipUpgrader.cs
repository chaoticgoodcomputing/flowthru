using System.Text.Json.Nodes;

namespace Flowthru.State;

/// <summary>
/// Recorded metadata's upgrade from version 3 to version 4, which adds the
/// ownership records of the tables Flowthru creates. A version 3 document
/// recorded only namespaces, so the table section starts empty. Each
/// namespace record carries over; one Flowthru created is marked as having
/// its tables unrecorded, so <c>flowthru clean</c> can still treat the
/// declared items' tables in it as Flowthru's (<see cref="OwnershipRecord.TablesUnrecorded"/>).
/// An adopted namespace isn't marked: Flowthru never owned its tables.
/// </summary>
internal sealed class RecordedMetadataTableOwnershipUpgrader : IDocumentUpgrader
{
  internal const string OwnedTablesProperty = "OwnedTables";
  private const string TablesUnrecordedProperty = "TablesUnrecorded";
  private const string OriginProperty = "Origin";

  // OwnershipOrigin.Created as stored; upgraders read and write raw JSON,
  // never the current C# types.
  private const string Created = "Created";

  /// <inheritdoc/>
  public string Document => RecordedMetadataSchema.Document;

  /// <inheritdoc/>
  public int FromVersion => 3;

  /// <inheritdoc/>
  public string Description =>
    "add the ownership records of the tables flowthru clean may drop (none yet), and mark each "
    + "namespace Flowthru created as holding tables it didn't record";

  /// <inheritdoc/>
  public JsonObject Upgrade(JsonObject document)
  {
    ArgumentNullException.ThrowIfNull(document);
    if (
      document[RecordedMetadataOwnershipUpgrader.OwnedNamespacesProperty] is JsonObject namespaces
    )
    {
      foreach (var (key, node) in namespaces)
      {
        if (node is not JsonObject record)
          throw new InvalidOperationException(
            $"The ownership record of namespace '{key}' isn't an object."
          );
        if (record[OriginProperty]?.GetValue<string>() == Created)
          record[TablesUnrecordedProperty] = true;
      }
    }
    if (document[OwnedTablesProperty] is not JsonObject)
      document[OwnedTablesProperty] = new JsonObject();
    return document;
  }
}
