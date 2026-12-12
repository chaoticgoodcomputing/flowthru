namespace Flowthru.Data.Catalog;

/// <summary>
/// An item's binding couldn't be resolved in this host: a configured override
/// is malformed (<see cref="BindingContext.Resolve{T}"/>) or the adapter can't
/// be built (<see cref="IBinding{T}.CreateAdapter"/>, typically a missing
/// service). Thrown from the catalog property that declares the item, and
/// turned into <c>PreFlightError.BindingFailed</c> where the host assembles
/// its flows, or into the extension's own error when the binding refused with
/// a <see cref="BindingRefusedException"/>.
/// </summary>
/// <remarks>
/// A catalog property can't return a <c>Validated</c>, so the failure crosses
/// that one frame as an exception and becomes a value at the first seam that
/// can hold one. It stays an <see cref="InvalidOperationException"/> for code
/// that reads a catalog outside a host. Inside <see cref="Collecting{TResult}"/>
/// it isn't thrown at all, so the host can report every unbindable item at once.
/// </remarks>
internal sealed class ItemBindingException : InvalidOperationException
{
  private static readonly AsyncLocal<List<ItemBindingException>?> _collected = new();

  private ItemBindingException(string itemLabel, InvalidOperationException inner)
    : base(inner.Message, inner)
  {
    ItemLabel = itemLabel;
  }

  /// <summary>The label of the item that couldn't be bound.</summary>
  public string ItemLabel { get; }

  /// <summary>
  /// Run <paramref name="bind"/>, rethrowing a binding's
  /// <see cref="InvalidOperationException"/> as an
  /// <see cref="ItemBindingException"/> for <paramref name="itemLabel"/>.
  /// </summary>
  internal static TResult Wrap<TResult>(string itemLabel, Func<TResult> bind)
  {
    try
    {
      return bind();
    }
    catch (InvalidOperationException ex) when (ex is not ItemBindingException)
    {
      throw new ItemBindingException(itemLabel, ex);
    }
  }

  /// <summary>
  /// Run <paramref name="run"/> (a flow factory reading catalog items) so that
  /// an item that can't be bound is recorded and stood in for
  /// (<see cref="TryRecord"/>) instead of stopping it at the first. Returns
  /// every distinct failure; when there is one, <paramref name="run"/>'s result
  /// is built from stand-ins and must not run, and is <c>default</c> if the
  /// stand-ins made it throw.
  /// </summary>
  internal static (
    TResult? Result,
    IReadOnlyList<ItemBindingException> Failures
  ) Collecting<TResult>(Func<TResult> run)
  {
    var outer = _collected.Value;
    var failures = new List<ItemBindingException>();
    _collected.Value = failures;
    try
    {
      return (run(), Distinct(failures));
    }
    catch (Exception) when (failures.Count > 0)
    {
      return (default, Distinct(failures));
    }
    finally
    {
      _collected.Value = outer;
    }
  }

  /// <summary>
  /// Record <paramref name="failure"/> when a <see cref="Collecting{TResult}"/>
  /// is active; <c>false</c> (the caller rethrows) when none is.
  /// </summary>
  internal static bool TryRecord(ItemBindingException failure)
  {
    if (_collected.Value is not { } failures)
      return false;
    failures.Add(failure);
    return true;
  }

  private static IReadOnlyList<ItemBindingException> Distinct(
    List<ItemBindingException> failures
  ) => failures.DistinctBy(f => f.ItemLabel, StringComparer.Ordinal).ToArray();
}
