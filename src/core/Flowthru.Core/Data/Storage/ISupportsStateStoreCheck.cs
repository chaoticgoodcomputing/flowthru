namespace Flowthru.Data.Storage;

/// <summary>
/// A store that can tell, before Flowthru keeps its state there and without
/// any I/O, that it can't keep that state in this host: a database model
/// that doesn't map the table the state lives in, or a provider that keeps
/// nothing once the process ends.
/// </summary>
/// <remarks>
/// <para>
/// Core asks the store of every recorded-metadata document, and of the cache
/// manifest, before an operation reads or locks it, and refuses the operation
/// with each problem the store reports (FT3034). A store that can always
/// hold state doesn't implement it.
/// </para>
/// <para>
/// <strong>No I/O.</strong> The answer comes from what the store already
/// knows (its configuration, a model built in memory), so it is the same on
/// every call. A problem only a connection would show is for the store's
/// operations to report when they run.
/// </para>
/// </remarks>
public interface ISupportsStateStoreCheck
{
  /// <summary>
  /// Why this store can't keep Flowthru's state here, each as a sentence that
  /// says what to do; empty when it can.
  /// </summary>
  IReadOnlyList<string> CheckStateStore();
}
