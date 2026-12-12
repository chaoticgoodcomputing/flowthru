using Flowthru.Data.Storage;

namespace Flowthru.Data.Catalog;

/// <summary>
/// Plain-text-file binding entry point. Text items are always
/// <see cref="string"/>-typed; if you need structure, use Json/Csv/Parquet.
/// </summary>
public static class TextExtensions
{
  /// <summary>
  /// Bind the item to a plain-text file: <c>.Bind(b =&gt; b.Text().OnLocal(…).At(…))</c>.
  /// </summary>
  public static TextFormat Text(this BindingBuilder<string> builder) => new();
}
