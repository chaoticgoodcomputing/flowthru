using System.Text.Json;
using System.Text.Json.Nodes;
using Flowthru.Data.Catalog;
using Flowthru.Data.Schema;
using Flowthru.Data.Storage;

namespace Flowthru.State;

/// <summary>
/// What reading a stored document as raw JSON found. Migrations read the raw
/// document, so a shape the current C# types no longer describe stays
/// readable.
/// </summary>
internal abstract record RawRead
{
  private RawRead() { }

  /// <summary>Nothing is stored.</summary>
  public sealed record Missing : RawRead;

  /// <summary>The stored JSON object.</summary>
  public sealed record Read(JsonObject Document) : RawRead;

  /// <summary>It couldn't be read: <paramref name="Detail"/> says why.</summary>
  public sealed record Failed(string Detail) : RawRead;
}

/// <summary>
/// Reading and writing Flowthru's own documents (the cache manifest, recorded
/// metadata) through the items they're bound to.
/// </summary>
internal static class StoredDocuments
{
  /// <summary>The name of a document's schema-version property.</summary>
  public const string VersionProperty = "SchemaVersion";

  /// <summary>
  /// Where <paramref name="item"/>'s bytes live, when its adapter reads and
  /// writes through a medium that can say; otherwise <c>null</c>.
  /// </summary>
  private static FlowIO<ByteLocation>? ByteLocationOf<T>(IItem<T> item) =>
    item is Item<T> { Storage: IHasStorageMedium { Medium: ISupportsByteLocation located } }
      ? located.LocateBytes()
      : null;

  /// <summary>
  /// Where <paramref name="item"/> is stored, for messages: its file path or
  /// URI when its storage can say, else its label.
  /// </summary>
  public static async Task<string> LocationOfAsync<T>(
    IItem<T> item,
    CancellationToken cancellationToken
  )
  {
    if (ByteLocationOf(item) is not { } locate)
      return item.Label;
    var located = await locate.Run(cancellationToken).ConfigureAwait(false);
    return located switch
    {
      EffResult<ByteLocation>.Success ok => ok.Value.Match(
        local => local.Path,
        remote => remote.Uri.ToString()
      ),
      EffResult<ByteLocation>.Failure => item.Label,
    };
  }

  /// <summary>
  /// The JSON stored for <paramref name="item"/>, read as bytes from where its
  /// binding says they live. A remote location is read through the item's
  /// own medium.
  /// </summary>
  public static async Task<RawRead> ReadRawAsync<T>(
    IItem<T> item,
    CancellationToken cancellationToken
  )
  {
    var exists = await item.Exists().Run(cancellationToken).ConfigureAwait(false);
    switch (exists)
    {
      case EffResult<bool>.Success { Value: false }:
        return new RawRead.Missing();
      case EffResult<bool>.Failure failed:
        return new RawRead.Failed(
          $"its storage couldn't be reached: {failed.Error.Message.TrimEnd('.')}"
        );
    }

    if (ByteLocationOf(item) is not { } locate)
      return new RawRead.Failed(
        "its binding can't say where its bytes live, so Flowthru can't read its raw JSON"
      );
    var located = await locate.Run(cancellationToken).ConfigureAwait(false);
    if (located is not EffResult<ByteLocation>.Success { Value: var location })
      return new RawRead.Failed("its storage couldn't say where the document is");

    try
    {
      string text;
      switch (location)
      {
        case ByteLocation.LocalFile local:
          text = await File.ReadAllTextAsync(local.Path, cancellationToken).ConfigureAwait(false);
          break;
        case ByteLocation.RemoteUri
          when item is Item<T> { Storage: IHasStorageMedium { Medium: var medium } }:
          var opened = await medium.ReadStream().Run(cancellationToken).ConfigureAwait(false);
          if (opened is not EffResult<Stream>.Success { Value: var stream })
            return new RawRead.Failed("its storage couldn't be read");
          using (var reader = new StreamReader(stream))
            text = await reader.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
          break;
        default:
          return new RawRead.Failed("its storage is of a kind Flowthru can't read raw");
      }
      return JsonNode.Parse(text) is JsonObject document
        ? new RawRead.Read(document)
        : new RawRead.Failed("it isn't a JSON object");
    }
    catch (JsonException ex)
    {
      return new RawRead.Failed($"it isn't valid JSON: {ex.Message.TrimEnd('.')}");
    }
    catch (IOException ex)
    {
      return new RawRead.Failed(ex.Message.TrimEnd('.'));
    }
  }

  /// <summary>
  /// <paramref name="document"/>'s schema version; <c>0</c> when it has none.
  /// </summary>
  public static int VersionOf(JsonObject document) =>
    document[VersionProperty] is JsonValue value && value.TryGetValue<int>(out var version)
      ? version
      : 0;

  /// <summary>
  /// <paramref name="document"/> (raw JSON at the current version) as
  /// <typeparamref name="T"/>, read as the JSON binding would read it.
  /// </summary>
  public static T Deserialize<T>(JsonObject document)
    where T : notnull, IStructuredSerializable =>
    document.Deserialize<T>(SingletonJsonAdapter<T>.SerializerOptions())
    ?? throw new JsonException($"The document deserialized to null as {typeof(T).Name}.");

  /// <summary>
  /// Write <paramref name="value"/> to <paramref name="item"/>, through its
  /// binding's staged write when it has one (written aside, then published), so
  /// the stored document is replaced whole or not at all.
  /// </summary>
  public static async Task<EffResult<FlowUnit>> WriteAsync<T>(
    IItem<T> item,
    T value,
    CancellationToken cancellationToken
  )
    where T : notnull
  {
    if ((item as Item<T>)?.Storage is ISupportsStagedWrite<T> { CanStage: true } staging)
    {
      var staged = await staging.Stage(value).Run(cancellationToken).ConfigureAwait(false);
      if (staged is EffResult<IStagedWrite<T>>.Failure stageFailed)
        return new EffResult<FlowUnit>.Failure(stageFailed.Error);
      var write = ((EffResult<IStagedWrite<T>>.Success)staged).Value;
      return await write.Publish().Run(cancellationToken).ConfigureAwait(false);
    }
    return await item.Save(value).Run(cancellationToken).ConfigureAwait(false);
  }
}
