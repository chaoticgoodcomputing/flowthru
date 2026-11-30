namespace Flowthru.Data.Storage;

/// <summary>
/// Capability matrix for a storage implementation. Defaults represent
/// filesystem-file baseline behavior; constraints narrow it (e.g.,
/// read-only, non-persistent) and capabilities widen it (e.g., streamable,
/// transactional).
/// </summary>
/// <remarks>
/// <para>
/// Adapter authors declare these traits to describe what their storage
/// medium intrinsically supports. Pre-flight uses the traits to fail fast
/// when a flow attempts an operation the storage cannot satisfy
/// (e.g., writing to a read-only source).
/// </para>
/// <para>
/// Catalog authors state what an item requires of its binding with
/// <c>.Constrain(t =&gt; t with { … })</c> on the item anchor (ADR 0011). That
/// is a requirement, not a wrapper: hermetic pre-flight checks the selected
/// environment's binding against it and reports one the binding can't meet,
/// and the declared item refuses the operations it forbids
/// (<see cref="Flowthru.Data.Catalog.ItemConstraints"/>).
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

  // ── Concurrency capacity (conflict gating, [ADR-0006](/src/core/docs/adr/0006-concurrency-conflict-relation-and-resource-profiles.md)) ──

  /// <summary>
  /// Maximum number of concurrent <em>writers</em> the medium tolerates.
  /// <see cref="int.MaxValue"/> (the default) is unbounded — the medium
  /// imposes no write-concurrency limit. A single-writer medium (SQLite)
  /// declares <c>1</c>; a pooled server declares its pool size. The
  /// scheduler serializes steps whose output items share a finite-capacity
  /// resource (see <see cref="Flowthru.Validation.Runtime.ServiceProfile.Capacity"/>).
  /// An item's <c>.Constrain</c> may require a lower value; requiring a
  /// higher one than the binding declares fails hermetic pre-flight.
  /// </summary>
  public int WriteCapacity { get; init; } = int.MaxValue;

  /// <summary>
  /// Maximum number of concurrent <em>readers</em> the medium tolerates.
  /// <see cref="int.MaxValue"/> (the default) is unbounded — concurrent
  /// reads of one resource usually don't conflict (SQLite allows many
  /// readers). A medium that can't be read concurrently lowers this. As with
  /// <see cref="WriteCapacity"/>, a <c>.Constrain</c> may only require less.
  /// </summary>
  public int ReadCapacity { get; init; } = int.MaxValue;
}
