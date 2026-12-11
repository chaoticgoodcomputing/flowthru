using System.Diagnostics.CodeAnalysis;

namespace Flowthru.Caching;

/// <summary>
/// What <see cref="CacheManifestStore.LoadAsync"/> found where the cache
/// manifest is stored. A run starts from a <see cref="Missing"/>,
/// <see cref="Current"/> or <see cref="Older"/> manifest; a
/// <see cref="Newer"/> or <see cref="Unreadable"/> one is refused, and nothing
/// writes over it.
/// </summary>
/// <remarks>
/// The manifest holds invalid-item marks, which no run can regenerate, so a
/// manifest this Flowthru can't read is kept as it is rather than replaced
/// with an empty one.
/// </remarks>
public abstract record CacheManifestLoad
{
  private CacheManifestLoad() { }

  /// <summary>No manifest is stored yet: the run starts from an empty one.</summary>
  public sealed record Missing : CacheManifestLoad;

  /// <summary>A manifest at <see cref="CacheManifestSchema.CurrentVersion"/>.</summary>
  /// <param name="Manifest">The stored manifest.</param>
  public sealed record Current(CacheManifest Manifest) : CacheManifestLoad;

  /// <summary>
  /// A manifest at an older schema version. Versions before 3 hold no
  /// invalid-item marks, so it is discarded: the run starts from an empty
  /// manifest and the first save rebuilds it at the current version.
  /// </summary>
  /// <param name="FoundVersion">The stored manifest's schema version.</param>
  public sealed record Older(int FoundVersion) : CacheManifestLoad;

  /// <summary>
  /// A manifest a newer Flowthru wrote, at a schema version this one doesn't
  /// understand. Refused.
  /// </summary>
  /// <param name="FoundVersion">The stored manifest's schema version.</param>
  /// <param name="Location">Where the manifest is stored.</param>
  public sealed record Newer(int FoundVersion, string Location) : CacheManifestLoad;

  /// <summary>
  /// A manifest that couldn't be read: corrupt, truncated, carrying no schema
  /// version, or on storage that failed. Refused.
  /// </summary>
  /// <param name="Detail">Why it couldn't be read.</param>
  /// <param name="Location">Where the manifest is stored.</param>
  public sealed record Unreadable(string Detail, string Location) : CacheManifestLoad;

  /// <summary>
  /// The manifest a run starts from: the stored one when current, an empty
  /// one when missing or older. <c>false</c> when the manifest is refused.
  /// </summary>
  public bool TryGetManifest([NotNullWhen(true)] out CacheManifest? manifest)
  {
    switch (this)
    {
      case Current current:
        manifest = current.Manifest;
        return true;
      case Missing:
      case Older:
        manifest = CacheManifest.Empty;
        return true;
      case Newer:
      case Unreadable:
        manifest = null;
        return false;
      default:
        throw new InvalidOperationException("Unreachable: CacheManifestLoad is a closed sum");
    }
  }
}
