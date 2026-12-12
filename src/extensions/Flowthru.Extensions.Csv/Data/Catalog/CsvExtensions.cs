using Flowthru.Data.Schema;
using Flowthru.Data.Storage;
using Flowthru.Data.Storage.Csv;

namespace Flowthru.Data.Catalog;

/// <summary>
/// CSV format entry point: <c>.Bind(b =&gt; b.Csv().OnLocal(…).At(…))</c> on an
/// <c>IEnumerable&lt;TRow&gt;</c> item. The row type must satisfy
/// <see cref="IFlatSchema"/> + <see cref="ITextSerializable"/>, both of which
/// the <c>[FlowthruSchema]</c> source generator emits when the schema's shape
/// is CSV-compatible. Directory-of-CSV items use
/// <c>b.Directory(f =&gt; f.Csv())</c>.
/// </summary>
public static class CsvExtensions
{
  /// <summary>
  /// Bind the item to a CSV file: <c>.Bind(b =&gt; b.Csv().OnLocal(…).At(…))</c>.
  /// </summary>
  public static CsvFormat<TRow> Csv<TRow>(this BindingBuilder<IEnumerable<TRow>> builder)
    where TRow : notnull, IFlatSchema, ITextSerializable => new();
}
