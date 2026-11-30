using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;
using Flowthru.Data.Storage;
using Flowthru.Prelude;

namespace Flowthru.Tests.Kits.Storage;

/// <summary>
/// Run one of an item's built-in check probes (ADR 0012) and hand back the
/// probe errors, the way pre-flight sees them.
/// </summary>
public static class BuiltinCheckProbes
{
  /// <summary>
  /// The errors <paramref name="probe"/> finds on <paramref name="item"/>. Fails the test when the item reports no
  /// built-in checks.
  /// </summary>
  public static FlowIO<ValidationResult> BuiltinChecks(
    this IItem item,
    BuiltinProbe probe,
    int sampleSize = 100
  ) =>
    item is IHasBuiltinChecks reporting
      ? reporting.RunBuiltinChecks(probe, sampleSize).Map(run => run.Probe)
      : throw new InvalidOperationException(
        $"Item '{item.Label}' ({item.GetType().Name}) reports no built-in checks."
      );
}
