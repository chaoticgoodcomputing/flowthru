using Flowthru.Data.Schema;
using Flowthru.Data.Storage;
using Flowthru.Data.Storage.Excel;

namespace Flowthru.Data.Catalog;

/// <summary>
/// Excel (.xlsx) format entry point: <c>.Bind(b =&gt; b.Excel().WithSheet(…).OnLocal(…).At(…))</c>
/// on an <c>IEnumerable&lt;TRow&gt;</c> item. Directory-of-Excel items use
/// <c>b.Directory(f =&gt; f.Excel().WithSheet(…))</c>.
/// </summary>
public static class ExcelExtensions
{
  /// <summary>
  /// Bind the item to a worksheet of a read-only Excel (.xlsx) workbook:
  /// <c>.Bind(b =&gt; b.Excel().WithSheet("Sheet1").OnLocal(…).At(…))</c>.
  /// </summary>
  public static ExcelFormat<TRow> Excel<TRow>(this BindingBuilder<IEnumerable<TRow>> builder)
    where TRow : notnull, IFlatSchema, ITextSerializable => new();
}
