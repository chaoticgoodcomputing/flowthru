using Flowthru.Flow;

namespace Flowthru.Data.Quality;

/// <summary>
/// What the checks of a running flow need to know about the run:
/// which items it writes, which decides each item's role, and where to record
/// an item whose stored data failed an <c>AfterWrite</c> check. Ambient for
/// the duration of a run, so loads and saves inside steps see it.
/// </summary>
/// <remarks>
/// The hosting layer and <see cref="ParallelFlowScheduler"/> open a scope
/// around execution. A custom <see cref="IFlowScheduler"/> run outside the
/// host should call <see cref="Begin(BuiltFlow)"/> itself. Outside any scope, an item
/// being saved is treated as written and an item being loaded as not written.
/// </remarks>
public sealed class CheckRunScope
{
  private static readonly AsyncLocal<CheckRunScope?> Ambient = new();

  private readonly HashSet<string> _written;

  private CheckRunScope(HashSet<string> written, IInvalidItemRecorder? recorder)
  {
    _written = written;
    Recorder = recorder;
  }

  /// <summary>The scope of the run executing on this logical call context, if any.</summary>
  public static CheckRunScope? Current => Ambient.Value;

  /// <summary>Where <c>AfterWrite</c> failures on unstaged bindings are recorded, if anywhere.</summary>
  internal IInvalidItemRecorder? Recorder { get; }

  /// <summary><c>true</c> when a step of the run writes <paramref name="itemLabel"/>.</summary>
  public bool Writes(string itemLabel) => _written.Contains(itemLabel);

  /// <summary>
  /// Open a scope for running <paramref name="flow"/>; disposing it restores
  /// the previous one.
  /// </summary>
  /// <param name="flow">The flow about to run.</param>
  public static IDisposable Begin(BuiltFlow flow) => Begin(flow, recorder: null);

  /// <summary>
  /// <see cref="Begin(BuiltFlow)"/>, recording invalid items with
  /// <paramref name="recorder"/> as well as in the check cache.
  /// </summary>
  internal static IDisposable Begin(BuiltFlow flow, IInvalidItemRecorder? recorder)
  {
    ArgumentNullException.ThrowIfNull(flow);
    var written = new HashSet<string>(
      flow.Steps.SelectMany(s => s.Outputs.Select(o => o.Label)),
      StringComparer.Ordinal
    );
    var previous = Ambient.Value;
    Ambient.Value = new CheckRunScope(written, recorder ?? previous?.Recorder);
    return new Restore(previous);
  }

  private sealed class Restore(CheckRunScope? previous) : IDisposable
  {
    public void Dispose() => Ambient.Value = previous;
  }
}
