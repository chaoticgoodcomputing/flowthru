using Flowthru.Data.Storage;

namespace Flowthru.Data.Catalog;

/// <summary>
/// Binary-file binding entry point. Like <see cref="TextExtensions"/> but for
/// <see cref="byte"/>-array content — PNG/JPG/PDF/etc.
/// </summary>
public static class BinaryExtensions
{
  /// <summary>
  /// Bind the item to a binary file: <c>.Bind(b =&gt; b.Binary().OnLocal(…).At(…))</c>.
  /// </summary>
  public static BinaryFormat Binary(this BindingBuilder<byte[]> builder) => new();
}
