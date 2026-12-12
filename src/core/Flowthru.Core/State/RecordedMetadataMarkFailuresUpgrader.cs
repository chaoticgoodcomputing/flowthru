using System.Text.Json.Nodes;

namespace Flowthru.State;

/// <summary>
/// Recorded metadata's upgrade from version 2 to version 3, which keys each
/// invalid mark by the checks it failed. A version 2 mark named one failed
/// check; it becomes a mark with that one entry. What version 2 didn't record
/// stays unknown rather than guessed: the entry's definition hash is empty,
/// its fingerprint absent, and its timing <c>AfterWrite</c>, the only timing
/// that set a mark then.
/// </summary>
internal sealed class RecordedMetadataMarkFailuresUpgrader : IDocumentUpgrader
{
  private const string InvalidItemsProperty = "InvalidItems";
  private const string FailuresProperty = "Failures";
  private const string RecordedAtProperty = "RecordedAt";

  // CheckAt.AfterWrite as stored; upgraders read and write raw JSON, never
  // the current C# types.
  private const string AfterWrite = "after-write";

  /// <inheritdoc/>
  public string Document => RecordedMetadataSchema.Document;

  /// <inheritdoc/>
  public int FromVersion => 2;

  /// <inheritdoc/>
  public string Description =>
    "key each invalid mark by the checks it failed, keeping the failed check it named";

  /// <inheritdoc/>
  public JsonObject Upgrade(JsonObject document)
  {
    ArgumentNullException.ThrowIfNull(document);
    if (document[InvalidItemsProperty] is not JsonObject marks)
      return document;
    foreach (var label in marks.Select(m => m.Key).ToList())
    {
      if (marks[label] is not JsonObject mark)
        throw new InvalidOperationException($"The invalid mark of '{label}' isn't an object.");
      marks[label] = UpgradeMark(label, mark);
    }
    return document;
  }

  /// <summary>
  /// A mark in the version 1 and 2 shape (<c>CheckId</c>, <c>CheckLabel</c>,
  /// <c>Detail</c>, <c>RecordedAt</c>), the shape the version 3 cache manifest
  /// held too, as a version 3 mark with one entry.
  /// </summary>
  /// <exception cref="InvalidOperationException">The mark names no check id, so it can't be keyed.</exception>
  internal static JsonObject UpgradeMark(string itemLabel, JsonObject mark)
  {
    if (mark["CheckId"]?.GetValue<string>() is not { Length: > 0 } checkId)
      throw new InvalidOperationException(
        $"The invalid mark of '{itemLabel}' names no check id, so it can't be keyed by its check."
      );
    var recordedAt = mark[RecordedAtProperty]?.DeepClone();
    return new JsonObject
    {
      [FailuresProperty] = new JsonObject
      {
        [checkId] = new JsonObject
        {
          ["CheckLabel"] = mark["CheckLabel"]?.DeepClone() ?? checkId,
          ["DefinitionHash"] = "",
          ["Timing"] = AfterWrite,
          ["Detail"] = mark["Detail"]?.DeepClone() ?? "",
          [RecordedAtProperty] = recordedAt?.DeepClone(),
        },
      },
      [RecordedAtProperty] = recordedAt,
    };
  }
}
