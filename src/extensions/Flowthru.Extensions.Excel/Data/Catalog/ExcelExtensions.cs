using Flowthru.Data.Schema;
using Flowthru.Data.Storage;
using Flowthru.Data.Storage.Excel;

namespace Flowthru.Data.Catalog;

/// <summary>
/// Excel (.xlsx) binding entry point: <c>.Bind(b =&gt; b.Excel().AtPath(…))</c>
/// on an <c>IEnumerable&lt;TRow&gt;</c> item. Directory-of-Excel items use
/// <c>b.Directory(f =&gt; f.Excel())</c>.
/// </summary>
public static class ExcelExtensions
{
  /// <summary>
  /// Bind the item to a worksheet of a read-only Excel (.xlsx) workbook:
  /// <c>.Bind(b =&gt; b.Excel().AtPath(…).WithSheet("Sheet1"))</c>.
  /// </summary>
  public static ExcelBinding<TRow> Excel<TRow>(this BindingBuilder<IEnumerable<TRow>> builder)
    where TRow : notnull, IFlatSchema, ITextSerializable => new();
}
