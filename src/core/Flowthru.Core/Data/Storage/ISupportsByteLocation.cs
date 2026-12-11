namespace Flowthru.Data.Storage;

/// <summary>
/// Capability seam for byte-level addressing: a medium implementing this
/// interface can say <em>where its bytes live</em> — a local file path or a
/// remote URI plus access handoff — without loading a single row. An engine
/// that reads storage natively reaches an item's bytes through it, by way of
/// the item's in-place view (<c>item.InPlace()</c>).
/// </summary>
/// <remarks>
/// <para>
/// Only storage whose backend is genuinely byte-shaped implements it: file
/// and object media. Direct adapters (EF Core, Sheets, GQL) and in-memory
/// storage have no byte location, so they don't implement it.
/// </para>
/// <para>
/// A binding exposes it through its medium half's
/// <c>IByteAddressableBinding.CreateByteLocation</c>, which a Catalog
/// Developer opts into with <c>.ByteAddressable()</c>.
/// </para>
/// </remarks>
public interface ISupportsByteLocation
{
  /// <summary>
  /// Resolve where this storage's bytes live. Nothing is contacted until
  /// the effect runs; running it resolves the location and — for a remote
  /// location — mints the access handoff through the medium's gateway.
  /// </summary>
  /// <remarks>
  /// The location describes where the bytes live <em>or would land</em>:
  /// a write target is addressable before anything has been written, so
  /// implementations must not fail on absence — existence stays
  /// <see cref="IStorageAdapter{T}.Exists"/>'s question. Failures (an
  /// unresolvable credential chain) surface
  /// as <see cref="Validation.Runtime.RuntimeError"/> through the
  /// <see cref="FlowIO{A}"/> failure channel; nothing throws.
  /// </remarks>
  FlowIO<ByteLocation> LocateBytes();
}
