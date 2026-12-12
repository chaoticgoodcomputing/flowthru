using System.Reflection;
using Flowthru.Caching;
using Flowthru.State;

namespace Flowthru.Core.Tests.Caching;

/// <summary>
/// Guards the cache manifest's schema version. Since version 4 the manifest
/// is pure cache: invalid-item marks live in the recorded-metadata item, and
/// version 3 manifests holding marks wait for <c>flowthru migrate</c>.
/// </summary>
public class CacheManifestSchemaTests
{
  [Test]
  public void CurrentVersion_IsFour_TheFirstWithoutInvalidMarks()
  {
    Assert.That(
      CacheManifestSchema.CurrentVersion,
      Is.EqualTo(4),
      "Bumping the cache manifest's schema version discards every older manifest. "
        + "That is safe only while the manifest holds nothing a run can't regenerate: "
        + "durable state belongs in the recorded-metadata item. Check that, then update "
        + "this test."
    );
  }

  [Test]
  public void TheManifestHoldsNoInvalidMarks()
  {
    // Durable state moved to RecordedMetadata; a field carrying it back into
    // the cache would be discarded with the cache.
    var markProperties = new[] { typeof(CacheManifest), typeof(NodeFingerprint) }
      .SelectMany(t => t.GetProperties(BindingFlags.Public | BindingFlags.Instance))
      .Where(p => p.PropertyType == typeof(InvalidItemMark))
      .Select(p => $"{p.DeclaringType!.Name}.{p.Name}");

    Assert.That(markProperties, Is.Empty);
    Assert.That(
      typeof(RecordedMetadata).GetProperty(nameof(RecordedMetadata.InvalidItems)),
      Is.Not.Null
    );
  }
}
