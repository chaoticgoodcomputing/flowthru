using System.Text.Json.Nodes;
using Flowthru.State;

namespace Flowthru.Caching;

/// <summary>
/// The cache manifest's upgrade from version 3, the last to hold invalid-item
/// marks, to version 4, which is pure cache. It runs only once the marks have
/// moved to the recorded metadata; the cached fingerprints and check outcomes
/// carry over, so the cache stays warm.
/// </summary>
internal sealed class CacheManifestUpgrader : IDocumentUpgrader
{
  private const string ItemsProperty = "Items";
  private const string InvalidProperty = "Invalid";

  /// <inheritdoc/>
  public string Document => CacheManifestSchema.Document;

  /// <inheritdoc/>
  public int FromVersion => CacheManifestSchema.LastVersionWithInvalidMarks;

  /// <inheritdoc/>
  public string Description => "the cache manifest no longer holds invalid-item marks";

  /// <inheritdoc/>
  /// <exception cref="InvalidOperationException">An item entry still holds an invalid mark.</exception>
  public JsonObject Upgrade(JsonObject document)
  {
    if (InvalidMarksOf(document) is { Count: > 0 } left)
      throw new InvalidOperationException(
        $"The cache manifest still holds invalid-item marks on {string.Join(", ", left.Keys)}; "
          + "move them to the recorded metadata first."
      );
    return document;
  }

  /// <summary>Each item entry's invalid mark in a version 3 manifest, by item label.</summary>
  internal static IReadOnlyDictionary<string, JsonObject> InvalidMarksOf(JsonObject manifest)
  {
    var marks = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
    if (manifest[ItemsProperty] is not JsonObject items)
      return marks;
    foreach (var (label, entry) in items)
    {
      if (entry is JsonObject { } fields && fields[InvalidProperty] is JsonObject mark)
        marks[label] = mark;
    }
    return marks;
  }

  /// <summary>Remove the invalid marks of <paramref name="labels"/> from a version 3 manifest.</summary>
  internal static void RemoveInvalidMarks(JsonObject manifest, IEnumerable<string> labels)
  {
    if (manifest[ItemsProperty] is not JsonObject items)
      return;
    foreach (var label in labels)
    {
      if (items[label] is JsonObject entry)
        entry.Remove(InvalidProperty);
    }
  }
}
