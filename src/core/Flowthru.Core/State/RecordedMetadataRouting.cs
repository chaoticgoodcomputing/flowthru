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
  /// <summary>
  /// A catalog, the recorded-metadata item it uses, and its items (with their
  /// staging items): those it declared, or with <c>declareAll</c> every one.
  /// </summary>
  internal sealed record CatalogRoute(
    string Catalog,
    IItem<RecordedMetadata> Item,
    IReadOnlySet<string> Labels,
    IReadOnlyList<IItem> Declared,
    string? Environment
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
      var declared = ItemsOf(catalog, declareAll);
      routes.Add(
        new CatalogRoute(
          label,
          item,
          declared.Select(i => i.Label).ToHashSet(StringComparer.Ordinal),
          declared,
          (catalog as CatalogAbstract)?.SelectedEnvironmentName
        )
      );
    }
    return new RecordedMetadataRouting(host, routes);
  }

  /// <summary>The route of the catalog that declares <paramref name="itemLabel"/>; <c>null</c> when none does.</summary>
  public CatalogRoute? CatalogFor(string itemLabel) =>
    Catalogs.FirstOrDefault(c => c.Labels.Contains(itemLabel));

  private static List<IItem> ItemsOf(object catalog, bool declareAll)
  {
    var items = new List<IItem>();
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
            items.Add(item);
        }
        catch (TargetInvocationException)
        {
          // An item that can't be declared here (a binding that doesn't
          // resolve) holds no state this host could route.
        }
      }
    }
    if (catalog is CatalogAbstract declared)
      items.AddRange(declared.DeclaredItems);
    return items.DistinctBy(i => i.Label).ToList();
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

  /// <summary>
  /// Every ownership record the documents hold, of namespaces and of tables,
  /// by key, with the document holding it, and the refusals of documents that
  /// can't be used. When two documents record one key, the later record wins.
  /// </summary>
  public async Task<Ownership> LoadOwnershipAsync(CancellationToken cancellationToken)
  {
    var namespaces = new Dictionary<string, (OwnershipRecord, IItem<RecordedMetadata>)>(
      StringComparer.Ordinal
    );
    var tables = new Dictionary<string, (TableOwnershipRecord, IItem<RecordedMetadata>)>(
      StringComparer.Ordinal
    );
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
      foreach (var (key, record) in metadata.OwnedNamespaces)
      {
        if (
          !namespaces.TryGetValue(key, out var prior)
          || prior.Item1.RecordedAt < record.RecordedAt
        )
          namespaces[key] = (record, item);
      }
      foreach (var (key, record) in metadata.OwnedTables)
      {
        if (!tables.TryGetValue(key, out var prior) || prior.Item1.RecordedAt < record.RecordedAt)
          tables[key] = (record, item);
      }
    }
    return new Ownership(namespaces, tables, refusals);
  }

  /// <summary>The ownership records the documents hold (<see cref="LoadOwnershipAsync"/>).</summary>
  /// <param name="Namespaces">Each namespace record by namespace key, with the document holding it.</param>
  /// <param name="Tables">Each table record by table key, with the document holding it.</param>
  /// <param name="Refusals">The refusals of documents that can't be used.</param>
  public sealed record Ownership(
    IReadOnlyDictionary<
      string,
      (OwnershipRecord Record, IItem<RecordedMetadata> Document)
    > Namespaces,
    IReadOnlyDictionary<
      string,
      (TableOwnershipRecord Record, IItem<RecordedMetadata> Document)
    > Tables,
    IReadOnlyList<Validation.PreFlight.PreFlightError> Refusals
  );

  /// <summary>Save each change to the document that holds its item.</summary>
  /// <returns>The labels of the items whose changes weren't saved.</returns>
  public async Task<IReadOnlyList<string>> SaveAsync(
    IReadOnlyDictionary<string, InvalidityChange> changes,
    StateWriteLock writeLock,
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
          writeLock,
          cancellationToken
        )
        .ConfigureAwait(false);
      if (!saved)
        unsaved.AddRange(byDocument.Select(c => c.Key));
    }
    return unsaved;
  }
}
