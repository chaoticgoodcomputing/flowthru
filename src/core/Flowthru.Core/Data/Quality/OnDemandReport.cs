namespace Flowthru.Data.Quality;

/// <summary>
/// What <c>flowthru check</c> found: each item's <c>OnDemand</c>
/// checks and each resource's, evaluated against what's stored or reused from
/// the check cache.
/// </summary>
/// <param name="Items">Each checked item's results; items with no <c>OnDemand</c> check are left out.</param>
/// <param name="Resources">Each resource's <c>OnDemand</c> resource-check results.</param>
/// <param name="UnknownItems">Requested item labels that no registered flow uses.</param>
public sealed record OnDemandReport(
  IReadOnlyList<ItemReport> Items,
  IReadOnlyList<ResourceReport> Resources,
  IReadOnlyList<string> UnknownItems
)
{
  /// <summary>
  /// The checked items marked invalid once the check is done: marked by an
  /// earlier write, or by an Error check this one found failing on an item a
  /// step writes, the item's own or a resource check of a resource it is
  /// bound through. A check never clears a mark, even when everything passes:
  /// only a step rewriting the item does.
  /// </summary>
  public IReadOnlyList<string> InvalidItems { get; init; } = [];

  /// <summary>
  /// How the check lost the state lock it held while it ran; <c>null</c> when
  /// it held it throughout. A check that lost it may have raced a step
  /// rewriting an item it judged.
  /// </summary>
  public Validation.Runtime.RuntimeError.StateLockLost? StateLockLost { get; init; }

  /// <summary>
  /// <c>true</c> when the check couldn't judge everything it was asked to: an
  /// item with checks to run couldn't be loaded, or the check lost the state
  /// lock. <see cref="InvalidItems"/> then undercounts what may be wrong. An
  /// Error resource check that failed isn't one: it marks the items a step
  /// writes through that resource, like any failed check.
  /// </summary>
  public bool Incomplete => StateLockLost is not null || Items.Any(i => !i.Loaded);

  /// <summary>Nothing checked.</summary>
  public static OnDemandReport Empty { get; } = new([], [], []);

  /// <summary>
  /// <c>true</c> when some <see cref="CheckSeverity.Error"/> check failed, or an
  /// item with checks to run couldn't be loaded (<see cref="ItemReport.Loaded"/>).
  /// An Error failure on an item no step writes counts here but marks
  /// nothing; <c>flowthru check</c>'s exit code counts <see cref="InvalidItems"/>.
  /// </summary>
  public bool HasErrors =>
    Items.Any(i => !i.Loaded || i.Errors.Count > 0)
    || Resources.Any(r => r.Results.Any(c => c.Failed && c.Severity == CheckSeverity.Error));
}
