using System.Text.Json.Nodes;

namespace Flowthru.State;

/// <summary>
/// A versioned document an extension persists (durable state such as a local
/// store's data, not regenerable cache), offered to <c>flowthru migrate</c>.
/// Its schema version is the document's <c>SchemaVersion</c> property.
/// </summary>
/// <remarks>
/// Register one with <c>RegisterVersionedDocument</c> on the Flowthru builder,
/// with an <see cref="IDocumentUpgrader"/> for every version step from the
/// oldest a user may hold up to <see cref="CurrentVersion"/>. Flowthru's own
/// documents, the cache manifest and each catalog's recorded metadata, are
/// registered by Core.
/// </remarks>
public interface IVersionedDocument
{
  /// <summary>
  /// The document's name, shared by every copy of it and by its upgraders
  /// (<see cref="IDocumentUpgrader.Document"/>), e.g. <c>"flowthru.cache"</c>.
  /// </summary>
  string Document { get; }

  /// <summary>Where this copy is stored, for the plan: a file path, URI or label.</summary>
  string Location { get; }

  /// <summary>The schema version this build reads and writes.</summary>
  int CurrentVersion { get; }

  /// <summary>The stored document as raw JSON; <c>null</c> when none is stored.</summary>
  Task<JsonObject?> ReadAsync(CancellationToken cancellationToken);

  /// <summary>
  /// Replace the stored document with <paramref name="document"/>, at
  /// <see cref="CurrentVersion"/>, whole or not at all (a staged or atomic
  /// write): <c>flowthru migrate</c> keeps no backup.
  /// </summary>
  Task WriteAsync(JsonObject document, CancellationToken cancellationToken);
}
