namespace Flowthru.Data.Storage;

/// <summary>
/// The on-disk protocol a directory save uses to swap staged files into
/// place, and the recovery that undoes a swap a crash interrupted.
/// </summary>
/// <remarks>
/// <para>
/// A save with staging directory <c>X</c> (see <see cref="StagedNames.ForDirectory"/>)
/// writes its entries under <c>X</c>, then swaps:
/// </para>
/// <list type="number">
/// <item>create <c>X.replaced</c> (the swap has started) and move every old file into it;</item>
/// <item>for each staged file, mark its target under <c>X.placed</c>, then move it into place;</item>
/// <item>rename <c>X.replaced</c> to <c>X.obsolete</c>: the commit point;</item>
/// <item>delete <c>X</c>, <c>X.placed</c> and <c>X.obsolete</c>.</item>
/// </list>
/// <para>
/// So while <c>X.replaced</c> exists the swap has not committed, and it holds
/// the only copy of the old files: recovery deletes the targets <c>X.placed</c>
/// marks and moves the old files back. Once it is gone, what is left is
/// garbage and can be deleted.
/// </para>
/// </remarks>
internal static class DirectorySwap
{
  /// <summary>Suffix of the directory that marks each target the swap placed.</summary>
  internal const string PlacedSuffix = ".placed";

  /// <summary>Suffix the replaced directory takes once the swap commits.</summary>
  internal const string ObsoleteSuffix = ".obsolete";

  /// <summary>
  /// Swap the staged files into place: the old files matching
  /// <paramref name="filePattern"/> (and any file a staged one replaces) move
  /// aside, the staged files move in, and the swap commits. On failure the
  /// swap is rolled back and the exception propagates.
  /// </summary>
  internal static void Swap(
    string root,
    string filePattern,
    string staging,
    IReadOnlyList<(string Target, string Staged)> staged
  )
  {
    var replacedDir = staging + StagedNames.ReplacedSuffix;
    var placedDir = staging + PlacedSuffix;
    try
    {
      Directory.CreateDirectory(replacedDir);
      var old = Directory
        .EnumerateFiles(root, filePattern)
        .Concat(staged.Select(s => s.Target).Where(File.Exists))
        .Distinct(StringComparer.Ordinal)
        .ToList();
      foreach (var file in old)
        File.Move(file, CreateParent(Mirror(root, file, replacedDir)));
      foreach (var (target, stagedPath) in staged)
      {
        // A per-file adapter that wrote nothing for its entry leaves no file.
        if (!File.Exists(stagedPath))
          continue;
        File.Create(CreateParent(Mirror(root, target, placedDir))).Dispose();
        CreateParent(target);
        File.Move(stagedPath, target);
      }
      Directory.Move(replacedDir, staging + ObsoleteSuffix);
    }
    catch
    {
      TryRecover(root, staging);
      throw;
    }
  }

  /// <summary>
  /// Bring the directory back to a consistent state after a swap with staging
  /// directory <paramref name="staging"/>: roll an uncommitted swap back, then
  /// delete the staging. Throws when an old file can't be restored; the
  /// replaced directory is then left in place so nothing is lost.
  /// </summary>
  internal static void Recover(string root, string staging)
  {
    var replacedDir = staging + StagedNames.ReplacedSuffix;
    var placedDir = staging + PlacedSuffix;
    if (Directory.Exists(replacedDir))
    {
      if (Directory.Exists(placedDir))
      {
        foreach (
          var marker in Directory.EnumerateFiles(placedDir, "*", SearchOption.AllDirectories)
        )
        {
          var target = Path.Combine(root, Path.GetRelativePath(placedDir, marker));
          if (File.Exists(target))
            File.Delete(target);
        }
      }
      foreach (var aside in Directory.EnumerateFiles(replacedDir, "*", SearchOption.AllDirectories))
      {
        var target = Path.Combine(root, Path.GetRelativePath(replacedDir, aside));
        File.Move(aside, CreateParent(target), overwrite: true);
      }
      Directory.Delete(replacedDir, recursive: true);
    }
    DeleteIfExists(staging);
    DeleteIfExists(placedDir);
    DeleteIfExists(staging + ObsoleteSuffix);
  }

  /// <summary><see cref="Recover"/>, swallowing IO failures; the sweep retries.</summary>
  internal static void TryRecover(string root, string staging)
  {
    try
    {
      Recover(root, staging);
    }
    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
    {
      // Best effort; pre-flight's staged-leftover sweep recovers what is left.
    }
  }

  /// <summary>
  /// Recover every interrupted swap inside <paramref name="directory"/>, then
  /// delete the remaining staging directories. A swap any of whose
  /// directories was last written at or after <paramref name="writtenBefore"/>
  /// may belong to a save still running, and is left alone.
  /// </summary>
  internal static void RecoverAll(string directory, DateTimeOffset writtenBefore)
  {
    if (!Directory.Exists(directory))
      return;
    var root = Path.GetFullPath(directory);
    var stagings = Directory
      .EnumerateDirectories(root, StagedNames.DirectoryPattern)
      .GroupBy(BaseStaging, StringComparer.Ordinal)
      .Where(swap => swap.All(part => StagedNames.WrittenBefore(part, writtenBefore)))
      .Select(swap => swap.Key)
      .ToList();
    foreach (var staging in stagings)
      Recover(root, staging);
  }

  private static string BaseStaging(string path)
  {
    foreach (var suffix in new[] { StagedNames.ReplacedSuffix, PlacedSuffix, ObsoleteSuffix })
    {
      if (path.EndsWith(suffix, StringComparison.Ordinal))
        return path[..^suffix.Length];
    }
    return path;
  }

  private static string Mirror(string root, string file, string into) =>
    Path.Combine(into, Path.GetRelativePath(root, file));

  private static string CreateParent(string path)
  {
    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
    return path;
  }

  private static void DeleteIfExists(string path)
  {
    if (Directory.Exists(path))
      Directory.Delete(path, recursive: true);
  }
}
