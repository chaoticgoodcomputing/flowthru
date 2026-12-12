using Flowthru.Data.Storage;
using Flowthru.Prelude;

namespace Flowthru.Tests.Kits.Storage;

/// <summary>
/// Shared laws every <see cref="ISupportsStagedLeftoverCleanup"/> must
/// satisfy: the sweep removes the staging an earlier run left behind, and
/// only that. Files a user put there, including ones whose names look like
/// staging, survive byte for byte; staging written since the cutoff the sweep
/// is given survives too; the sweep succeeds when there is nothing to remove,
/// when the location doesn't exist yet, and when run twice.
/// </summary>
/// <remarks>
/// <para>
/// Pre-flight runs the sweep on every output item before the run writes, so a
/// sweep that deletes a user's file loses data on an ordinary run.
/// </para>
/// <para>
/// A subclass binds the sweep to a location under <see cref="Root"/>
/// (<see cref="CreateCleanup"/>), plants what a crashed run leaves behind
/// (<see cref="PlantLeftovers"/>, staging the way the store really does where
/// it can) and plants the user's files beside it (<see cref="PlantUserFiles"/>).
/// </para>
/// </remarks>
[LawsFor(typeof(ISupportsStagedLeftoverCleanup))]
public abstract class ISupportsStagedLeftoverCleanupLaws
{
  /// <summary>An empty directory, fresh per test, holding the location under test.</summary>
  protected string Root { get; private set; } = null!;

  [SetUp]
  public void CreateRoot()
  {
    Root = Path.Combine(Path.GetTempPath(), $"flowthru-leftover-laws-{Guid.NewGuid():N}");
    Directory.CreateDirectory(Root);
  }

  [TearDown]
  public void DeleteRoot()
  {
    if (Directory.Exists(Root))
      Directory.Delete(Root, recursive: true);
  }

  /// <summary>
  /// The sweep under test, for a location inside <paramref name="directory"/>,
  /// which may not exist. Calls with the same directory name the same location.
  /// </summary>
  protected abstract ISupportsStagedLeftoverCleanup CreateCleanup(string directory);

  /// <summary>
  /// Leave behind in <paramref name="directory"/> what crashed writes to the
  /// location would, and return the paths (files or directories) the sweep
  /// must remove.
  /// </summary>
  protected abstract Task<IReadOnlyList<string>> PlantLeftovers(string directory);

  /// <summary>
  /// Write the user's files in <paramref name="directory"/>: the location's
  /// own data, unrelated files, and files whose names resemble staging but
  /// aren't this location's. Returns their paths; the sweep must keep each.
  /// </summary>
  protected abstract IReadOnlyList<string> PlantUserFiles(string directory);

  /// <summary>Write <paramref name="path"/>, creating its directory, with content unique to it.</summary>
  protected static string WriteFile(string path)
  {
    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
    File.WriteAllText(path, $"user content of {Path.GetFileName(path)}");
    return path;
  }

  private string Location => Path.Combine(Root, "location");

  private static async Task Ok(FlowIO<FlowUnit> io)
  {
    var result = await io.Run();
    Assert.That(
      result,
      Is.InstanceOf<EffResult<FlowUnit>.Success>(),
      () => $"Expected the sweep to succeed, got {result}."
    );
  }

  private static Dictionary<string, byte[]> Snapshot(IEnumerable<string> files) =>
    files.ToDictionary(f => f, File.ReadAllBytes);

  private static bool Present(string path) => File.Exists(path) || Directory.Exists(path);

  /// <summary>Every leftover is gone after the sweep.</summary>
  [Test]
  public async Task RemovesStagedLeftoversLaw()
  {
    var leftovers = await PlantLeftovers(Location);
    Assert.That(leftovers, Is.Not.Empty, "PlantLeftovers must leave something to remove.");
    Assert.That(leftovers.All(Present), Is.True, "Every planted leftover must exist.");

    await Ok(CreateCleanup(Location).RemoveStagedLeftovers(DateTimeOffset.MaxValue));

    Assert.That(leftovers.Where(Present), Is.Empty, "The sweep left staging behind.");
  }

  /// <summary>The user's files, look-alikes included, survive the sweep byte for byte.</summary>
  [Test]
  public async Task NeverRemovesUserFilesLaw()
  {
    var userFiles = PlantUserFiles(Location);
    var before = Snapshot(userFiles);
    var leftovers = await PlantLeftovers(Location);

    await Ok(CreateCleanup(Location).RemoveStagedLeftovers(DateTimeOffset.MaxValue));

    Assert.That(leftovers.Where(Present), Is.Empty, "The sweep left staging behind.");
    Assert.That(userFiles.Where(f => !File.Exists(f)), Is.Empty, "The sweep removed user files.");
    Assert.That(Snapshot(userFiles), Is.EquivalentTo(before), "The sweep changed user files.");
  }

  /// <summary>
  /// Staging last written at or after the cutoff is kept: another run that
  /// holds the state lock may still be writing it, and will publish it.
  /// </summary>
  [Test]
  public async Task KeepsStagingWrittenSinceTheCutoffLaw()
  {
    // File times can be as coarse as two seconds.
    var cutoff = DateTimeOffset.UtcNow - TimeSpan.FromSeconds(5);
    var leftovers = await PlantLeftovers(Location);

    await Ok(CreateCleanup(Location).RemoveStagedLeftovers(cutoff));

    Assert.That(leftovers.Where(p => !Present(p)), Is.Empty, "The sweep removed live staging.");
  }

  /// <summary>With no staging to remove, the sweep succeeds and changes nothing.</summary>
  [Test]
  public async Task SucceedsWithNothingToRemoveLaw()
  {
    var userFiles = PlantUserFiles(Location);
    var before = Snapshot(userFiles);

    await Ok(CreateCleanup(Location).RemoveStagedLeftovers(DateTimeOffset.MaxValue));

    Assert.That(Snapshot(userFiles), Is.EquivalentTo(before));
  }

  /// <summary>When the location's directory doesn't exist, the sweep succeeds and creates nothing.</summary>
  [Test]
  public async Task SucceedsWhenTheLocationIsMissingLaw()
  {
    var missing = Path.Combine(Root, "missing", "deeper");

    await Ok(CreateCleanup(missing).RemoveStagedLeftovers(DateTimeOffset.MaxValue));

    Assert.That(Directory.Exists(Path.Combine(Root, "missing")), Is.False);
  }

  /// <summary>A second sweep finds nothing and still succeeds.</summary>
  [Test]
  public async Task SweepingTwiceSucceedsLaw()
  {
    var userFiles = PlantUserFiles(Location);
    var before = Snapshot(userFiles);
    await PlantLeftovers(Location);
    var cleanup = CreateCleanup(Location);

    await Ok(cleanup.RemoveStagedLeftovers(DateTimeOffset.MaxValue));
    await Ok(cleanup.RemoveStagedLeftovers(DateTimeOffset.MaxValue));

    Assert.That(Snapshot(userFiles), Is.EquivalentTo(before));
  }
}
