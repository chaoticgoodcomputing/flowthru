using Flowthru.Data.Storage;

namespace Flowthru.Data.Catalog;

/// <summary>
/// The trait requirements an item declared with
/// <c>.Constrain(t =&gt; t with { … })</c> (ADR 0011). They are a requirement
/// on the binding, not a wrapper around it: hermetic pre-flight checks the
/// selected environment's binding against them, and the declared item refuses
/// the operations they forbid.
/// </summary>
/// <remarks>
/// Successive <c>.Constrain</c> calls compose in declaration order. A
/// constraint that lowers a trait (<c>CanWrite = false</c>,
/// <c>WriteCapacity = 1</c>) narrows what the item may do; one that raises a
/// trait above the binding's (<c>IsPersistent = true</c> over a memory
/// binding) is a requirement that binding can't meet, which pre-flight reports.
/// </remarks>
public sealed class ItemConstraints
{
  private readonly Func<StorageTraits, StorageTraits>? _narrow;

  private ItemConstraints(Func<StorageTraits, StorageTraits>? narrow) => _narrow = narrow;

  /// <summary>No constraints: the binding's traits stand as they are.</summary>
  public static ItemConstraints Empty { get; } = new(null);

  /// <summary><c>true</c> when the item declared no <c>.Constrain</c>.</summary>
  public bool IsEmpty => _narrow is null;

  /// <summary>These constraints followed by <paramref name="narrow"/>.</summary>
  internal ItemConstraints Then(Func<StorageTraits, StorageTraits> narrow)
  {
    ArgumentNullException.ThrowIfNull(narrow);
    var previous = _narrow;
    return new ItemConstraints(previous is null ? narrow : t => narrow(previous(t)));
  }

  /// <summary>
  /// The traits the item has over a binding whose traits are
  /// <paramref name="bindingTraits"/>.
  /// </summary>
  public StorageTraits Apply(StorageTraits bindingTraits)
  {
    ArgumentNullException.ThrowIfNull(bindingTraits);
    return _narrow is null
      ? bindingTraits
      : _narrow(bindingTraits)
        ?? throw new InvalidOperationException(
          "A Constrain delegate returned null; return the traits, e.g. t => t with { … }."
        );
  }

  /// <summary>
  /// The names of the traits these constraints require but a binding with
  /// <paramref name="bindingTraits"/> can't provide: a flag raised from
  /// <c>false</c> to <c>true</c>, or a capacity raised above the binding's.
  /// Empty when the binding satisfies every constraint.
  /// </summary>
  public IReadOnlyList<string> Unsatisfied(StorageTraits bindingTraits)
  {
    var required = Apply(bindingTraits);
    var unsatisfied = new List<string>();
    void Flag(string name, bool binding, bool wanted)
    {
      if (wanted && !binding)
        unsatisfied.Add(name);
    }
    void Capacity(string name, int binding, int wanted)
    {
      if (wanted > binding)
        unsatisfied.Add(name);
    }
    Flag(nameof(StorageTraits.CanRead), bindingTraits.CanRead, required.CanRead);
    Flag(nameof(StorageTraits.CanWrite), bindingTraits.CanWrite, required.CanWrite);
    Flag(nameof(StorageTraits.IsPersistent), bindingTraits.IsPersistent, required.IsPersistent);
    Flag(nameof(StorageTraits.CanStream), bindingTraits.CanStream, required.CanStream);
    Flag(nameof(StorageTraits.CanAppend), bindingTraits.CanAppend, required.CanAppend);
    Flag(
      nameof(StorageTraits.IsTransactional),
      bindingTraits.IsTransactional,
      required.IsTransactional
    );
    Capacity(
      nameof(StorageTraits.WriteCapacity),
      bindingTraits.WriteCapacity,
      required.WriteCapacity
    );
    Capacity(nameof(StorageTraits.ReadCapacity), bindingTraits.ReadCapacity, required.ReadCapacity);
    return unsatisfied;
  }
}
