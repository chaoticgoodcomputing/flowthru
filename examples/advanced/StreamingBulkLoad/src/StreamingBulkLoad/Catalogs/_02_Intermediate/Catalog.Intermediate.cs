using Flowthru.Data.Catalog;
using Flowthru.Data.Storage.EFCore;
using Flowthru.Prelude;
using Microsoft.EntityFrameworkCore;
using StreamingBulkLoad.Catalogs._01_Raw.Schemas;

namespace StreamingBulkLoad.Catalogs;

public partial class Catalog
{
  /// <summary>
  /// The SQLite <c>Transactions</c> table as an <em>eager</em> bulk-write target.
  /// The step hands it the whole dataset, already in memory because the eager
  /// Parquet Load buffered the file, so peak memory is O(file). The bulk save
  /// inserts it in <see cref="BulkBatchSize"/>-row batches inside one
  /// transaction: it commits once, the same way the streaming sink does, so the
  /// variants differ in <em>memory grain</em>, not in how they talk to SQLite.
  /// </summary>
  public IItem<IEnumerable<TransactionRecord>> EagerTransactionsTable =>
    Declare(
      Item.Of<IEnumerable<TransactionRecord>>("EagerTransactionsTable")
        .CheckWriteTarget()
        .Bind(b =>
          b.Using<TransactionsDbContext>()
            .EFCoreTable()
            .WithBulkSave(BulkSave.Insert, new BulkSaveOptions { BatchSize = BulkBatchSize })
        )
    );

  /// <summary>
  /// A fresh streaming bulk-insert sink over the same <c>Transactions</c> table.
  /// Opens one transaction, writes one <see cref="BulkBatchSize"/>-row batch per
  /// arriving chunk, commits on success (rolls back on mid-stream failure) — so
  /// the write is O(batch). The streaming Flow's <c>AddBulkLoad</c> drives it.
  /// A fresh sink per call because a sink is single-use (it owns a transaction).
  /// </summary>
  /// <param name="contextFactory">The host's factory, one context per operation.</param>
  public static IFlowSink<TransactionRecord> NewTransactionSink(
    IDbContextFactory<TransactionsDbContext> contextFactory
  ) =>
    BulkSink.Insert<TransactionRecord, TransactionsDbContext>(
      contextFactory,
      new BulkSaveOptions { BatchSize = BulkBatchSize }
    );
}
