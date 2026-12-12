using Flowthru.Data.Catalog;
using FlowthruCoverage.Data._03_Primary.Schemas;

namespace FlowthruCoverage.Data;

public partial class Catalog
{
  /// <summary>Per-(TestProject, SrcPackage) coverage aggregates — heatmap pivot source.</summary>
  public IItem<IEnumerable<PackageCoverageRow>> PackageCoverage =>
    Declare(
      Item.Of<IEnumerable<PackageCoverageRow>>("PackageCoverage")
        .Bind(b => b.Csv().OnLocal(LocalRoot.Data).At("_03_Primary/Datasets/package_coverage.csv"))
    );

  /// <summary>Nested coverage report by package -> namespace -> class -> method.</summary>
  public IItem<IEnumerable<PackageCoverageReport>> MethodCoverage =>
    Declare(
      Item.Of<IEnumerable<PackageCoverageReport>>("MethodCoverage")
        .Bind(b => b.Json().OnLocal(LocalRoot.Data).At("_03_Primary/Datasets/method_coverage.json"))
    );

  /// <summary>Flat per-method summary ordered by TotalHits ascending.</summary>
  public IItem<IEnumerable<MethodHitSummaryRow>> MethodHitSummary =>
    Declare(
      Item.Of<IEnumerable<MethodHitSummaryRow>>("MethodHitSummary")
        .Bind(b =>
          b.Csv().OnLocal(LocalRoot.Data).At("_03_Primary/Datasets/method_hit_summary.csv")
        )
    );

  /// <summary>Method-name-only summary with overloads collapsed.</summary>
  public IItem<IEnumerable<MethodHitSummaryRow>> MethodNameSummary =>
    Declare(
      Item.Of<IEnumerable<MethodHitSummaryRow>>("MethodNameSummary")
        .Bind(b =>
          b.Csv().OnLocal(LocalRoot.Data).At("_03_Primary/Datasets/method_name_summary.csv")
        )
    );
}
