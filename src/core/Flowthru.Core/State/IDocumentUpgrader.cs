using System.Text.Json.Nodes;

namespace Flowthru.State;

/// <summary>
/// Upgrades a versioned document Flowthru or an extension persists by one
/// schema version, from <see cref="FromVersion"/> to the next, for
/// <c>flowthru migrate</c>. The migrator chains upgraders in version order and
/// stamps the new version on the result.
/// </summary>
/// <remarks>
/// <para>
/// An upgrader works on the <strong>raw JSON</strong> the older version
/// wrote, never on the current C# types: those describe only the newest shape,
/// and an old document must stay readable after they change.
/// </para>
/// <para>
/// Register one with <c>RegisterDocumentUpgrader</c> on the Flowthru builder,
/// alongside the document it upgrades (<see cref="IVersionedDocument"/>).
/// </para>
/// </remarks>
public interface IDocumentUpgrader
{
  /// <summary>
  /// The document this upgrader applies to; matches
  /// <see cref="IVersionedDocument.Document"/>.
  /// </summary>
  string Document { get; }

  /// <summary>The version it upgrades from; the result is at the next version.</summary>
  int FromVersion { get; }

  /// <summary>What the step changes, as a short phrase, for the plan <c>flowthru migrate</c> shows.</summary>
  string Description { get; }

  /// <summary>
  /// <paramref name="document"/>, at <see cref="FromVersion"/>, rewritten in
  /// the next version's shape. It may be changed in place and returned. Throw
  /// when it can't be upgraded; the migrator then writes nothing.
  /// </summary>
  JsonObject Upgrade(JsonObject document);
}
