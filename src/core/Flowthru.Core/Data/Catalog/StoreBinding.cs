using Flowthru.Data.Storage;
using Flowthru.Validation.Runtime;

namespace Flowthru.Data.Catalog;

/// <summary>
/// Base record for a store's binding description: a database, a service, or
/// anything else that is its own format and its own medium. It fills both
/// halves of <see cref="IBinding{T, TFormat, TMedium}"/> with itself, so the
/// capability interfaces the store implements
/// (<see cref="IStreamableBinding{TRow}"/>, <see cref="IStagedWriteBinding{T}"/>,
/// <see cref="IStagingMedium"/>, …) satisfy an anchor's opt-ins on either half.
/// </summary>
/// <remarks>
/// A derived store returns itself from <see cref="Self"/>
/// (<c>protected override MyBinding Self =&gt; this;</c>). The halves are
/// read through it rather than by casting <c>this</c>, so a record that names
/// another type as <typeparamref name="TSelf"/> still hands back a genuine
/// <typeparamref name="TSelf"/>.
/// </remarks>
/// <typeparam name="T">The item's container type.</typeparam>
/// <typeparam name="TSelf">The deriving record.</typeparam>
public abstract record StoreBinding<T, TSelf>
  : IBinding<T, TSelf, TSelf>,
    IAnd<TSelf, TSelf>,
    IDeclaresByteEncoding
  where T : notnull
  where TSelf : StoreBinding<T, TSelf>
{
  /// <summary>This store as its own type.</summary>
  protected abstract TSelf Self { get; }

  /// <inheritdoc/>
  public abstract string Format { get; }

  /// <summary>
  /// How the store's bytes are encoded, for an engine that reads or writes
  /// them in place. <see cref="ByteEncoding.Opaque"/> by default: a store
  /// that is <see cref="IByteAddressableBinding"/> over bytes in a well-known
  /// encoding overrides it.
  /// </summary>
  public virtual ByteEncoding ByteEncoding => new ByteEncoding.Opaque(Format);

  /// <inheritdoc/>
  public abstract IReadOnlyDictionary<string, string> Values { get; }

  /// <inheritdoc/>
  public abstract IReadOnlyList<string> AcceptedKeys { get; }

  /// <summary>
  /// A copy with <paramref name="values"/> applied; keys outside
  /// <see cref="AcceptedKeys"/> are ignored.
  /// Returns the store's own type, so configuration never changes what it can do.
  /// </summary>
  public abstract TSelf WithValues(IReadOnlyDictionary<string, string> values);

  /// <inheritdoc/>
  public abstract IStorageAdapter<T> CreateAdapter(BindingContext context);

  /// <inheritdoc/>
  public virtual IReadOnlyList<ServiceDependency> ServiceDependencies => [];

  /// <inheritdoc/>
  public virtual IReadOnlyList<Quality.ResourceCheck> ResourceChecks => [];

  /// <inheritdoc/>
  public virtual Quality.StructuralChecks<T> StructuralChecks =>
    Quality.StructuralChecks<T>.Standard;

  /// <inheritdoc/>
  public virtual BindingTraits Traits => BindingTraits.Default;

  /// <summary>The format half: this store.</summary>
  public TSelf FormatPart => Self;

  /// <summary>The medium half: this store.</summary>
  public TSelf MediumPart => Self;

  IBinding<T> IBinding<T>.WithValues(IReadOnlyDictionary<string, string> values) =>
    WithValues(values);

  IBinding<T, TSelf, TSelf> IBinding<T, TSelf, TSelf>.WithValues(
    IReadOnlyDictionary<string, string> values
  ) => WithValues(values);

  TSelf IAnd<TSelf, TSelf>.Left => Self;

  TSelf IAnd<TSelf, TSelf>.Right => Self;
}
