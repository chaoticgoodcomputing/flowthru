using System.Text.Json.Nodes;

namespace Flowthru.State;

/// <summary>
/// Recorded metadata's upgrade from version 1 to version 2, which adds the
/// ownership records <c>flowthru clean</c> reads. A version 1 document holds
/// no records, so the section starts empty; its invalid marks carry over.
/// </summary>
internal sealed class RecordedMetadataOwnershipUpgrader : IDocumentUpgrader
{
  internal const string OwnedNamespacesProperty = "OwnedNamespaces";

  /// <inheritdoc/>
  public string Document => RecordedMetadataSchema.Document;

  /// <inheritdoc/>
  public int FromVersion => 1;

  /// <inheritdoc/>
  public string Description =>
    "add the ownership records of the namespaces flowthru clean may drop (none yet)";

  /// <inheritdoc/>
  public JsonObject Upgrade(JsonObject document)
  {
    ArgumentNullException.ThrowIfNull(document);
    if (document[OwnedNamespacesProperty] is not JsonObject)
      document[OwnedNamespacesProperty] = new JsonObject();
    return document;
  }
}
