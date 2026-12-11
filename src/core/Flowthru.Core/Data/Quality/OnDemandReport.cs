namespace Flowthru.Data.Quality;

/// <summary>
/// What <c>flowthru check</c> found (ADR 0014): each item's <c>OnDemand</c>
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
  /// The items whose invalid mark (ADR 0013) this check lifted: the check that
  /// set it, and every other Error check judged with it, passed on what's
  /// stored now.
  /// </summary>
  public IReadOnlyList<string> LiftedInvalidMarks { get; init; } = [];

  /// <summary>Nothing checked.</summary>
  public static OnDemandReport Empty { get; } = new([], [], []);

  /// <summary>
  /// <c>true</c> when some <see cref="CheckSeverity.Error"/> check failed, or an
  /// item with checks to run couldn't be loaded (<see cref="ItemReport.Loaded"/>):
  /// the exit code cron or CI acts on.
  /// </summary>
  public bool HasErrors =>
    Items.Any(i => !i.Loaded || i.Errors.Count > 0)
    || Resources.Any(r => r.Results.Any(c => c.Failed && c.Severity == CheckSeverity.Error));
}
