using Flowthru.Data.Catalog;
using Flowthru.Data.Storage;

namespace Flowthru.Extensions.Google.Sheets.Tests.Support;

/// <summary>
/// A catalog item over an existing adapter whose anchor declares
/// <c>.Constrain(narrow)</c>, the way a catalog declares one.
/// </summary>
internal static class ConstrainedItem
{
  public static IItem<T> Of<T>(IItem<T> item, Func<StorageTraits, StorageTraits> narrow)
    where T : notnull => new Catalog<T>(item.Label, ((Item<T>)item).Storage, narrow).Item;

  private sealed class Catalog<T>(
    string label,
    IStorageAdapter<T> adapter,
    Func<StorageTraits, StorageTraits> narrow
  ) : CatalogAbstract
    where T : notnull
  {
    public IItem<T> Item =>
      Declare(
        Flowthru
          .Data.Catalog.Item.Of<T>(label)
          .Constrain(narrow)
          .Bind(_ => new AdapterBinding<T>(adapter))
      );
  }

  private sealed record AdapterBinding<T>(IStorageAdapter<T> Adapter) : IBinding<T>
    where T : notnull
  {
    public IReadOnlyList<global::Flowthru.Data.Quality.ResourceCheck> ResourceChecks => [];
    public IReadOnlyList<global::Flowthru.Validation.Runtime.ServiceDependency> ServiceDependencies =>
      [];
    public global::Flowthru.Data.Quality.StructuralChecks<T> StructuralChecks =>
      global::Flowthru.Data.Quality.StructuralChecks<T>.Standard;
    public global::Flowthru.Data.Catalog.BindingTraits Traits =>
      global::Flowthru.Data.Catalog.BindingTraits.Default;

    public string Format => "adapter";

    public IReadOnlyDictionary<string, string> Values { get; } = new Dictionary<string, string>();

    public IBinding<T> WithValues(IReadOnlyDictionary<string, string> values) => this;

    public IStorageAdapter<T> CreateAdapter(BindingContext context) => Adapter;
  }
}
