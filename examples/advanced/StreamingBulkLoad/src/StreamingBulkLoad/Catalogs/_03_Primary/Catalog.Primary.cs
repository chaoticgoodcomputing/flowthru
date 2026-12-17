using Flowthru.Data.Catalog;
using StreamingBulkLoad.Catalogs._03_Primary.Schemas;

namespace StreamingBulkLoad.Catalogs;

public partial class Catalog
{
  /// <summary>
  /// The computed eager-vs-streaming verdict (a one-row collection), held in
  /// memory between the two Reporting Steps that produce and consume it.
  /// </summary>
  public IItem<IEnumerable<MemoryComparison>> MemoryComparisonSummary =>
    Declare(
      Item.Of<IEnumerable<MemoryComparison>>("MemoryComparisonSummary").Bind(b => b.Memory())
    );
}
