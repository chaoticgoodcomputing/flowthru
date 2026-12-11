using Flowthru.Caching;

namespace Flowthru.Core.Tests.Caching;

/// <summary>
/// Guards the cache manifest's schema version. Since version 3 the manifest
/// holds invalid-item marks, which can't be regenerated, and every version
/// below the current one is discarded on load. Bumping the version would
/// therefore silently drop every project's invalid-item marks.
/// </summary>
public class CacheManifestSchemaTests
{
  [Test]
  public void CurrentVersion_IsThree_UntilInvalidMarksMoveOut()
  {
    Assert.That(
      CacheManifestSchema.CurrentVersion,
      Is.EqualTo(3),
      "Bumping the cache manifest's schema version discards every older manifest, "
        + "and version 3 manifests hold invalid-item marks. Before bumping, move the "
        + "marks into the durable recorded-metadata item and migrate them out of v3 "
        + "manifests with `flowthru migrate`, then update this test."
    );
  }
}
