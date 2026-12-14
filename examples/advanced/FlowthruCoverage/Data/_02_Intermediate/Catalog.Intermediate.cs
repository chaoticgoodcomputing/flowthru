using Flowthru.Data.Catalog;
using FlowthruCoverage.Data._02_Intermediate.Schemas;

namespace FlowthruCoverage.Data;

public partial class Catalog
{
  /// <summary>
  /// Flat line-level coverage rows: one row per instrumented line per method
  /// per entry, keyed by repo-relative path, carrying run id and commit.
  /// </summary>
  public IItem<IEnumerable<LineCoverageRow>> LineCoverage =>
    Declare(
      Item.Of<IEnumerable<LineCoverageRow>>("LineCoverage")
        .Bind(b =>
          b.Csv().OnLocal(LocalRoot.Data).At("_02_Intermediate/Datasets/line_coverage.csv")
        )
    );

  /// <summary>Coverage the flow read but did not keep, with the reason for each drop.</summary>
  public IItem<IEnumerable<DroppedCoverageRow>> DroppedCoverage =>
    Declare(
      Item.Of<IEnumerable<DroppedCoverageRow>>("DroppedCoverage")
        .Bind(b =>
          b.Csv().OnLocal(LocalRoot.Data).At("_02_Intermediate/Datasets/dropped_coverage.csv")
        )
    );

  /// <summary>
  /// LineCoverage with compiler-generated rows folded into the user-written
  /// method that owns them.
  /// </summary>
  public IItem<IEnumerable<MethodLineRow>> MethodLineCoverage =>
    Declare(
      Item.Of<IEnumerable<MethodLineRow>>("MethodLineCoverage")
        .Bind(b =>
          b.Csv().OnLocal(LocalRoot.Data).At("_02_Intermediate/Datasets/method_line_coverage.csv")
        )
    );
}
