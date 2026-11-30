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
/// that produced it. Every entry key must resolve inside the directory.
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
    // Validation (CanWrite, every key inside the directory) runs before any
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
  /// directory, then swap: the old matching files (and any file an entry
  /// replaces) move aside, the staged files move in, and the old files are
  /// deleted. A failed entry discards the staging and leaves the directory
  /// as it was; a failed swap moves the old files back (best effort).
  /// </summary>
  private async Task<RuntimeError?> StageAndSwapAsync(
    IReadOnlyList<(string Target, T Payload)> entries,
    CancellationToken ct
  )
  {
    var root = SysIO.Path.GetFullPath(_directoryPath);
    SysIO.Directory.CreateDirectory(root);
    var staging = StagedNames.ForDirectory(root);
    var replacedDir = staging + StagedNames.ReplacedSuffix;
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
      Swap(root, staged, replacedDir);
      return null;
    }
    finally
    {
      TryDeleteDirectory(staging);
      TryDeleteDirectory(replacedDir);
    }
  }

  private void Swap(
    string root,
    IReadOnlyList<(string Target, string Staged)> staged,
    string replacedDir
  )
  {
    var replaced = new List<(string Target, string Aside)>();
    var placed = new List<string>();
    try
    {
      var old = SysIO
        .Directory.EnumerateFiles(root, _filePattern)
        .Concat(staged.Select(s => s.Target).Where(SysIO.File.Exists))
        .Distinct(StringComparer.Ordinal)
        .ToList();
      foreach (var file in old)
      {
        var aside = SysIO.Path.Combine(replacedDir, SysIO.Path.GetRelativePath(root, file));
        SysIO.Directory.CreateDirectory(SysIO.Path.GetDirectoryName(aside)!);
        SysIO.File.Move(file, aside);
        replaced.Add((file, aside));
      }
      foreach (var (target, stagedPath) in staged)
      {
        // A per-file adapter that wrote nothing for its entry leaves no file.
        if (!SysIO.File.Exists(stagedPath))
          continue;
        SysIO.Directory.CreateDirectory(SysIO.Path.GetDirectoryName(target)!);
        SysIO.File.Move(stagedPath, target);
        placed.Add(target);
      }
    }
    catch
    {
      foreach (var target in placed)
        TryIO(() => SysIO.File.Delete(target));
      foreach (var (target, aside) in replaced)
        TryIO(() => SysIO.File.Move(aside, target, overwrite: true));
      throw;
    }
  }

  /// <summary>
  /// Delete the hidden staging directories an earlier save left inside the
  /// bound directory (a crash before the swap finished).
  /// </summary>
  public FlowIO<FlowUnit> RemoveStagedLeftovers() =>
    FlowIO.Lift(
      () =>
      {
        StagedNames.RemoveDirectoryLeftovers(_directoryPath);
        return FlowUnit.Default;
      },
      source: $"DirectoryStorageAdapter.RemoveStagedLeftovers[{_directoryPath}]"
    );

  private static void TryDeleteDirectory(string path) =>
    TryIO(() =>
    {
      if (SysIO.Directory.Exists(path))
        SysIO.Directory.Delete(path, recursive: true);
    });

  private static void TryIO(Action io)
  {
    try
    {
      io();
    }
    catch (Exception ex) when (ex is SysIO.IOException or UnauthorizedAccessException)
    {
      // Cleanup is best effort; pre-flight sweeps leftover staging.
    }
  }

  /// <summary>
  /// The full path an entry key names: a relative key joins the directory,
  /// a rooted key stands as given. Either way it must land inside the
  /// directory; a rooted key elsewhere, or a <c>..</c> that climbs out, throws.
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
    return full;
  }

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
