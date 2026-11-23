using Microsoft.CodeAnalysis;

namespace Flowthru.Core.SourceGenerators.Catalog;

/// <summary>
/// Diagnostic descriptors for catalog item declarations, in the
/// <c>FT14xx</c> range.
/// </summary>
public static class CatalogDiagnostics
{
  private const string Category = "Flowthru.Catalog";

  /// <summary>
  /// FT1401: a row item's <c>.Check</c> binds to the single-value form
  /// (<c>Func&lt;IEnumerable&lt;TRow&gt;, bool&gt;</c>) instead of building
  /// through the dataset metric builder (ADR 0012).
  /// </summary>
  public static readonly DiagnosticDescriptor RowItemValueCheck =
    new(
      id: "FT1401",
      title: "Single-value Check on a row item",
      messageFormat: "This .Check on a row item of '{0}' receives every row at once. Check each row "
        + "with .CheckEach(condition: row => …), or the dataset through the metric builder "
        + "(condition: r => r.RowCount().MustBeGreaterThan(0)): dataset checks are folds, so they "
        + "can run on a stream.",
      category: Category,
      defaultSeverity: DiagnosticSeverity.Error,
      isEnabledByDefault: true,
      description: "ADR 0012: every dataset metric is a fold over rows, which keeps checks streamable, "
        + "exportable to ODCS and able to be pushed down to a store. C# binds a row item's "
        + ".Check(condition: rows => …) to the single-value overload, since no constraint can say "
        + "'T is not IEnumerable', so this analyzer rejects it."
    );
}
