using System.Reflection;
using Flowthru.Caching;
using Flowthru.Data.Catalog;
using Flowthru.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace Flowthru.State;

/// <summary>
/// Which recorded-metadata document holds each item's durable state: the one
/// its catalog's Catalog Developer bound, else the host's. An item no
/// registered catalog declares uses the host's.
/// </summary>
internal sealed class RecordedMetadataRouting
{
  /// <summary>A catalog and the recorded-metadata item it uses.</summary>
  internal sealed record CatalogRoute(
    string Catalog,
    IItem<RecordedMetadata> Item,
    IReadOnlySet<string> Labels
  );

  private readonly Dictionary<string, IItem<RecordedMetadata>> _byLabel;

  private RecordedMetadataRouting(
    IItem<RecordedMetadata> host,
    IReadOnlyList<CatalogRoute> catalogs
  )
  {
    Host = host;
    Catalogs = catalogs;
    _byLabel = new Dictionary<string, IItem<RecordedMetadata>>(StringComparer.Ordinal);
    foreach (var route in catalogs)
    foreach (var label in route.Labels)
      _byLabel.TryAdd(label, route.Item);
  }

  /// <summary>The host's recorded-metadata item.</summary>
  public IItem<RecordedMetadata> Host { get; }

  /// <summary>Every registered catalog, in registration order.</summary>
  public IReadOnlyList<CatalogRoute> Catalogs { get; }

  /// <summary>Every distinct recorded-metadata item, the host's first.</summary>
  public IReadOnlyList<IItem<RecordedMetadata>> Items =>
    new[] { Host }.Concat(Catalogs.Select(c => c.Item)).Distinct().ToList();

  /// <summary>The document holding <paramref name="itemLabel"/>'s durable state.</summary>
  public IItem<RecordedMetadata> DocumentFor(string itemLabel) =>
    _byLabel.TryGetValue(itemLabel, out var item) ? item : Host;

  /// <summary>
  /// The routing of the host's registered catalogs; <c>null</c> when the host
  /// registers no recorded-metadata item. With <paramref name="declareAll"/>
  /// every item property of each catalog is read, so the routing covers items
  /// no flow uses; otherwise a catalog contributes the items flows declared.
  /// </summary>
  public static RecordedMetadataRouting? Build(
    IServiceProvider services,
    IEnumerable<Type> catalogTypes,
    bool declareAll
  )
  {
    var host = services.GetService<IItem<RecordedMetadata>>();
    if (host is null)
      return null;
    var routes = new List<CatalogRoute>();
    foreach (var type in catalogTypes.Distinct())
    {
      if (services.GetService(type) is not { } catalog)
        continue;
      var label = (catalog as CatalogAbstract)?.CatalogLabel ?? type.Name;
      var binding = (catalog as CatalogAbstract)?.RecordedMetadataBinding();
      var item = binding is null
        ? host
        : RecordedMetadataStorage.Bind(services, binding, RecordedMetadataStorage.LabelFor(label));
      routes.Add(new CatalogRoute(label, item, LabelsOf(catalog, declareAll)));
    }
    return new RecordedMetadataRouting(host, routes);
  }

  private static HashSet<string> LabelsOf(object catalog, bool declareAll)
  {
    var labels = new HashSet<string>(StringComparer.Ordinal);
    if (declareAll || catalog is not CatalogAbstract)
    {
      foreach (
        var property in catalog
          .GetType()
          .GetProperties(BindingFlags.Public | BindingFlags.Instance)
          .Where(p =>
            typeof(IItem).IsAssignableFrom(p.PropertyType) && p.GetIndexParameters().Length == 0
          )
      )
      {
        try
        {
          if (property.GetValue(catalog) is IItem item)
            labels.Add(item.Label);
        }
        catch (TargetInvocationException)
        {
          // An item that can't be declared here (a binding that doesn't
          // resolve) holds no state this host could route.
        }
      }
    }
    if (catalog is CatalogAbstract declared)
      labels.UnionWith(declared.DeclaredItems.Select(i => i.Label));
    return labels;
  }

  /// <summary>
  /// Load every document the run uses, and the invalid marks each holds for
  /// the items it owns. Returns the refusals of documents a run can't use.
  /// </summary>
  public async Task<(
    IReadOnlyDictionary<string, InvalidItemMark> Marks,
    IReadOnlyList<Validation.PreFlight.PreFlightError> Refusals
  )> LoadAsync(CancellationToken cancellationToken)
  {
    var marks = new Dictionary<string, InvalidItemMark>(StringComparer.Ordinal);
    var refusals = new List<Validation.PreFlight.PreFlightError>();
    foreach (var item in Items)
    {
      var load = await RecordedMetadataStore
        .LoadAsync(item, cancellationToken)
        .ConfigureAwait(false);
      if (RecordedMetadataStore.RefusalOf(load) is { } refusal)
      {
        if (!refusals.Contains(refusal))
          refusals.Add(refusal);
        continue;
      }
      if (!load.TryGetMetadata(out var metadata))
        continue;
      foreach (var (label, mark) in metadata.InvalidItems)
      {
        if (ReferenceEquals(DocumentFor(label), item))
          marks[label] = mark;
      }
    }
    return (marks, refusals);
  }

  /// <summary>Save each change to the document that holds its item.</summary>
  /// <returns>The labels of the items whose changes weren't saved.</returns>
  public async Task<IReadOnlyList<string>> SaveAsync(
    IReadOnlyDictionary<string, InvalidityChange> changes,
    CancellationToken cancellationToken
  )
  {
    var unsaved = new List<string>();
    foreach (var byDocument in changes.GroupBy(c => DocumentFor(c.Key)))
    {
      var saved = await RecordedMetadataStore
        .SaveAsync(
          byDocument.Key,
          byDocument.ToDictionary(c => c.Key, c => c.Value, StringComparer.Ordinal),
          cancellationToken
        )
        .ConfigureAwait(false);
      if (!saved)
        unsaved.AddRange(byDocument.Select(c => c.Key));
    }
    return unsaved;
  }
}
