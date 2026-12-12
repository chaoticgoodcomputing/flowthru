namespace Flowthru.Data.Catalog;

/// <summary>
/// A view of an item whose load or save inside a step depends on the run: it
/// refuses an origin the run marks invalid, judges rows against the run's
/// check cache, or records its target's marks. A step loads and saves it
/// through these members; its own <c>Load</c> and <c>Save</c> work outside
/// any run.
/// </summary>
/// <typeparam name="T">The view's value type.</typeparam>
internal interface IRunItem<T>
{
  /// <summary>Load the view for a step of <paramref name="run"/>.</summary>
  FlowIO<T> Load(Flow.StepRun run);

  /// <summary>Save <paramref name="data"/> through the view for a step of <paramref name="run"/>.</summary>
  FlowIO<FlowUnit> Save(Flow.StepRun run, T data);
}
