using Flowthru.Data.Catalog;
using Flowthru.Step;

namespace Flowthru.Flow;

/// <summary>
/// How long a run holds the value of each in-memory item it writes: until
/// every step of the run that reads the item is done. Planned from the steps a
/// scheduler is about to run, before any of them runs; the scheduler reports
/// each step that succeeds, or that the cache serves, with <see cref="Done"/>,
/// and an item is released when the last step reading it is done
/// (<see cref="ExecutionOptions.ReleaseIntermediates"/>).
/// </summary>
/// <remarks>
/// <para>
/// Only the steps being run count, so a sliced run counts the readers in its
/// slice. Held to the end: an item no step of the run reads (an output, which
/// the host may read afterwards), an item the run reads but doesn't write (the
/// host seeded it, or an earlier run wrote it), and an item whose reader failed
/// or never ran, which a retry reads again.
/// </para>
/// <para>
/// Not thread-safe: the scheduler reports from its dispatch loop, one step at a
/// time.
/// </para>
/// </remarks>
internal sealed class IntermediateRelease
{
  private readonly IReadOnlyList<IStepNode> _steps;
  private readonly Dictionary<string, (IReleasableItem Item, string Writer)> _written;
  private readonly Dictionary<string, int> _readersLeft;
  private readonly string[][] _readsByStep;

  private IntermediateRelease(
    IReadOnlyList<IStepNode> steps,
    Dictionary<string, (IReleasableItem Item, string Writer)> written,
    Dictionary<string, int> readersLeft,
    string[][] readsByStep
  )
  {
    _steps = steps;
    _written = written;
    _readersLeft = readersLeft;
    _readsByStep = readsByStep;
  }

  /// <summary>
  /// Plan the release of what <paramref name="steps"/> write and read. Nothing
  /// is released when <paramref name="options"/> turn it off or run dry.
  /// </summary>
  /// <param name="steps">The steps the run executes, indexed as the scheduler reports them.</param>
  /// <param name="options">The run's options.</param>
  public static IntermediateRelease Plan(IReadOnlyList<IStepNode> steps, ExecutionOptions options)
  {
    var written = new Dictionary<string, (IReleasableItem, string)>(StringComparer.Ordinal);
    var readersLeft = new Dictionary<string, int>(StringComparer.Ordinal);
    var readsByStep = new string[steps.Count][];
    if (!options.ReleaseIntermediates || options.DryRun == DryRunOption.On)
    {
      Array.Fill(readsByStep, []);
      return new(steps, written, readersLeft, readsByStep);
    }

    foreach (var step in steps)
    {
      foreach (var output in step.Outputs)
      {
        if (output is IReleasableItem { HoldsValueInMemory: true } releasable)
          written[output.Label] = (releasable, step.Label);
      }
    }
    for (var i = 0; i < steps.Count; i++)
    {
      // A step that reads what it writes doesn't count as its reader.
      readsByStep[i] =
      [
        .. steps[i]
          .Inputs.Select(input => input.Label)
          .Where(written.ContainsKey)
          .Except(steps[i].Outputs.Select(output => output.Label), StringComparer.Ordinal)
          .Distinct(StringComparer.Ordinal),
      ];
      foreach (var label in readsByStep[i])
        readersLeft[label] = readersLeft.GetValueOrDefault(label) + 1;
    }
    return new(steps, written, readersLeft, readsByStep);
  }

  /// <summary>
  /// The step at <paramref name="stepIndex"/> succeeded, or the cache served
  /// it: release each in-memory item it read that no other step of the run
  /// still has to read.
  /// </summary>
  public void Done(int stepIndex)
  {
    foreach (var label in _readsByStep[stepIndex])
    {
      var left = _readersLeft[label] - 1;
      _readersLeft[label] = left;
      if (left > 0)
        continue;
      var (item, writer) = _written[label];
      item.Release(Why(label, writer, _steps[stepIndex].Label));
    }
  }

  private static string Why(string item, string writer, string lastReader) =>
    $"In-memory item '{item}' no longer holds a value: the run released it once '{lastReader}', "
    + "the last of its steps that read it, succeeded, so the memory could be reclaimed. Run "
    + $"'{writer}' again to write it, or run with {nameof(ExecutionOptions)}."
    + $"{nameof(ExecutionOptions.ReleaseIntermediates)} = false to keep it after the run.";
}
