using System.Text;

namespace Flowthru.Data.Storage;

/// <summary>
/// A state-lock record kept in a local file (<see cref="ISupportsStateLock"/>
/// for <see cref="FileStorageMedium"/>). Every read and write opens the file
/// with an exclusive operating-system lock (<see cref="FileShare.None"/>),
/// held only for the read, compare and write, so the compare-and-set is
/// atomic across processes on one machine. A process that dies mid-write
/// releases it with its handles.
/// </summary>
/// <remarks>
/// The file holds a first line with a random version token, then the
/// content. An empty file (left by a create that never wrote) is no record.
/// .NET's file-locking switch (<c>DOTNET_SYSTEM_IO_DISABLEFILELOCKING</c>)
/// turns the operating-system lock off, and with it the atomicity.
/// </remarks>
internal static class LocalLockFile
{
  private static readonly TimeSpan ContentionBudget = TimeSpan.FromSeconds(10);

  public static async Task<StateLockRecord?> ReadAsync(string path, CancellationToken ct)
  {
    if (!File.Exists(path))
      return null;
    try
    {
      return await WithExclusiveAsync(
          path,
          FileMode.Open,
          async stream => Parse(await ReadAllAsync(stream, ct).ConfigureAwait(false)),
          ct
        )
        .ConfigureAwait(false);
    }
    catch (FileNotFoundException)
    {
      return null;
    }
  }

  public static Task<bool> WriteAsync(
    string path,
    string content,
    string? expectedVersion,
    CancellationToken ct
  )
  {
    var directory = Path.GetDirectoryName(path);
    if (!string.IsNullOrEmpty(directory))
      Directory.CreateDirectory(directory);
    return WithExclusiveAsync(
      path,
      FileMode.OpenOrCreate,
      async stream =>
      {
        var current = Parse(await ReadAllAsync(stream, ct).ConfigureAwait(false));
        if (current?.Version != expectedVersion)
          return false;
        var bytes = Encoding.UTF8.GetBytes($"{Guid.NewGuid():N}\n{content}");
        stream.SetLength(0);
        stream.Position = 0;
        await stream.WriteAsync(bytes, ct).ConfigureAwait(false);
        await stream.FlushAsync(ct).ConfigureAwait(false);
        stream.Flush(flushToDisk: true);
        return true;
      },
      ct
    );
  }

  private static StateLockRecord? Parse(string text)
  {
    if (text.Length == 0)
      return null;
    var newline = text.IndexOf('\n', StringComparison.Ordinal);
    return newline < 0
      ? new StateLockRecord("", text)
      : new StateLockRecord(text[(newline + 1)..], text[..newline]);
  }

  private static async Task<string> ReadAllAsync(FileStream stream, CancellationToken ct)
  {
    stream.Position = 0;
    using var reader = new StreamReader(stream, Encoding.UTF8, leaveOpen: true);
    return await reader.ReadToEndAsync(ct).ConfigureAwait(false);
  }

  private static async Task<T> WithExclusiveAsync<T>(
    string path,
    FileMode mode,
    Func<FileStream, Task<T>> body,
    CancellationToken ct
  )
  {
    var deadline = DateTime.UtcNow + ContentionBudget;
    var delay = 2;
    while (true)
    {
      FileStream stream;
      try
      {
        stream = new FileStream(path, mode, FileAccess.ReadWrite, FileShare.None);
      }
      catch (IOException ex)
        when (ex is not FileNotFoundException and not DirectoryNotFoundException
          && DateTime.UtcNow < deadline
        )
      {
        // Another process (or thread) holds the file for its own
        // compare-and-set, which takes a moment: try again.
        await Task.Delay(Random.Shared.Next(1, delay + 1), ct).ConfigureAwait(false);
        delay = Math.Min(delay * 2, 50);
        continue;
      }
      await using (stream.ConfigureAwait(false))
        return await body(stream).ConfigureAwait(false);
    }
  }
}
