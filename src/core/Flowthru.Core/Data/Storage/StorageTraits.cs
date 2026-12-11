namespace Flowthru.Data.Storage;

/// <summary>
/// What a live storage adapter says about itself. Defaults represent
/// filesystem-file baseline behavior; an adapter narrows them (e.g.,
/// read-only, non-persistent) or widens them (e.g., streamable,
/// transactional).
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
/// </remarks>
public record StorageTraits
{
  // ── Constraints (narrow from baseline = filesystem file) ──

  /// <summary>Can data be read from this source? Default <c>true</c>.</summary>
  public bool CanRead { get; init; } = true;

  /// <summary>Can data be written to this source? Default <c>true</c>.</summary>
  public bool CanWrite { get; init; } = true;

  /// <summary>Does data survive across pipeline runs? Default <c>true</c>.</summary>
  public bool IsPersistent { get; init; } = true;

  // ── Capabilities (widen beyond baseline) ──

  /// <summary>Can data be lazily streamed without full materialization? Default <c>false</c>.</summary>
  public bool CanStream { get; init; } = false;

  /// <summary>Can data be appended without replacing existing data? Default <c>false</c>.</summary>
  public bool CanAppend { get; init; } = false;

  /// <summary>Are writes atomic (all-or-nothing)? Default <c>false</c>.</summary>
  public bool IsTransactional { get; init; } = false;
}
