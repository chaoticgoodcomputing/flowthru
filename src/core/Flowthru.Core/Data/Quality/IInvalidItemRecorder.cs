namespace Flowthru.Data.Quality;

/// <summary>
/// Records that an item's stored data failed an <c>AfterWrite</c> check that
/// couldn't be withheld (the binding doesn't stage writes), so downstream
/// steps can refuse to read it until it's rewritten and passes (ADR 0013).
/// </summary>
/// <remarks>
/// The extension point for the check cache (ADR 0014), which marks the item
/// invalid. The engine passes the recorder of the current
/// <see cref="CheckRunScope"/>; without one the step still fails and the data
/// stays in the store for inspection.
/// </remarks>
public interface IInvalidItemRecorder
{
  /// <summary>
  /// Record that the stored data of <paramref name="itemLabel"/> failed
  /// <paramref name="report"/>.
  /// </summary>
  FlowIO<FlowUnit> MarkInvalid(string itemLabel, ItemReport report);
}
