using Flowthru.Data.Catalog;
using Microsoft.EntityFrameworkCore;

namespace StreamingBulkLoad.Data;

/// <summary>
/// Catalog for the StreamingBulkLoad example. Binds the one raw Parquet dataset,
/// the SQLite table both variants load into, and the self-measurement artefacts
/// (the memory-sample CSV, its comparison summary, and the Markdown report).
/// </summary>
/// <remarks>
/// Every context — the eager item's, the streaming sink's, and the harness's
/// clear/count contexts — comes from the one <see cref="IDbContextFactory{TContext}"/>
/// registered in <c>Program.cs</c>, so they all target the same SQLite file. The
/// eager item takes it from DI through <c>b.Using&lt;TransactionsDbContext&gt;()</c>;
/// the streaming sink takes it as an argument (<see cref="NewTransactionSink"/>), so
/// the catalog itself takes no constructor arguments. Relative paths resolve against
/// the data root: the hosted run registers it with <c>UseDataRoot</c>, and the
/// self-measuring harness, which builds the catalog by hand, passes it with
/// <c>WithBindingContext(…)</c>.
/// </remarks>
public partial class Catalog : CatalogAbstract
{
  /// <summary>
  /// Rows per Parquet row group on write. Deliberately small so a modest dataset
  /// still spans many row groups — the streaming reader yields one group at a
  /// time, so this is the knob that makes streaming's peak O(row group) rather
  /// than O(file). Production defaults are 1,000,000.
  /// </summary>
  public const int WriteRowGroupSize = 10_000;

  /// <summary>Rows per bulk-insert batch — the write-side batch for both variants.</summary>
  public const int BulkBatchSize = 4_000;
}
