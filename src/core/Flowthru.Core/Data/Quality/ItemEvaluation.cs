using Flowthru.Data.Catalog;
using Flowthru.Data.Storage;

namespace Flowthru.Data.Quality;

/// <summary>
/// Every check on one item, evaluated at full depth against what it stores:
/// how FUnit item tests judge a fixture (ADR 0015).
/// </summary>
/// <remarks>
/// Unlike pre-flight, no timing (ADR 0013) or check cache (ADR 0014) applies:
/// the deep built-in checks run, then, if they pass, every declared check.
/// Resource checks don't run; a fixture binding has none.
/// </remarks>
internal static class ItemEvaluation
{
  /// <summary>
  /// The built-in checks at <see cref="InspectionLevel.Deep"/> (exists,
  /// conforms to the schema, every row deserializes), then the declared
  /// checks, skipped when a built-in check failed.
  /// </summary>
  internal static async Task<ItemReport> FullyAsync(IItem item, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(item);
    var inspection = await BuiltinCheckRuns.Of(item, InspectionLevel.Deep).Run(ct).ConfigureAwait(false) switch
    {
      EffResult<BuiltinCheckRun>.Success ok => ok.Value.Probe,
      EffResult<BuiltinCheckRun>.Failure failure => ValidationResult.FromException(
        item.Label,
        new InvalidOperationException(failure.Error.Message)
      ),
      _ => throw new InvalidOperationException("Unreachable: EffResult is a closed sum"),
    };
    var builtins = BuiltinChecks.FromInspection(inspection, InspectionLevel.Deep, out var failed);
    if (item is not ICheckedItem checkedItem)
      return new ItemReport(item.Label, builtins);
    if (failed is not null)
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
      // Inspection passed but the load didn't: report it on the deserialize
      // check, the last link the declared checks depend on.
      EffResult<ItemReport>.Failure failure => LoadFailed(item.Label, checkedItem, failure.Error),
      _ => throw new InvalidOperationException("Unreachable: EffResult is a closed sum"),
    };
  }

  private static ItemReport LoadFailed(string label, ICheckedItem item, RuntimeError error)
  {
    var inspection = ValidationResult.FromException(
      label,
      new InvalidOperationException(error.Message)
    );
    var builtins = BuiltinChecks.FromInspection(inspection, InspectionLevel.Deep, out var failed);
    var skipped = item.SkipChecks(Prerequisites.Because(failed!.Label));
    return new ItemReport(label, [.. builtins, .. skipped.Results]);
  }
}
