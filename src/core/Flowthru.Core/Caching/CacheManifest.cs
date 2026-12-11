using Flowthru.Data.Schema;

namespace Flowthru.Caching;

/// <summary>
/// Persisted state of Flowthru's cache plan — a per-node-label map of
/// fingerprints recorded the last time each node ran successfully.
/// </summary>
/// <remarks>
/// <para>
/// <strong>What's a node?</strong> Both steps and catalog items live
/// in the same label namespace from the cache plan's point of view.
/// Step entries record the composite hash of <c>CodeVersion</c> + the
/// rolled-up identities of every input; item entries record the leaf
/// fingerprint the item's storage adapter reported on the previous
/// run. The cache-plan walk reads both kinds to decide whether each
/// step is fresh, stale, or uncacheable.
/// </para>
/// <para>
/// <strong>Schema versioning.</strong>
/// <see cref="SchemaVersion"/> is checked on load
/// (<see cref="CacheManifestLoad"/>). The manifest is pure cache: one at an
/// older version is treated as empty and every node re-records on the next
/// successful run. One at a newer version is refused and never written over,
/// so an older Flowthru can't replace a newer one's cache. The one exception
/// is a version 3 manifest still holding invalid-item marks, which are durable
/// state: it waits for <c>flowthru migrate</c> to move them into the
/// recorded metadata (<see cref="State.RecordedMetadata"/>).
/// </para>
/// <para>
/// <strong>Concurrency.</strong> Per-entry
/// <see cref="NodeFingerprint.RecordedAt"/> timestamps allow
/// last-write-wins merge when two runs touch the manifest concurrently.
/// The framework's save path re-loads the on-disk manifest, merges
/// per-entry, and writes the union — no entry from a non-overlapping
/// run is ever dropped.
/// </para>
/// </remarks>
public sealed record CacheManifest(
  int SchemaVersion,
  IReadOnlyDictionary<string, NodeFingerprint> Steps,
  IReadOnlyDictionary<string, NodeFingerprint> Items,
  IReadOnlyDictionary<string, NodeFingerprint> Resources
) : IStructuredSerializable
{
  // The JSON binding builds this record without running its initializers
  // (SchemaActivator), so a key missing from a stored manifest leaves the
  // field null; the getters read that as empty.
  private readonly IReadOnlyDictionary<string, NodeFingerprint>? _steps = Steps;
  private readonly IReadOnlyDictionary<string, NodeFingerprint>? _items = Items;
  private readonly IReadOnlyDictionary<string, NodeFingerprint>? _resources = Resources;

  /// <summary>Each step's composite fingerprint, by step label.</summary>
  public IReadOnlyDictionary<string, NodeFingerprint> Steps
  {
    get => _steps ?? CacheCollections.NoNodes;
    init => _steps = value;
  }

  /// <summary>Each item's leaf fingerprint, cached check outcomes and observed values, by item label.</summary>
  public IReadOnlyDictionary<string, NodeFingerprint> Items
  {
    get => _items ?? CacheCollections.NoNodes;
    init => _items = value;
  }

  /// <summary>An empty manifest at the current schema version.</summary>
  public static CacheManifest Empty { get; } =
    new(
      CacheManifestSchema.CurrentVersion,
      new Dictionary<string, NodeFingerprint>(StringComparer.Ordinal),
      new Dictionary<string, NodeFingerprint>(StringComparer.Ordinal),
      new Dictionary<string, NodeFingerprint>(StringComparer.Ordinal)
    );

  /// <summary>
  /// True iff this manifest's schema matches
  /// <see cref="CacheManifestSchema.CurrentVersion"/>. Loading from
  /// storage goes through <see cref="CacheManifestStore.LoadAsync"/>,
  /// which tells an older manifest (discarded) from a newer one (refused).
  /// </summary>
  /// <remarks>
  /// Modelled as a method, not a property, so the Flowthru JSON
  /// converter (which round-trips every public property) doesn't try
  /// to set a derived getter-only value at deserialization.
  /// </remarks>
  public bool IsCurrentSchema() => SchemaVersion == CacheManifestSchema.CurrentVersion;

  /// <summary>
  /// Cached resource-check outcomes (ADR 0014), keyed by the resource's
  /// display name; only <see cref="NodeFingerprint.Checks"/> is used, since a
  /// resource has no fingerprint. Only checks with a <c>ttl:</c> are reused.
  /// </summary>
  public IReadOnlyDictionary<string, NodeFingerprint> Resources
  {
    get => _resources ?? CacheCollections.NoNodes;
    init => _resources = value;
  }
}

/// <summary>Shared empty maps for manifest fields a stored manifest leaves out.</summary>
internal static class CacheCollections
{
  internal static readonly IReadOnlyDictionary<string, NodeFingerprint> NoNodes = new Dictionary<
    string,
    NodeFingerprint
  >(StringComparer.Ordinal);

  internal static readonly IReadOnlyDictionary<string, CheckCacheEntry> NoChecks = new Dictionary<
    string,
    CheckCacheEntry
  >(StringComparer.Ordinal);

  internal static readonly IReadOnlyDictionary<string, ObservationCacheEntry> NoObservations =
    new Dictionary<string, ObservationCacheEntry>(StringComparer.Ordinal);
}

/// <summary>
/// Schema-version metadata for <see cref="CacheManifest"/>. Bumping the
/// constant discards every project's existing cache, which is safe only
/// because the manifest holds nothing a run can't regenerate: durable state
/// belongs in the recorded metadata (<see cref="State.RecordedMetadata"/>).
/// <c>CacheManifestSchemaTests</c> guards both.
/// </summary>
public static class CacheManifestSchema
{
  /// <summary>
  /// The schema version this build of Flowthru understands. Bump on
  /// any structural change to <see cref="CacheManifest"/>,
  /// <see cref="NodeFingerprint"/>, or the composite-hash derivation.
  /// </summary>
  /// <remarks>
  /// Bump history:
  /// <list type="bullet">
  ///   <item><c>1</c> — Phase 6: single <c>Entries</c> dict of per-step composite hashes.</item>
  ///   <item><c>2</c> — Phase 8: split into <c>Steps</c> and <c>Items</c> so the
  ///     per-DAG-node fingerprinting design has a complete persisted view.</item>
  ///   <item><c>3</c> — ADR 0014: each item entry nests its cached check outcomes
  ///     (<see cref="NodeFingerprint.Checks"/>) and an invalid mark.</item>
  ///   <item><c>4</c> — invalid marks move to the recorded metadata; the manifest
  ///     becomes pure cache. <c>flowthru migrate</c> moves a version 3 manifest's
  ///     marks.</item>
  /// </list>
  /// </remarks>
  public const int CurrentVersion = 4;

  /// <summary>The last schema version whose item entries could hold invalid-item marks.</summary>
  public const int LastVersionWithInvalidMarks = 3;

  /// <summary>The document name <c>flowthru migrate</c> and upgraders use for the cache manifest.</summary>
  public const string Document = "flowthru.cache";
}
