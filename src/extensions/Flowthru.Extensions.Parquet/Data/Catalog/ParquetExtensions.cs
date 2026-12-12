using Flowthru.Data.Schema;
using Flowthru.Data.Storage;
using Flowthru.Data.Storage.Parquet;

namespace Flowthru.Data.Catalog;

/// <summary>
/// Parquet format entry point: <c>.Bind(b =&gt; b.Parquet().OnLocal(…).At(…))</c> on
/// an <c>IEnumerable&lt;TRow&gt;</c> item. Directory-of-Parquet items use
/// <c>b.Directory(f =&gt; f.Parquet())</c>.
/// </summary>
public static class ParquetExtensions
{
  /// <summary>
  /// Bind the item to a Parquet file: <c>.Bind(b =&gt; b.Parquet().OnLocal(…).At(…))</c>.
  /// </summary>
  public static ParquetFormat<TRow> Parquet<TRow>(this BindingBuilder<IEnumerable<TRow>> builder)
    where TRow : notnull, IFlatSchema, IBinarySerializable => new();
}
