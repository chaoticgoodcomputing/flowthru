using System.Text.Json.Nodes;
using Flowthru.State;

namespace Flowthru.Core.Tests.State;

/// <summary>
/// A versioned document an extension might persist, <c>test.sheets</c>, kept
/// in a JSON file and written atomically: a temporary file moved over it.
/// </summary>
internal sealed class FileDocument(string path, int current) : IVersionedDocument
{
  public string Document => "test.sheets";

  public string Location => path;

  public int CurrentVersion => current;

  public async Task<JsonObject?> ReadAsync(CancellationToken cancellationToken) =>
    File.Exists(path)
      ? JsonNode.Parse(await File.ReadAllTextAsync(path, cancellationToken))!.AsObject()
      : null;

  public async Task WriteAsync(JsonObject document, CancellationToken cancellationToken)
  {
    var staged = $"{path}.{Guid.NewGuid():N}.tmp";
    await File.WriteAllTextAsync(staged, document.ToJsonString(), cancellationToken);
    File.Move(staged, path, overwrite: true);
  }
}

/// <summary>An upgrader for <see cref="FileDocument"/> that renames one property.</summary>
internal sealed class RenameUpgrader(int from, string oldName, string newName) : IDocumentUpgrader
{
  public string Document => "test.sheets";

  public int FromVersion => from;

  public string Description => $"rename {oldName} to {newName}";

  /// <exception cref="InvalidOperationException">The document has no <c>oldName</c> property.</exception>
  public JsonObject Upgrade(JsonObject document)
  {
    var value =
      document[oldName]?.DeepClone()
      ?? throw new InvalidOperationException($"The document has no '{oldName}' to rename.");
    document.Remove(oldName);
    document[newName] = value;
    return document;
  }
}
