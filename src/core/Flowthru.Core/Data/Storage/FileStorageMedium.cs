using System.Security.Cryptography;
using System.Text;
using Flowthru.Validation.Runtime;

namespace Flowthru.Data.Storage;

/// <summary>
/// Storage medium for file-based I/O. Reads and writes raw byte streams
/// to a file path; performs atomic writes via temp file plus rename.
/// </summary>
/// <remarks>
/// Thread-safe for reads. Concurrent writes to the same path should be
/// coordinated externally.
/// </remarks>
public sealed class FileStorageMedium
  : IStorageMedium,
    ISupportsFingerprint,
    ISupportsByteLocation,
    ISupportsStagedMedium,
    ISupportsStagedLeftoverCleanup,
    ISupportsInPlacePublish,
    ISupportsDelete,
    ISupportsStateLock
{
  private readonly string _filePath;

  public FileStorageMedium(string filePath)
  {
    if (string.IsNullOrWhiteSpace(filePath))
    {
      throw new ArgumentException("File path cannot be null or whitespace", nameof(filePath));
    }
    _filePath = filePath;
  }

  /// <summary>The file path this medium reads/writes.</summary>
  public string FilePath => _filePath;

  /// <inheritdoc/>
  public StorageTraits Traits => new();

  /// <inheritdoc/>
  public FlowIO<Stream> ReadStream() =>
    FlowIO.LiftAsync<Stream>(ct =>
    {
      if (!File.Exists(_filePath))
      {
        throw new FileNotFoundException($"File not found at path: {_filePath}", _filePath);
      }

      Stream stream = new FileStream(
        _filePath,
        FileMode.Open,
        FileAccess.Read,
        FileShare.Read,
        bufferSize: 4096,
        useAsync: true
      );
      return Task.FromResult(stream);
    });

  /// <inheritdoc/>
  public FlowIO<FlowUnit> WriteStream(Stream stream) =>
    FlowIO.LiftAsync(async ct =>
    {
      if (stream is null)
      {
        throw new ArgumentNullException(nameof(stream));
      }

      // Write to a temp file first, then rename — avoids partial writes
      // on failure.
      await AtomicFileWrite
        .WriteAsync(_filePath, (file, token) => stream.CopyToAsync(file, token), ct)
        .ConfigureAwait(false);
      return FlowUnit.Default;
    });

  /// <inheritdoc/>
  public FlowIO<bool> Exists() => FlowIO.Lift(() => File.Exists(_filePath));

  /// <summary>
  /// Stage a write in a hidden sibling file
  /// (<c>.{name}.flowthru-staged-{guid}</c>); publishing renames it over this
  /// file, discarding deletes it (a staged write).
  /// </summary>
  public FlowIO<IStagedMedium> Stage() =>
    FlowIO.Lift<IStagedMedium>(
      () => new StagedFile(_filePath, StagedNames.ForFile(_filePath)),
      source: $"FileStorageMedium.Stage[{_filePath}]"
    );

  /// <summary>
  /// Delete the hidden staging files an earlier write to this file left
  /// behind (a crash between staging and publishing), keeping those last
  /// written at or after <paramref name="writtenBefore"/>.
  /// </summary>
  public FlowIO<FlowUnit> RemoveStagedLeftovers(DateTimeOffset writtenBefore) =>
    FlowIO.Lift(
      () =>
      {
        StagedNames.RemoveFileLeftovers(_filePath, writtenBefore);
        return FlowUnit.Default;
      },
      source: $"FileStorageMedium.RemoveStagedLeftovers[{_filePath}]"
    );

  private sealed class StagedFile(string target, string staging) : IStagedMedium
  {
    public IStorageMedium Medium { get; } = new FileStorageMedium(staging);

    public FlowIO<FlowUnit> Publish() =>
      FlowIO.Lift(
        () =>
        {
          File.Move(staging, target, overwrite: true);
          return FlowUnit.Default;
        },
        source: $"FileStorageMedium.Publish[{target}]"
      );

    public FlowIO<FlowUnit> Discard() =>
      FlowIO.Lift(
        () =>
        {
          if (File.Exists(staging))
            File.Delete(staging);
          return FlowUnit.Default;
        },
        source: $"FileStorageMedium.Discard[{target}]"
      );
  }

  /// <inheritdoc/>
  /// <remarks>
  /// Another local file on the same volume, so publishing it is a rename.
  /// </remarks>
  public bool CanPublishInPlaceFrom(ISupportsInPlacePublish staging) =>
    staging is FileStorageMedium file
    && !string.Equals(
      Path.GetFullPath(file._filePath),
      Path.GetFullPath(_filePath),
      StringComparison.Ordinal
    )
    && string.Equals(
      Path.GetPathRoot(Path.GetFullPath(file._filePath)),
      Path.GetPathRoot(Path.GetFullPath(_filePath)),
      StringComparison.Ordinal
    );

  /// <inheritdoc/>
  /// <remarks>Renames the staging file over this one, creating its directory if needed.</remarks>
  public FlowIO<FlowUnit> PublishInPlaceFrom(ISupportsInPlacePublish staging) =>
    FlowIO.Lift(
      () =>
      {
        if (staging is not FileStorageMedium file)
          throw new InvalidOperationException(
            $"Can't publish a {staging.GetType().Name} in place over the local file '{_filePath}'."
          );
        if (!File.Exists(file._filePath))
          throw new FileNotFoundException(
            $"The staging file '{file._filePath}' doesn't exist, so there is nothing to publish "
              + $"over '{_filePath}'.",
            file._filePath
          );
        var directory = Path.GetDirectoryName(Path.GetFullPath(_filePath));
        if (!string.IsNullOrEmpty(directory))
          Directory.CreateDirectory(directory);
        File.Move(file._filePath, _filePath, overwrite: true);
        return FlowUnit.Default;
      },
      source: $"FileStorageMedium.PublishInPlaceFrom[{_filePath}]"
    );

  /// <inheritdoc/>
  public bool CanDelete => true;

  /// <inheritdoc/>
  public FlowIO<FlowUnit> Delete() =>
    FlowIO.Lift(
      () =>
      {
        if (File.Exists(_filePath))
          File.Delete(_filePath);
        return FlowUnit.Default;
      },
      source: $"FileStorageMedium.Delete[{_filePath}]"
    );

  /// <inheritdoc/>
  public FlowIO<ValidationResult> ProbeWriteTarget() =>
    FlowIO.LiftAsync(ct => LocalFileWriteProbe.ProbeAsync(_filePath, ct));

  /// <inheritdoc/>
  /// <remarks>None: a local file has no shared-resource contention.</remarks>
  public IReadOnlyList<ServiceDependency> ServiceDependencies => [];

  /// <inheritdoc/>
  /// <remarks>
  /// Reports the absolute form of the configured path. The location
  /// answers where the bytes live — or would land, for a write target
  /// that has not been written yet — so a missing file is not a failure
  /// here; existence stays <see cref="Exists"/>'s question.
  /// </remarks>
  public FlowIO<ByteLocation> LocateBytes() =>
    FlowIO.Lift<ByteLocation>(
      () => new ByteLocation.LocalFile(Path.GetFullPath(_filePath)),
      source: $"FileStorageMedium.LocateBytes[{_filePath}]"
    );

  /// <inheritdoc/>
  /// <remarks>
  /// <para>
  /// Derives the fingerprint from cheap filesystem metadata
  /// (last-write-time-utc-ticks and file length). The result is a
  /// stable, content-sensitive identity for typical edit patterns —
  /// any save through Flowthru rewrites the file and updates both
  /// values.
  /// </para>
  /// <para>
  /// <strong>Documented limitation.</strong> In-place byte edits
  /// that preserve both <c>mtime</c> and <c>size</c> produce a
  /// stale fingerprint and a false cache hit. This is the
  /// acceptable cost of metadata-only fingerprinting (the
  /// alternative — hashing file contents — defeats the
  /// "cheap" requirement). A future "deep fingerprint" variant
  /// could opt into content hashing; for now, users who require
  /// exact-content guarantees should wrap the file in such a
  /// variant.
  /// </para>
  /// <para>
  /// When the file is missing, the fingerprint surfaces through the
  /// FlowIO failure channel rather than synthesising an empty value
  /// — callers treat it as "fingerprint unknown" and the
  /// dependent step as a cache miss.
  /// </para>
  /// </remarks>
  public FlowIO<string> Fingerprint() =>
    FlowIO.Lift(
      () =>
      {
        if (!File.Exists(_filePath))
        {
          throw new FileNotFoundException(
            $"Cannot fingerprint file '{_filePath}': file does not exist.",
            _filePath
          );
        }
        var info = new FileInfo(_filePath);
        var payload = $"{info.LastWriteTimeUtc.Ticks}:{info.Length}";
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(payload));
        return Convert.ToHexString(bytes).ToLowerInvariant();
      },
      source: $"FileStorageMedium.Fingerprint[{_filePath}]"
    );

  /// <inheritdoc/>
  /// <remarks>
  /// The file beside this one, named with <c>.lock</c> appended, as an
  /// absolute path.
  /// </remarks>
  public string LockLocation => Path.GetFullPath(_filePath) + ".lock";

  /// <inheritdoc/>
  public FlowIO<StateLockRecord?> ReadLock() =>
    FlowIO.LiftAsync(
      ct => LocalLockFile.ReadAsync(LockLocation, ct),
      source: $"FileStorageMedium.ReadLock[{_filePath}]"
    );

  /// <inheritdoc/>
  /// <remarks>
  /// Atomic across processes on one machine through an operating-system lock
  /// on the lock file, held only while it is compared and written.
  /// </remarks>
  public FlowIO<bool> WriteLock(string content, string? expectedVersion) =>
    FlowIO.LiftAsync(
      ct => LocalLockFile.WriteAsync(LockLocation, content, expectedVersion, ct),
      source: $"FileStorageMedium.WriteLock[{_filePath}]"
    );
}
