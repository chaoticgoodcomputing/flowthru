using Flowthru.Caching;
using Flowthru.Data.Schema;

namespace Flowthru.State;

/// <summary>
/// Durable state Flowthru records about a catalog's items: what no run can
/// regenerate. Unlike the cache manifest, which is thrown away when its
/// schema changes, recorded metadata is upgraded through known versions with
/// <c>flowthru migrate</c>, and a version this Flowthru doesn't know is
/// refused, never written over.
/// </summary>
/// <remarks>
/// <para>
/// <strong>Where it lives.</strong> Each catalog's recorded metadata is a
/// bindable item. By default every catalog shares the host's document,
/// <c>.flowthru/metadata.json</c> (rebound with
/// <c>UseRecordedMetadataStorage</c>); a Catalog Developer rebinds their
/// catalog's by overriding <c>BindRecordedMetadata</c>. Several catalogs can
/// share one document: each entry is keyed by item label, and saves merge
/// entry by entry.
/// </para>
/// <para>
/// <strong>Sections.</strong> Each kind of durable state is a typed section:
/// a property of its own, added with a schema bump and an upgrader:
/// <see cref="InvalidItems"/>, then <see cref="OwnedNamespaces"/>, then
/// <see cref="OwnedTables"/>. Recorded table metadata is expected to follow.
/// </para>
/// </remarks>
/// <param name="SchemaVersion">The document's schema version (<see cref="RecordedMetadataSchema"/>).</param>
/// <param name="InvalidItems">Each invalid item's mark, by item label.</param>
public sealed record RecordedMetadata(
  int SchemaVersion,
  IReadOnlyDictionary<string, InvalidItemMark> InvalidItems
) : IStructuredSerializable
{
  private readonly IReadOnlyDictionary<string, OwnershipRecord>? _ownedNamespaces;

  private readonly IReadOnlyDictionary<string, TableOwnershipRecord>? _ownedTables;

  private static readonly IReadOnlyDictionary<string, TableOwnershipRecord> NoTables =
    new Dictionary<string, TableOwnershipRecord>(StringComparer.Ordinal);

  private static readonly IReadOnlyDictionary<string, OwnershipRecord> NoOwners = new Dictionary<
    string,
    OwnershipRecord
  >(StringComparer.Ordinal);

  // The JSON binding builds this record without running its initializers, so
  // a section missing from a stored document leaves the field null; the
  // getter reads that as empty.
  private readonly IReadOnlyDictionary<string, InvalidItemMark>? _invalidItems = InvalidItems;

  private static readonly IReadOnlyDictionary<string, InvalidItemMark> NoMarks = new Dictionary<
    string,
    InvalidItemMark
  >(StringComparer.Ordinal);

  /// <summary>
  /// Items whose stored data failed an Error check, by item label: an
  /// <c>AfterWrite</c> check that couldn't be withheld, or a check
  /// <c>flowthru check</c> ran on an item a step writes. Readers refuse a
  /// marked item until a step rewrites it and its checks pass; nothing else
  /// clears a mark.
  /// </summary>
  public IReadOnlyDictionary<string, InvalidItemMark> InvalidItems
  {
    get => _invalidItems ?? NoMarks;
    init => _invalidItems = value;
  }

  /// <summary>
  /// The namespaces Flowthru created or a user adopted, which
  /// <c>flowthru clean</c> may drop once they are empty, by
  /// <see cref="Flowthru.Data.Storage.StorageNamespace.Key"/>. A namespace
  /// with no record is never dropped.
  /// </summary>
  public IReadOnlyDictionary<string, OwnershipRecord> OwnedNamespaces
  {
    get => _ownedNamespaces ?? NoOwners;
    init => _ownedNamespaces = value;
  }

  /// <summary>
  /// The tables Flowthru created, which <c>flowthru clean</c> may drop, by
  /// <see cref="Flowthru.Data.Storage.StorageTable.Key"/>. A table with no
  /// record is never dropped.
  /// </summary>
  public IReadOnlyDictionary<string, TableOwnershipRecord> OwnedTables
  {
    get => _ownedTables ?? NoTables;
    init => _ownedTables = value;
  }

  /// <summary>An empty document at the current schema version.</summary>
  public static RecordedMetadata Empty { get; } =
    new(RecordedMetadataSchema.CurrentVersion, NoMarks);
}

/// <summary>Schema-version metadata for <see cref="RecordedMetadata"/>.</summary>
public static class RecordedMetadataSchema
{
  /// <summary>
  /// The schema version this build of Flowthru reads and writes. A bump needs
  /// an upgrader from the previous version, registered with the migrator:
  /// recorded metadata is migrated, never discarded.
  /// </summary>
  /// <remarks>
  /// Bump history:
  /// <list type="bullet">
  ///   <item><c>1</c>: invalid-item marks, moved out of the version 3 cache manifest.</item>
  ///   <item><c>2</c>: ownership records of the namespaces <c>flowthru clean</c> may drop.</item>
  ///   <item><c>3</c>: each invalid mark keyed by every check it failed, with the check's definition and the fingerprint of the data it judged.</item>
  ///   <item><c>4</c>: ownership records of the tables Flowthru created; a namespace record from before says its tables went unrecorded.</item>
  /// </list>
  /// </remarks>
  public const int CurrentVersion = 4;

  /// <summary>The document name <c>flowthru migrate</c> and upgraders use for recorded metadata.</summary>
  public const string Document = "flowthru.metadata";
}
