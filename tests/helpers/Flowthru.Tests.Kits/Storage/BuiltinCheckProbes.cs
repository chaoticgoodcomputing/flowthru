using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;
using Flowthru.Data.Storage;
using Flowthru.Prelude;

namespace Flowthru.Tests.Kits.Storage;

/// <summary>
/// Run an item's built-in checks (ADR 0012) at one level and hand back the
/// probe errors, the way pre-flight sees them.
/// </summary>
public static class BuiltinCheckProbes
{
  /// <summary>
  /// The probe errors of <paramref name="item"/>'s built-in checks at
  /// <paramref name="level"/>. Fails the test when the item reports no
  /// built-in checks.
  /// </summary>
  public static FlowIO<ValidationResult> BuiltinChecks(
    this IItem item,
    InspectionLevel level,
    int sampleSize = 100
  ) =>
    item is IHasBuiltinChecks reporting
      ? reporting.RunBuiltinChecks(level, sampleSize).Map(run => run.Probe)
      : throw new InvalidOperationException(
        $"Item '{item.Label}' ({item.GetType().Name}) reports no built-in checks."
      );
}
