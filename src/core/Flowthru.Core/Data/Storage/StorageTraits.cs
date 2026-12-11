namespace Flowthru.Data.Storage;

/// <summary>
/// What a live storage adapter says about itself: whether it can be read and
/// whether it can be written. Both default to <c>true</c>; an adapter narrows
/// them (a read-only HTTP medium, a format with no writer).
/// </summary>
/// <remarks>
/// <para>
/// These are the adapter's own account, read by the adapter itself (a
/// read-only adapter refuses <c>Save</c>) and by layers that compose
/// adapters. Pre-flight doesn't judge an item by them: what an item may do is
/// its declaration's restrictions (<see cref="Flowthru.Data.Catalog.ItemConstraints"/>),
/// and what its binding can do is the capabilities its binding's halves
/// declare (<c>.Persistent()</c>, <c>.Streamable()</c>, …), both known
/// without building the adapter.
/// </para>
/// <para>
/// Nothing else is said here. Persistence is the medium half's
/// <see cref="Flowthru.Data.Catalog.IPersistentMedium"/>, streaming is the
/// binding's <see cref="Flowthru.Data.Catalog.IStreamableBinding{TRow}"/> (and a
/// format's <see cref="IFormatStreamReader{TRow}"/>), the write mode is the
/// binding's <see cref="Flowthru.Data.Catalog.BindingTraits.WriteMode"/>, and
/// an all-or-nothing write is staging. Each is evidence a declaration opts
/// into, so a flag here would be a second account that nothing reads.
/// </para>
/// </remarks>
public record StorageTraits
{
  /// <summary>Can data be read from this source? Default <c>true</c>.</summary>
  public bool CanRead { get; init; } = true;

  /// <summary>Can data be written to this source? Default <c>true</c>.</summary>
  public bool CanWrite { get; init; } = true;
}
