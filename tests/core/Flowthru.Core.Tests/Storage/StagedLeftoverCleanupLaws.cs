using Flowthru.Data.Storage;
using Flowthru.Prelude;
using Flowthru.Tests.Kits;
using Flowthru.Tests.Kits.Storage;

namespace Flowthru.Core.Tests.Storage;

/// <summary>
/// Runs <see cref="ISupportsStagedLeftoverCleanupLaws"/> against
/// <see cref="FileStorageMedium"/>, with leftovers made by staging writes and
/// abandoning them, as a crash between staging and publishing would.
/// </summary>
[LawsSubject(typeof(FileStorageMedium))]
[TestFixture]
public class FileStorageMediumLeftoverCleanupLaws : ISupportsStagedLeftoverCleanupLaws
{
  private const string Target = "data.bin";

  protected override ISupportsStagedLeftoverCleanup CreateCleanup(string directory) =>
    new FileStorageMedium(Path.Combine(directory, Target));

  protected override async Task<IReadOnlyList<string>> PlantLeftovers(string directory)
  {
    Directory.CreateDirectory(directory);
    var before = Directory.GetFileSystemEntries(directory).ToHashSet();
    var medium = new FileStorageMedium(Path.Combine(directory, Target));
    for (var i = 0; i < 2; i++)
      await AbandonStagedWrite(medium);
    return Directory.GetFileSystemEntries(directory).Where(e => !before.Contains(e)).ToList();
  }

  protected override IReadOnlyList<string> PlantUserFiles(string directory) =>
    [
      WriteFile(Path.Combine(directory, Target)),
      WriteFile(Path.Combine(directory, "notes.txt")),
      WriteFile(Path.Combine(directory, $".{Target}.tmp")),
      WriteFile(Path.Combine(directory, $".{Target}.flowthru-staged")),
      WriteFile(Path.Combine(directory, $"{Target}.flowthru-staged-0123")),
      WriteFile(Path.Combine(directory, $".{Target}x.flowthru-staged-0123")),
      // Another file's staging is that file's to sweep.
      WriteFile(Path.Combine(directory, ".other.bin.flowthru-staged-0123")),
      WriteFile(Path.Combine(directory, "sub", $".{Target}.flowthru-staged-0123")),
    ];

  /// <summary>Stage a write to <paramref name="medium"/> and never publish or discard it.</summary>
  internal static async Task AbandonStagedWrite(ISupportsStagedMedium medium)
  {
    var staged = ((EffResult<IStagedMedium>.Success)await medium.Stage().Run()).Value;
    var written = await staged.Medium.WriteStream(new MemoryStream([1, 2, 3])).Run();
    Assert.That(written, Is.InstanceOf<EffResult<FlowUnit>.Success>());
  }
}

/// <summary>
/// Runs <see cref="ISupportsStagedLeftoverCleanupLaws"/> against
/// <see cref="DirectoryStorageAdapter{T}"/>, with the staging directories a
/// save that crashed before its swap, and one that crashed after committing
/// it, leave behind.
/// </summary>
[LawsSubject(typeof(DirectoryStorageAdapter<>))]
[TestFixture]
public class DirectoryStorageAdapterLeftoverCleanupLaws : ISupportsStagedLeftoverCleanupLaws
{
  protected override ISupportsStagedLeftoverCleanup CreateCleanup(string directory) =>
    new DirectoryStorageAdapter<string>(
      directory,
      "*.txt",
      path => new TextFileStorageAdapter(path)
    );

  protected override Task<IReadOnlyList<string>> PlantLeftovers(string directory)
  {
    // Crashed while writing entries: only the staging directory exists.
    var unswapped = StagedNames.ForDirectory(directory);
    WriteFile(Path.Combine(unswapped, "a.txt"));
    WriteFile(Path.Combine(unswapped, "nested", "b.txt"));
    // Crashed after the swap committed, while deleting what it set aside.
    var committed = StagedNames.ForDirectory(directory);
    WriteFile(Path.Combine(committed + DirectorySwap.ObsoleteSuffix, "a.txt"));
    WriteFile(Path.Combine(committed + DirectorySwap.PlacedSuffix, "a.txt"));
    return Task.FromResult<IReadOnlyList<string>>(
      [unswapped, committed + DirectorySwap.ObsoleteSuffix, committed + DirectorySwap.PlacedSuffix]
    );
  }

  protected override IReadOnlyList<string> PlantUserFiles(string directory) =>
    [
      WriteFile(Path.Combine(directory, "a.txt")),
      WriteFile(Path.Combine(directory, "b.txt")),
      WriteFile(Path.Combine(directory, "notes.md")),
      WriteFile(Path.Combine(directory, "sub", "c.txt")),
      WriteFile(Path.Combine(directory, "flowthru-staged-0123", "d.txt")),
      WriteFile(Path.Combine(directory, ".flowthru-staged", "e.txt")),
      WriteFile(Path.Combine(directory, ".flowthru-stagedX", "f.txt")),
      // A file, not a staging directory, whatever its name.
      WriteFile(Path.Combine(directory, ".flowthru-staged-0123")),
    ];
}
