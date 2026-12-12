using System.Runtime.CompilerServices;
using Flowthru.Data.Storage;
using Flowthru.Tests.Kits;
using Flowthru.Tests.Kits.Storage;

namespace Flowthru.Core.Tests.Storage;

/// <summary>
/// Runs <see cref="ISupportsByteLocationLaws"/> against
/// <see cref="FileStorageMedium"/>. The present probe is a seeded temp
/// file; the absent probe is a path nothing has been written to.
/// </summary>
[LawsSubject(typeof(FileStorageMedium))]
[TestFixture]
public class FileStorageMediumByteLocationLaws : ISupportsByteLocationLaws
{
  private string _tempDir = null!;

  [SetUp]
  public void SetUp()
  {
    _tempDir = Path.Combine(Path.GetTempPath(), $"flowthru-loc-laws-{Guid.NewGuid():N}");
    Directory.CreateDirectory(_tempDir);
  }

  [TearDown]
  public void TearDown()
  {
    if (Directory.Exists(_tempDir))
    {
      try
      {
        Directory.Delete(_tempDir, recursive: true);
      }
      catch
      { /* best effort */
      }
    }
  }

  protected override ISupportsByteLocation CreateProbe()
  {
    var path = Path.Combine(_tempDir, $"probe-{Guid.NewGuid():N}.bin");
    File.WriteAllBytes(path, new byte[] { 1, 2, 3, 4 });
    return new FileStorageMedium(path);
  }

  protected override ISupportsByteLocation CreateAbsentProbe() =>
    new FileStorageMedium(Path.Combine(_tempDir, $"absent-{Guid.NewGuid():N}.bin"));
}
