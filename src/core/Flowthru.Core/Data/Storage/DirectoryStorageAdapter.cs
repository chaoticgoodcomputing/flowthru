using System.Security.Cryptography;
using System.Text;
using SysIO = System.IO;

namespace Flowthru.Data.Storage;

/// <summary>
/// Format-agnostic storage adapter for a <see cref="DirectoryOf{T}"/>
/// of same-schema files. Format concerns are externalised through
/// <c>perFileAdapter</c>: the directory owns enumeration, save
/// ordering, and target validation; the per-file adapter owns
/// serialisation for one path.
/// </summary>
/// <typeparam name="T">
/// Payload type for each file (e.g., <c>byte[]</c>,
/// <c>IEnumerable&lt;TRow&gt;</c>, <c>TDoc</c>).
/// </typeparam>
/// <remarks>
/// <para>
/// <strong>Save semantics:</strong> each entry is written via its
/// per-file adapter into a hidden staging directory inside the bound
/// directory; only once every entry is written are the existing files
/// matching the adapter's <c>filePattern</c> replaced by them. A failed
/// entry leaves the old contents. Re-runs are deterministic — the
/// directory state after Save matches the <see cref="DirectoryOf{T}"/>
/// that produced it. Every entry key must name a file Load reads back: one
/// directly inside the directory (not in a subdirectory) whose name matches
/// <c>filePattern</c>. A save with any other key fails, naming the key,
/// before it writes anything.
/// </para>
/// <para>
/// <strong>Load semantics:</strong> files matching <c>filePattern</c>
/// are enumerated in ordinal-string order and loaded via per-file
/// adapters. Keys in the resulting <see cref="DirectoryOf{T}"/> are the
/// full file paths.
/// </para>
/// </remarks>
public sealed class DirectoryStorageAdapter<T>
  : IStorageAdapter<DirectoryOf<T>>,
    IHasEfficientCount,
    ISupportsFingerprint,
    ISupportsStagedLeftoverCleanup
{
  private readonly string _directoryPath;
  private readonly string _filePattern;
  private readonly Func<string, IStorageAdapter<T>> _perFileAdapter;
  private readonly StorageTraits _traits;

  /// <summary>
  /// Initialises the adapter.
  /// </summary>
  /// <param name="directoryPath">Path to the directory.</param>
  /// <param name="filePattern">Glob for matching files (e.g. <c>"*.json"</c>).</param>
  /// <param name="perFileAdapter">
  /// Factory that, given a file path, returns the storage adapter
  /// for one file. Called once per file on Load (with paths from
  /// the glob) and once per entry on Save (with paths from the
  /// <see cref="DirectoryOf{T}"/>'s keys).
  /// </param>
  public DirectoryStorageAdapter(
    string directoryPath,
    string filePattern,
    Func<string, IStorageAdapter<T>> perFileAdapter
  )
  {
    if (string.IsNullOrWhiteSpace(directoryPath))
      throw new ArgumentException("Directory path required.", nameof(directoryPath));
    if (string.IsNullOrWhiteSpace(filePattern))
      throw new ArgumentException("File pattern required.", nameof(filePattern));

    _directoryPath = directoryPath;
    _filePattern = filePattern;
    _perFileAdapter = perFileAdapter ?? throw new ArgumentNullException(nameof(perFileAdapter));

    // Inherit traits (CanWrite, etc.) from a probe per-file adapter so
    // a directory of read-only files itself reports as read-only.
    var probeExt = filePattern.StartsWith('*') ? filePattern[1..] : string.Empty;
    var probePath = SysIO.Path.Combine(directoryPath, "_traits-probe" + probeExt);
    _traits = perFileAdapter(probePath).Traits;
  }

  /// <inheritdoc/>
  public StorageTraits Traits => _traits;

  /// <inheritdoc/>
  public FlowIO<DirectoryOf<T>> Load() =>
    FlowIO
      .Lift(() => SysIO.Directory.Exists(_directoryPath))
      .Bind(exists =>
        !exists
          ? FlowIO.Pure(DirectoryOf<T>.Empty)
          : FlowIO.Lift(() => EnumerateFiles().ToList()).Bind(LoadAllFiles)
      );

  /// <summary>
  /// Sequentially load each path through its per-file adapter and
  /// fold the results into a <see cref="DirectoryOf{T}"/>. Per-file
  /// failures propagate through <see cref="FlowIO{A}.Bind"/> as
  /// typed <see cref="RuntimeError"/> values — no throw-recapture
  /// at the directory boundary, so a downstream consumer can still
  /// pattern-match on the original error variant.
  /// </summary>
  private FlowIO<DirectoryOf<T>> LoadAllFiles(IReadOnlyList<string> paths)
  {
    var seed = FlowIO.Pure(new Dictionary<string, T>(StringComparer.Ordinal));
    var folded = paths.Aggregate(
      seed,
      (accIO, path) =>
        from acc in accIO
        from value in _perFileAdapter(path).Load()
        select WithEntry(acc, path, value)
    );
    return folded.Map(dict => new DirectoryOf<T>(dict));
  }

  private static Dictionary<string, T> WithEntry(Dictionary<string, T> dict, string key, T value)
  {
    // Local mutation contained to the fold; the dictionary is built
    // up once and only observed at the end via Map.
    dict[key] = value;
    return dict;
  }

  /// <inheritdoc/>
  public FlowIO<FlowUnit> Save(DirectoryOf<T> data)
  {
    // Validation (CanWrite, every key a file Load reads back) runs before any
    // IO; the entries are then written into a hidden staging directory and
    // swapped in only once every one has been written. Per-file failures
    // surface as their typed RuntimeError, not a wrapped IOException.
    return FlowIO
      .Lift(
        () =>
        {
          if (!_traits.CanWrite)
          {
            throw new NotSupportedException(
              $"DirectoryStorageAdapter at '{_directoryPath}' is read-only — its per-file "
                + "adapter declares CanWrite = false."
            );
          }
          return data.Select(kvp => (Target: ResolveEntryPath(kvp.Key), Payload: kvp.Value))
            .ToList();
        },
        source: $"DirectoryStorageAdapter.Save.Resolve[{_directoryPath}]"
      )
      .Bind(entries =>
        FlowIO.LiftAsync<RuntimeError?>(
          ct => StageAndSwapAsync(entries, ct),
          source: $"DirectoryStorageAdapter.Save[{_directoryPath}]"
        )
      )
      .Bind(error => error is null ? FlowIO.Pure(FlowUnit.Default) : FlowIO.Fail<FlowUnit>(error));
  }

  /// <summary>
  /// Write every entry under a hidden staging directory inside the bound
  /// directory, then swap them in (see <see cref="DirectorySwap"/>). A failed
  /// entry discards the staging and leaves the directory as it was; a failed
  /// swap is rolled back, and a crash mid-swap is rolled back by the next
  /// run's staged-leftover sweep.
  /// </summary>
  private async Task<RuntimeError?> StageAndSwapAsync(
    IReadOnlyList<(string Target, T Payload)> entries,
    CancellationToken ct
  )
  {
    var root = SysIO.Path.GetFullPath(_directoryPath);
    SysIO.Directory.CreateDirectory(root);
    var staging = StagedNames.ForDirectory(root);
    try
    {
      var staged = new List<(string Target, string Staged)>(entries.Count);
      foreach (var (target, payload) in entries)
      {
        var stagedPath = SysIO.Path.Combine(staging, SysIO.Path.GetRelativePath(root, target));
        SysIO.Directory.CreateDirectory(SysIO.Path.GetDirectoryName(stagedPath)!);
        var saved = await _perFileAdapter(stagedPath).Save(payload).Run(ct).ConfigureAwait(false);
        if (saved is EffResult<FlowUnit>.Failure failed)
          return failed.Error;
        staged.Add((target, stagedPath));
      }
      DirectorySwap.Swap(root, _filePattern, staging, staged);
      return null;
    }
    finally
    {
      // Deletes the staging; never deletes old files an uncommitted swap set aside.
      DirectorySwap.TryRecover(root, staging);
    }
  }

  /// <summary>
  /// Clear the hidden staging directories an earlier save left inside the
  /// bound directory. A save that crashed mid-swap is rolled back first, so
  /// the old files it had set aside are restored rather than deleted. A save
  /// whose staging was last written at or after
  /// <paramref name="writtenBefore"/> may still be running, and is left.
  /// </summary>
  public FlowIO<FlowUnit> RemoveStagedLeftovers(DateTimeOffset writtenBefore) =>
    FlowIO.Lift(
      () =>
      {
        DirectorySwap.RecoverAll(_directoryPath, writtenBefore);
        return FlowUnit.Default;
      },
      source: $"DirectoryStorageAdapter.RemoveStagedLeftovers[{_directoryPath}]"
    );

  /// <summary>
  /// The full path an entry key names: a relative key joins the directory,
  /// a rooted key stands as given. Either way it must name a file Load reads
  /// back, or it throws: a rooted key elsewhere, a <c>..</c> that climbs out,
  /// a key in a subdirectory (Load reads the top level only), or a name the
  /// file pattern doesn't match.
  /// </summary>
  private string ResolveEntryPath(string key)
  {
    var root = SysIO.Path.GetFullPath(_directoryPath);
    var full = SysIO.Path.GetFullPath(SysIO.Path.Combine(root, key));
    var relative = SysIO.Path.GetRelativePath(root, full);
    var escapes =
      relative == "."
      || relative == ".."
      || SysIO.Path.IsPathRooted(relative)
      || relative.StartsWith(".." + SysIO.Path.DirectorySeparatorChar, StringComparison.Ordinal)
      || relative.StartsWith(".." + SysIO.Path.AltDirectorySeparatorChar, StringComparison.Ordinal);
    if (escapes)
    {
      throw new ArgumentException(
        $"Directory entry key '{key}' resolves to '{full}', outside the bound directory "
          + $"'{root}'. Entry keys must name a file inside the directory.",
        nameof(key)
      );
    }
    var parent = SysIO.Path.GetDirectoryName(full);
    if (
      !string.Equals(
        parent,
        SysIO.Path.TrimEndingDirectorySeparator(root),
        StringComparison.Ordinal
      )
    )
    {
      throw new ArgumentException(
        $"Directory entry key '{key}' names a file in a subdirectory of '{root}'. Load reads "
          + "only the directory's top level, so the file would never be read back. Key each "
          + "entry by a file name directly inside the directory.",
        nameof(key)
      );
    }
    if (!MatchesFilePattern(SysIO.Path.GetFileName(full)))
    {
      throw new ArgumentException(
        $"Directory entry key '{key}' doesn't match the file pattern '{_filePattern}' of "
          + $"'{root}'. Load reads only the files that match it, so the file would never be "
          + "read back. Name the entry to match the pattern, or bind a pattern that matches it.",
        nameof(key)
      );
    }
    return full;
  }

  /// <summary>
  /// Whether Load's enumeration would read a file named
  /// <paramref name="fileName"/>: the same match
  /// <see cref="SysIO.Directory.EnumerateFiles(string, string)"/> makes,
  /// case-insensitive where the platform's file names are.
  /// </summary>
  private bool MatchesFilePattern(string fileName) =>
    _filePattern is "*" or "*.*"
    || SysIO.Enumeration.FileSystemName.MatchesWin32Expression(
      SysIO.Enumeration.FileSystemName.TranslateWin32Expression(_filePattern),
      fileName,
      ignoreCase: OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
    );

  /// <inheritdoc/>
  public FlowIO<bool> Exists() => FlowIO.Lift(() => SysIO.Directory.Exists(_directoryPath));

  /// <inheritdoc/>
  public FlowIO<ValidationResult> ProbeSample(int sampleSize = 100) =>
    FlowIO.LiftAsync(async ct =>
    {
      if (!SysIO.Directory.Exists(_directoryPath))
      {
        return ValidationResult.Failure(
          catalogKey: SysIO.Path.GetFileName(_directoryPath),
          errorType: ValidationErrorType.NotFound,
          message: $"Directory not found: {_directoryPath}"
        );
      }

      foreach (var path in EnumerateFiles())
      {
        ct.ThrowIfCancellationRequested();
        var probeIO = _perFileAdapter(path).ProbeSample(sampleSize);
        var probe = await probeIO.Run(ct).ConfigureAwait(false);
        if (probe is EffResult<ValidationResult>.Success ok && !ok.Value.IsValid)
          return ok.Value;
      }
      return ValidationResult.Success();
    });

  /// <inheritdoc/>
  public FlowIO<ValidationResult> ProbeAllRows() =>
    FlowIO.LiftAsync(async ct =>
    {
      if (!SysIO.Directory.Exists(_directoryPath))
      {
        return ValidationResult.Failure(
          catalogKey: SysIO.Path.GetFileName(_directoryPath),
          errorType: ValidationErrorType.NotFound,
          message: $"Directory not found: {_directoryPath}"
        );
      }
      foreach (var path in EnumerateFiles())
      {
        ct.ThrowIfCancellationRequested();
        var probe = await _perFileAdapter(path).ProbeAllRows().Run(ct).ConfigureAwait(false);
        if (probe is EffResult<ValidationResult>.Success ok && !ok.Value.IsValid)
          return ok.Value;
      }
      return ValidationResult.Success();
    });

  /// <inheritdoc/>
  public FlowIO<ValidationResult> ProbeWriteTarget() =>
    FlowIO.LiftAsync(ct =>
      LocalFileWriteProbe.ProbeAsync(SysIO.Path.Combine(_directoryPath, "_probe"), ct)
    );

  /// <inheritdoc/>
  public FlowIO<int> GetCountAsync() =>
    FlowIO.Lift(
      () =>
        SysIO.Directory.Exists(_directoryPath)
          ? SysIO.Directory.EnumerateFiles(_directoryPath, _filePattern).Count()
          : 0
    );

  private IEnumerable<string> EnumerateFiles() =>
    SysIO
      .Directory.EnumerateFiles(_directoryPath, _filePattern)
      .OrderBy(p => p, StringComparer.Ordinal);

  /// <inheritdoc/>
  /// <remarks>
  /// <para>
  /// Composes per-file fingerprints (mtime+size) under a single
  /// SHA-256 digest. The fingerprint changes when any file is added,
  /// removed, renamed, or modified.
  /// </para>
  /// <para>
  /// When the directory is missing, the fingerprint surfaces a
  /// FlowIO failure so the cache plan records "fingerprint unknown"
  /// for the dependent step. An empty directory still produces a
  /// stable fingerprint (the empty-set hash).
  /// </para>
  /// </remarks>
  public FlowIO<string> Fingerprint() =>
    FlowIO.Lift(
      () =>
      {
        if (!SysIO.Directory.Exists(_directoryPath))
        {
          throw new SysIO.DirectoryNotFoundException(
            $"Cannot fingerprint directory '{_directoryPath}': directory does not exist."
          );
        }
        var builder = new StringBuilder();
        foreach (var path in EnumerateFiles())
        {
          var info = new SysIO.FileInfo(path);
          builder.Append(SysIO.Path.GetFileName(path));
          builder.Append(':');
          builder.Append(info.LastWriteTimeUtc.Ticks);
          builder.Append(':');
          builder.Append(info.Length);
          builder.Append('\n');
        }
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString()));
        return Convert.ToHexString(bytes).ToLowerInvariant();
      },
      source: $"DirectoryStorageAdapter.Fingerprint[{_directoryPath}]"
    );
}
