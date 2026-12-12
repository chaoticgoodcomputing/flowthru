using Flowthru.Validation.Runtime;

namespace Flowthru.Data.Quality;

/// <summary>
/// Whether an <see cref="ItemReport"/>'s checks had the stored data to judge:
/// it loaded, or loading it failed. A load failure is an environment error,
/// not a check outcome; the report reads it as plain C#
/// (<see cref="ItemReport.Loaded"/>, <see cref="ItemReport.LoadError"/>).
/// </summary>
internal abstract record ItemLoad
{
  private ItemLoad() { }

  /// <summary>The stored data loaded (or nothing needed loading).</summary>
  internal sealed record Loaded : ItemLoad
  {
    /// <summary>The one value of the case.</summary>
    internal static Loaded Instance { get; } = new();
  }

  /// <summary>Loading the stored data failed with <paramref name="Error"/>.</summary>
  internal sealed record Failed(RuntimeError Error) : ItemLoad;

  /// <summary>Terminal pattern match over the two cases.</summary>
  internal TResult Match<TResult>(Func<TResult> onLoaded, Func<RuntimeError, TResult> onFailed) =>
    this switch
    {
      Loaded => onLoaded(),
      Failed failed => onFailed(failed.Error),
    };
}
