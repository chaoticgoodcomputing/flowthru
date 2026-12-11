using Flowthru.Data.Catalog;
using Flowthru.Flow;

namespace Flowthru.Validation.PreFlight;

/// <summary>
/// Pre-flight for stores that admit one writer at a time
/// (<see cref="Data.Storage.IHasSingleWriterStore"/>), from the flow's shape
/// and the declared bindings with no I/O: no step stages some of its writes
/// into such a store and writes others to it directly (FT3025). A staged
/// write holds the store's only write lock until it is published, so a direct
/// write beside it would wait on it.
/// </summary>
/// <remarks>
/// A step's writes are its outputs, saved together; a publish step's are the
/// items it publishes into, on the rungs negotiation chose. A view a step
/// writes through (an in-place view, a bulk transfer's target) writes its
/// item's store, staged only when its binding stages that write and a check
/// judges it. A sink that isn't an item's (<c>AddBulkLoad</c>) names no store.
/// </remarks>
internal static class SingleWriterStorePreFlight
{
  public static IEnumerable<Validated<PreFlightError, FlowUnit>> Check(BuiltFlow flow)
  {
    foreach (var step in flow.Steps)
    {
      var writes = step is PublishStep publish ? publish.Writes() : OutputWrites(step);
      foreach (
        var store in writes
          .Where(w => w.Store is not null)
          .GroupBy(w => w.Store!, StringComparer.Ordinal)
      )
      {
        var staged = store.Where(w => w.Staged).Select(w => w.Item).Distinct().ToList();
        var unstaged = store.Where(w => !w.Staged).Select(w => w.Item).Distinct().ToList();
        if (staged.Count > 0 && unstaged.Count > 0)
          yield return Validated<PreFlightError, FlowUnit>.Fail(
            new PreFlightError.StagedWriteMix(step.Label, store.Key, staged, unstaged)
          );
      }
    }
  }

  private static IEnumerable<(string Item, string? Store, bool Staged)> OutputWrites(
    Step.IStepNode step
  ) =>
    step.Outputs.Select(output =>
      output is ISingleWriterOutput write
        ? (output.Label, write.SingleWriterStore, write.StagesStepWrite)
        : (output.Label, (string?)null, false)
    );
}
