using Flowthru.Data.Catalog;

namespace WideTransformBenchmark.Data;

/// <summary>
/// Catalog for the benchmark's self-analysis: the measurement CSV the harness
/// stages, the checked-in report template, and the Analyze Flow's two
/// deliverables (summary CSV and Markdown report). The per-size benchmark
/// endpoints live on <see cref="SizedBenchmarkCatalog"/> — one instance per
/// fabricated dataset size, following the shard-catalog pattern from
/// RetailDataSplitFlow.
/// </summary>
/// <remarks>
/// Paths are relative to the <c>Data/</c> tree. Hosted runs register the
/// catalog with <c>UseDataRoot</c>; the benchmark harness constructs both
/// catalogs directly and gives them the same root with
/// <c>WithBindingContext(new BindingContext(dataRoot: …))</c>.
/// </remarks>
public partial class Catalog : CatalogAbstract
{
  /// <summary>Path of <see cref="Measurements"/>, relative to the data root.</summary>
  public const string MeasurementsPath = "_01_Raw/Datasets/benchmark_measurements.csv";
}
