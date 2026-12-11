namespace Flowthru.Data.Storage;

/// <summary>
/// Temp-file-then-rename: write a whole file to a hidden staging sibling,
/// then rename it over the target, so the target only ever holds a complete
/// write. The staging name is <see cref="StagedNames.ForFile"/>'s, so a
/// crash mid-write leaves a hidden file Flowthru recognizes (pre-flight
/// removes the ones beside an item's own location). Extensions that write
/// whole files (a local object store, a download cache, metadata output)
/// use it so they leave the same recognizable leftovers.
/// </summary>
public static class AtomicFileWrite
{
  /// <summary>
  /// Run <paramref name="write"/> against a fresh staging file beside
  /// <paramref name="target"/> (creating its directory), then rename it over
  /// the target. On failure the staging file is deleted, the target is left
  /// as it was, and the exception propagates.
  /// </summary>
  public static async Task WriteAsync(
    string target,
    Func<Stream, CancellationToken, Task> write,
    CancellationToken ct
  )
  {
    var directory = Path.GetDirectoryName(target);
    if (!string.IsNullOrEmpty(directory))
      Directory.CreateDirectory(directory);

    var staging = StagedNames.ForFile(target);
    try
    {
      await using (
        var stream = new FileStream(
          staging,
          FileMode.Create,
          FileAccess.Write,
          FileShare.None,
          bufferSize: 4096,
          useAsync: true
        )
      )
      {
        await write(stream, ct).ConfigureAwait(false);
        await stream.FlushAsync(ct).ConfigureAwait(false);
      }
      File.Move(staging, target, overwrite: true);
    }
    catch
    {
      try
      {
        if (File.Exists(staging))
          File.Delete(staging);
      }
      catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
      {
        // Best effort; pre-flight sweeps leftover staging.
      }
      throw;
    }
  }
}
