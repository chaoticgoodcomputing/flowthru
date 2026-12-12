using Flowthru.Data.Catalog;
using FlowthruCoverage.Data._02_Intermediate.Schemas;

namespace FlowthruCoverage.Data;

public partial class Catalog
{
  /// <summary>Flat line-level coverage rows, one row per instrumented line per test project.</summary>
  public IItem<IEnumerable<LineCoverageRow>> LineCoverage =>
    Declare(
      Item.Of<IEnumerable<LineCoverageRow>>("LineCoverage")
        .Bind(b =>
          b.Csv().OnLocal(LocalRoot.Data).At("_02_Intermediate/Datasets/line_coverage.csv")
        )
    );

  /// <summary>LineCoverage with compiler-synthesized rows removed.</summary>
  public IItem<IEnumerable<LineCoverageRow>> MethodLineCoverage =>
    Declare(
      Item.Of<IEnumerable<LineCoverageRow>>("MethodLineCoverage")
        .Bind(b =>
          b.Csv().OnLocal(LocalRoot.Data).At("_02_Intermediate/Datasets/method_line_coverage.csv")
        )
    );
}
