using Flowthru.Data.Catalog;

namespace Flowthru.Data.Quality;

/// <summary>
/// Every check on one item, evaluated at full depth against what it stores:
/// how FUnit item tests judge a fixture (ADR 0015).
/// </summary>
/// <remarks>
/// Unlike pre-flight, no timing (ADR 0013) or check cache (ADR 0014) applies:
/// the read-side built-ins the item declares run on every row, then, if they
/// pass, every declared check. "write target should be reachable" doesn't run
/// (its probe writes to the store, and a fixture is read), and neither do
/// resource checks (a fixture binding has none).
/// </remarks>
internal static class ItemEvaluation
{
  /// <summary>
  /// The read-side built-ins <paramref name="item"/> declares (exists,
  /// conforms to the schema, every row deserializes), then the declared
  /// checks, skipped when a built-in check failed.
  /// </summary>
  internal static async Task<ItemReport> FullyAsync(IItem item, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(item);
    var declared = ReadSide(item);
    var outcome = await BuiltinChecks
      .RunAsync(item, declared, int.MaxValue, ct)
      .ConfigureAwait(false);
    if (outcome.ProbeFailure is { } probeFailure)
      outcome = BuiltinChecks.Unprobed(declared, probeFailure);
    var builtins = outcome.Results;
    if (item is not ICheckedItem checkedItem)
      return new ItemReport(item.Label, builtins);
    if (outcome.Failed is { } failed)
    {
      var skipped = checkedItem.SkipChecks(Prerequisites.Because(failed.Label));
      return new ItemReport(item.Label, [.. builtins, .. skipped.Results]);
    }
    return await checkedItem.RunChecks().Run(ct).ConfigureAwait(false) switch
    {
      EffResult<ItemReport>.Success ok => new ItemReport(
        item.Label,
        [.. builtins, .. ok.Value.Results],
        ok.Value.Observations
      ),
      EffResult<ItemReport>.Failure failure => LoadFailed(
        item.Label,
        checkedItem,
        declared,
        failure.Error
      ),
    };
  }

  private static string[] ReadSide(IItem item) =>
    BuiltinCheckRuns
      .DeclaredBy(item)
      .Where(b => b.Kind.ReadsStoredData)
      .Select(b => b.Label)
      .ToArray();

  /// <summary>
  /// The built-ins passed but the load didn't. The report says so
  /// (<see cref="ItemReport.LoadError"/>), and the failure is also reported on
  /// the last declared read-side built-in (the link the declared checks
  /// depend on); with none declared, the declared checks are skipped, naming why.
  /// </summary>
  private static ItemReport LoadFailed(
    string label,
    ICheckedItem item,
    string[] declared,
    RuntimeError error
  )
  {
    if (declared.Length == 0)
      return item.SkipChecks($"skipped: the stored data couldn't be loaded: {error.Message}")
        .LoadFailed(error);
    var failed = Result(declared[^1], CheckOutcome.Failed, error.Message);
    var passed = declared[..^1].Select(l => Result(l, CheckOutcome.Passed, null));
    var skipped = item.SkipChecks(Prerequisites.Because(failed.Label));
    return new ItemReport(label, [.. passed, failed, .. skipped.Results]).LoadFailed(error);
  }

  private static CheckResult Result(string label, CheckOutcome outcome, string? detail) =>
    new(
      CheckIds.FromLabel(label),
      label,
      CheckSeverity.Error,
      outcome,
      detail,
      ConditionSource: string.Empty,
      OffendingValues: []
    );
}
