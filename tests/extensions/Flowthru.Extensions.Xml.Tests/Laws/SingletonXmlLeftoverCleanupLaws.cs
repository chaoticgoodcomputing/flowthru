using Flowthru.Data.Storage;
using Flowthru.Data.Storage.Xml;
using Flowthru.Extensions.Xml.Tests.Fixtures;
using Flowthru.Prelude;
using Flowthru.Tests.Kits;
using Flowthru.Tests.Kits.Storage;

namespace Flowthru.Extensions.Xml.Tests.Laws;

/// <summary>
/// Runs <see cref="ISupportsStagedLeftoverCleanupLaws"/> against
/// <see cref="SingletonXmlAdapter{T}"/>. Its saves stage through a file
/// medium on the same path, so the leftovers are that medium's abandoned
/// staged writes.
/// </summary>
[LawsSubject(typeof(SingletonXmlAdapter<>))]
[TestFixture]
[Category("Xml")]
[Category("Laws")]
public class SingletonXmlLeftoverCleanupLaws : ISupportsStagedLeftoverCleanupLaws
{
  private const string Target = "doc.xml";

  protected override ISupportsStagedLeftoverCleanup CreateCleanup(string directory) =>
    new SingletonXmlAdapter<XmlTestItem>(Path.Combine(directory, Target));

  protected override async Task<IReadOnlyList<string>> PlantLeftovers(string directory)
  {
    Directory.CreateDirectory(directory);
    var before = Directory.GetFileSystemEntries(directory).ToHashSet();
    var medium = new FileStorageMedium(Path.Combine(directory, Target));
    for (var i = 0; i < 2; i++)
    {
      var staged = ((EffResult<IStagedMedium>.Success)await medium.Stage().Run()).Value;
      await staged.Medium.WriteStream(new MemoryStream("<x/>"u8.ToArray())).Run();
    }
    return Directory.GetFileSystemEntries(directory).Where(e => !before.Contains(e)).ToList();
  }

  protected override IReadOnlyList<string> PlantUserFiles(string directory) =>
    [
      WriteFile(Path.Combine(directory, Target)),
      WriteFile(Path.Combine(directory, "other.xml")),
      WriteFile(Path.Combine(directory, $".{Target}.bak")),
      WriteFile(Path.Combine(directory, $"{Target}.flowthru-staged-0123")),
      WriteFile(Path.Combine(directory, ".other.xml.flowthru-staged-0123")),
      WriteFile(Path.Combine(directory, "sub", $".{Target}.flowthru-staged-0123")),
    ];
}
