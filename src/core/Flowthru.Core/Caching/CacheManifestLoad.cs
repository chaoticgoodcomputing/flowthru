using System.Diagnostics.CodeAnalysis;

namespace Flowthru.Caching;

/// <summary>
/// What <see cref="CacheManifestStore.LoadAsync"/> found where the cache
/// manifest is stored. A run starts from a <see cref="Missing"/>,
/// <see cref="Current"/> or <see cref="Older"/> manifest. A
/// <see cref="HoldsInvalidMarks"/> one waits for <c>flowthru migrate</c>, a
/// <see cref="Newer"/> or <see cref="Unreadable"/> one is refused, and nothing
/// writes over any of the three.
/// </summary>
public abstract record CacheManifestLoad
{
  private CacheManifestLoad() { }

  /// <summary>No manifest is stored yet: the run starts from an empty one.</summary>
  public sealed record Missing : CacheManifestLoad;

  /// <summary>A manifest at <see cref="CacheManifestSchema.CurrentVersion"/>.</summary>
  /// <param name="Manifest">The stored manifest.</param>
  public sealed record Current(CacheManifest Manifest) : CacheManifestLoad;

  /// <summary>
  /// A manifest at an older schema version that holds nothing durable: it is
  /// cache, so it is discarded. The run starts from an empty manifest and the
  /// first save rebuilds it at the current version.
  /// </summary>
  /// <param name="FoundVersion">The stored manifest's schema version.</param>
  public sealed record Older(int FoundVersion) : CacheManifestLoad;

  /// <summary>
  /// A version 3 manifest that still holds invalid-item marks, which no run
  /// can regenerate. It isn't discarded: <c>flowthru migrate</c> moves the
  /// marks into the recorded metadata and rewrites it at the current version.
  /// Until then runs refuse it, and nothing writes over it.
  /// </summary>
  /// <param name="FoundVersion">The stored manifest's schema version.</param>
  /// <param name="MarkCount">How many invalid-item marks it holds.</param>
  /// <param name="Location">Where the manifest is stored.</param>
  public sealed record HoldsInvalidMarks(int FoundVersion, int MarkCount, string Location)
    : CacheManifestLoad;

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
  /// one when missing or older. <c>false</c> when the manifest is refused or
  /// waits for <c>flowthru migrate</c>.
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
      case HoldsInvalidMarks:
      case Newer:
      case Unreadable:
        manifest = null;
        return false;
      default:
        throw new InvalidOperationException("Unreachable: CacheManifestLoad is a closed sum");
    }
  }
}
