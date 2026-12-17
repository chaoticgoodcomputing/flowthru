using Flowthru.Data.Catalog;
using Flowthru.Data.Storage.Parquet;
using Flowthru.Prelude;
using StreamingBulkLoad.Catalogs._01_Raw.Schemas;
using StreamingBulkLoad.Flows.StreamingIngest.Steps;

namespace StreamingBulkLoad.Catalogs;

public partial class Catalog
{
  /// <summary>
  /// The multi-row-group Parquet dataset both variants read. Written once by the
  /// dataset generator with <see cref="WriteRowGroupSize"/>-row groups. In
  /// production this file would live in object storage (S3) — a forward-only
  /// stream that exercises the core make-seekable spill — but the streaming grain
  /// is identical on a local file.
  /// </summary>
  public IItem<IEnumerable<TransactionRecord>> RawTransactions =>
    Declare(
      Item.Of<IEnumerable<TransactionRecord>>("RawTransactions")
        .Streamable()
        .CheckConformsToSchema()
        .Bind(b =>
          b.Parquet()
            .WithOptions(
              new ParquetItemOptions<TransactionRecord> { RowGroupSize = WriteRowGroupSize }
            )
            .OnLocal(LocalRoot.Data)
            .At("01_Raw/transactions.parquet")
        )
    );

  /// <summary>
  /// The streaming, transformed view of <see cref="RawTransactions"/>:
  /// <c>.AsStream().Map(Normalize).Where(IsValid)</c> wrapped as a read-only Item
  /// so <c>AddBulkLoad</c> can consume it on the DAG. O(batch) peak memory.
  /// </summary>
  public IReadOnlyItem<FlowSource<TransactionRecord>> CleanTransactionStream =>
    new CleanTransactionStreamView("CleanTransactionStream", RawTransactions.AsStream());

  /// <summary>
  /// The measured facts, written by the harness in <c>Program.cs</c>: one row per
  /// ingest variant. A Raw CSV so the Reporting Flow reads it like any other input.
  /// </summary>
  public IItem<IEnumerable<MemorySample>> MemorySamples =>
    Declare(
      Item.Of<IEnumerable<MemorySample>>("MemorySamples")
        .CheckConformsToSchema()
        .Bind(b => b.Csv().OnLocal(LocalRoot.Data).At("01_Raw/memory_samples.csv"))
    );

  /// <summary>Markdown template for the memory report — <c>{{token}}</c> placeholders filled by the renderer step.</summary>
  public IItem<string> MemoryReportTemplate =>
    Declare(
      Item.Of<string>("MemoryReportTemplate")
        .CheckConformsToSchema()
        .Bind(b => b.Text().OnLocal(LocalRoot.Data).At("01_Raw/memory_report.md"))
    );
}
