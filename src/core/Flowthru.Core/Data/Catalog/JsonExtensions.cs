using Flowthru.Data.Schema;
using Flowthru.Data.Storage;

namespace Flowthru.Data.Catalog;

/// <summary>
/// JSON binding entry points: <c>.Bind(b =&gt; b.Json().AtPath(…))</c>. The
/// singleton form binds a <c>T : IStructuredSerializable</c> item to a file
/// holding one JSON object; the array form binds an
/// <c>IEnumerable&lt;TRow&gt;</c> item to a file holding a JSON array.
/// Directory-of-JSON items use <c>b.Directory(f =&gt; f.Json())</c>.
/// </summary>
public static class JsonExtensions
{
  /// <summary>
  /// Bind the item to a JSON file holding one <typeparamref name="T"/>:
  /// <c>.Bind(b =&gt; b.Json().AtPath(…))</c>.
  /// </summary>
  public static JsonBinding<T> Json<T>(this BindingBuilder<T> builder)
    where T : notnull, IStructuredSerializable => new();

  /// <summary>
  /// Bind the item to a JSON file holding an array of
  /// <typeparamref name="TRow"/>: <c>.Bind(b =&gt; b.Json().AtPath(…))</c>.
  /// </summary>
  public static JsonArrayBinding<TRow> Json<TRow>(this BindingBuilder<IEnumerable<TRow>> builder)
    where TRow : notnull, IStructuredSerializable => new();
}
