namespace Flowthru.Data.Catalog;

/// <summary>
/// An item's binding couldn't be resolved in this host: a configured override
/// is malformed (<see cref="BindingContext.Resolve{T}"/>) or the adapter can't
/// be built (<see cref="IBinding{T}.CreateAdapter"/>, typically a missing
/// service). Thrown from the catalog property that declares the item, and
/// turned into <c>PreFlightError.BindingFailed</c> where the host assembles
/// its flows.
/// </summary>
/// <remarks>
/// A catalog property can't return a <c>Validated</c>, so the failure crosses
/// that one frame as an exception and becomes a value at the first seam that
/// can hold one. It stays an <see cref="InvalidOperationException"/> for code
/// that reads a catalog outside a host.
/// </remarks>
internal sealed class ItemBindingException : InvalidOperationException
{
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
}
