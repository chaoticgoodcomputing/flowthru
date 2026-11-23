using Flowthru.Data.Quality;

namespace Flowthru.Validation.PreFlight;

/// <summary>
/// What a pre-flight run found: the combined outcome, and the check report of
/// every input item it checked (ADR 0012), built-in checks included.
/// </summary>
/// <param name="Outcome">Every pre-flight error, or valid.</param>
/// <param name="Items">
/// One report per checked input item, in flow order. Items that pre-flight
/// did not check (hermetic scope, an inspection cap of None) have none.
/// </param>
/// <param name="Resources">One report per shared resource whose checks ran.</param>
public sealed record PreFlightReport(
  Validated<PreFlightError, FlowUnit> Outcome,
  IReadOnlyList<ItemReport> Items,
  IReadOnlyList<ResourceReport> Resources
);
