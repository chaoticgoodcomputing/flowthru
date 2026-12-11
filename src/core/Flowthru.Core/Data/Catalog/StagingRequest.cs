namespace Flowthru.Data.Catalog;

/// <summary>
/// What Core hands an <see cref="IStageableBinding"/> when it derives an
/// item's staging binding: the item's label and its resolved binding, with
/// a way to move the item's format onto another medium.
/// </summary>
/// <typeparam name="T">The item's container type.</typeparam>
public sealed class StagingRequest<T>
  where T : notnull
{
  /// <summary>A request to derive the staging binding of the item <paramref name="itemLabel"/>.</summary>
  /// <param name="itemLabel">The item's label (<c>Orders</c>).</param>
  /// <param name="binding">The item's binding, resolved for the selected environment.</param>
  public StagingRequest(string itemLabel, IBinding<T> binding)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(itemLabel);
    ItemLabel = itemLabel;
    Binding = binding ?? throw new ArgumentNullException(nameof(binding));
  }

  /// <summary>The item's label (<c>Orders</c>).</summary>
  public string ItemLabel { get; }

  /// <summary>The staging item's label (<c>Orders.Staging</c>).</summary>
  public string StagingLabel => WapItems.StagingLabel(ItemLabel);

  /// <summary>The item's binding, resolved for the selected environment.</summary>
  public IBinding<T> Binding { get; }

  /// <summary>
  /// The item's file format on <paramref name="medium"/>: the staging binding
  /// of a medium that stages somewhere else, of its own kind or another
  /// (an object-store file staged on local disk).
  /// </summary>
  /// <exception cref="InvalidOperationException">
  /// The item's binding isn't a file binding (a format joined with a medium),
  /// so it has no format to move.
  /// </exception>
  public IBinding<T> OnMedium<TMedium>(TMedium medium)
    where TMedium : Medium<TMedium>
  {
    ArgumentNullException.ThrowIfNull(medium);
    return Binding is IFileBinding<T> file
      ? file.On(medium)
      : throw new InvalidOperationException(
        $"Item '{ItemLabel}': its {Binding.Format} binding isn't a file binding, so its "
          + "format can't be moved onto another medium."
      );
  }
}

/// <summary>A file binding, whatever its format and medium types.</summary>
/// <typeparam name="T">The value one file holds.</typeparam>
internal interface IFileBinding<T>
  where T : notnull
{
  /// <summary>This binding's format on <paramref name="medium"/>.</summary>
  IBinding<T> On<TMedium>(TMedium medium)
    where TMedium : Medium<TMedium>;
}
