using Flowthru.Data.Catalog;
using Flowthru.Data.Storage;
using Flowthru.Hosting;

namespace Flowthru.State;

/// <summary>
/// The engine behind <c>flowthru clean</c>: plans, and with <c>--apply</c>
/// makes, the drop of exactly what Flowthru owns: each table it created, then
/// each namespace it created or adopted that is empty once those are gone.
/// It also adopts a namespace that already exists (<c>flowthru clean adopt</c>).
/// </summary>
/// <remarks>
/// <para>
/// <strong>Only what Flowthru owns.</strong> A table is dropped only when the
/// recorded metadata holds an ownership record for it and the provider still
/// reports the object ID the record holds. A namespace is dropped only when
/// it has a record whose object ID still matches and nothing is left in it
/// once the owned tables are dropped; nothing is ever dropped with what it
/// holds (no <c>CASCADE</c>). A table or namespace with no record, or whose
/// object ID changed (dropped and created again outside Flowthru), is never
/// dropped. Normal runs, dry runs included, never drop anything.
/// </para>
/// <para>
/// <strong>Scoped to the catalogs.</strong> Only the tables recorded for, and
/// the namespaces of, items the registered catalogs declare (with their
/// staging items) are considered, in each catalog's selected environment.
/// </para>
/// <para>
/// <strong>Flowthru's own state last.</strong> A table or namespace holding a
/// recorded-metadata document is dropped after everything else, since the
/// others' records are removed from it first, and only when the document
/// would hold no record of anything clean keeps.
/// </para>
/// </remarks>
public sealed class NamespaceCleaner
{
  private const int MaxListed = 5;

  private readonly IServiceProvider _services;
  private readonly FlowthruServiceBuilder _registry;

  internal NamespaceCleaner(IServiceProvider services, FlowthruServiceBuilder registry)
  {
    _services = services;
    _registry = registry;
  }

  /// <summary>What <c>flowthru clean</c> would drop. Drops and writes nothing.</summary>
  /// <param name="catalogs">The labels of the catalogs to clean; <c>null</c> or empty for every one.</param>
  /// <param name="cancellationToken">Cancels the plan.</param>
  /// <exception cref="ArgumentException"><paramref name="catalogs"/> names a catalog the host doesn't register.</exception>
  /// <exception cref="InvalidOperationException">A recorded-metadata document can't be used.</exception>
  public async Task<CleanPlan> PlanAsync(
    IReadOnlyCollection<string>? catalogs = null,
    CancellationToken cancellationToken = default
  ) => (await BuildAsync(catalogs, cancellationToken).ConfigureAwait(false)).ToPlan();

  /// <summary>
  /// Drop every table and namespace the plan drops, and remove the records of
  /// those dropped or already gone. Returns the plan with each entry's
  /// outcome.
  /// </summary>
  /// <param name="catalogs">The labels of the catalogs to clean; <c>null</c> or empty for every one.</param>
  /// <param name="stateLockWait">
  /// How long to wait for the state lock of the recorded metadata while a run
  /// or another operation holds it. Cleaning holds every document's lock
  /// alone, so no run provisions into a namespace while it is dropped.
  /// </param>
  /// <param name="cancellationToken">Cancels the clean-up; what was already dropped stays dropped.</param>
  /// <exception cref="ArgumentException"><paramref name="catalogs"/> names a catalog the host doesn't register.</exception>
  /// <exception cref="Validation.PreFlight.PreFlightFailedException">The state lock wasn't taken (FT3030, FT3031, FT3032).</exception>
  /// <exception cref="InvalidOperationException">A recorded-metadata document can't be used.</exception>
  public async Task<CleanPlan> ApplyAsync(
    IReadOnlyCollection<string>? catalogs = null,
    TimeSpan stateLockWait = default,
    CancellationToken cancellationToken = default
  )
  {
    await using var stateLock = await HoldAsync("clean", stateLockWait, cancellationToken)
      .ConfigureAwait(false);
    var work = await BuildAsync(catalogs, cancellationToken).ConfigureAwait(false);
    var dropped = new HashSet<IItem<RecordedMetadata>>(ReferenceEqualityComparer.Instance);

    await DropTablesAsync(work.Tables.Where(t => !t.HoldsState), cancellationToken)
      .ConfigureAwait(false);
    await DropNamespacesAsync(work.Namespaces.Where(n => !n.HoldsState), cancellationToken)
      .ConfigureAwait(false);
    await ForgetAsync(work, dropped, stateLock, cancellationToken).ConfigureAwait(false);

    // Flowthru's own state, last: a document goes with the table that holds
    // it, so it may go only once every record it holds is settled.
    foreach (
      var table in work.Tables.Where(t => t.HoldsState && t.Entry.Action == CleanAction.Drop)
    )
    {
      if (Unsettled(work, table.Holds) is { } unsettled)
      {
        table.Entry = table.Entry with
        {
          Failure = $"kept: the recorded metadata it holds still records {unsettled}",
        };
        continue;
      }
      await DropTablesAsync([table], cancellationToken).ConfigureAwait(false);
      if (table.Entry.Done)
        dropped.UnionWith(table.Holds);
    }
    await DropNamespacesAsync(work.Namespaces.Where(n => n.HoldsState), cancellationToken)
      .ConfigureAwait(false);
    await ForgetAsync(work, dropped, stateLock, cancellationToken).ConfigureAwait(false);
    return work.ToPlan();
  }

  // ── The plan ───────────────────────────────────────────────────────────

  /// <summary>A table clean considered, how to reach it, and what it does with it.</summary>
  private sealed class TableWork(
    StorageTable table,
    ISupportsProvisioning? store,
    string? objectId,
    IItem<RecordedMetadata>? document,
    IReadOnlyList<IItem<RecordedMetadata>> holds,
    TableCleanup entry
  )
  {
    public StorageTable Table { get; } = table;

    public ISupportsProvisioning? Store { get; } = store;

    /// <summary>The object ID a drop expects: the record's, or the one found for a migrated claim.</summary>
    public string? ObjectId { get; } = objectId;

    /// <summary>The document holding its record; <c>null</c> for a migrated claim, which has none.</summary>
    public IItem<RecordedMetadata>? Document { get; } = document;

    /// <summary>The recorded-metadata documents in scope this table holds.</summary>
    public IReadOnlyList<IItem<RecordedMetadata>> Holds { get; } = holds;

    public bool HoldsState => Holds.Count > 0;

    public TableCleanup Entry { get; set; } = entry;

    public bool Forgotten { get; set; }
  }

  /// <summary>A namespace clean considered, how to reach it, and what it does with it.</summary>
  private sealed class NamespaceWork(
    StorageNamespace ns,
    ISupportsProvisioning store,
    OwnershipRecord? record,
    IItem<RecordedMetadata>? document,
    bool holdsState,
    NamespaceCleanup entry
  )
  {
    public StorageNamespace Namespace { get; } = ns;

    public ISupportsProvisioning Store { get; } = store;

    public OwnershipRecord? Record { get; } = record;

    public IItem<RecordedMetadata>? Document { get; } = document;

    public bool HoldsState { get; } = holdsState;

    /// <summary>What it holds now, for a namespace Flowthru owns as it is; otherwise <c>null</c>.</summary>
    public IReadOnlyList<StorageObject>? Contents { get; set; }

    public NamespaceCleanup Entry { get; set; } = entry;

    public bool Forgotten { get; set; }
  }

  private sealed class Work(
    List<TableWork> tables,
    List<NamespaceWork> namespaces,
    RecordedMetadataRouting.Ownership ownership
  )
  {
    public List<TableWork> Tables { get; } = tables;

    public List<NamespaceWork> Namespaces { get; } = namespaces;

    public RecordedMetadataRouting.Ownership Ownership { get; } = ownership;

    public CleanPlan ToPlan() =>
      new(
        Tables.OrderBy(t => t.HoldsState).Select(t => t.Entry).ToList(),
        Namespaces.Select(n => n.Entry).ToList()
      );
  }

  private async Task<Work> BuildAsync(
    IReadOnlyCollection<string>? catalogs,
    CancellationToken cancellationToken
  )
  {
    var routing = Routing();
    var routes = Select(routing, catalogs);
    var ownership = await routing.LoadOwnershipAsync(cancellationToken).ConfigureAwait(false);
    ThrowOnRefusals(ownership.Refusals);
    var everyCatalog = catalogs is null || catalogs.Count == 0;

    // The stores clean can reach: each declared item's, and each in-scope
    // recorded-metadata document's.
    var itemStores = new Dictionary<string, ISupportsProvisioning>(StringComparer.Ordinal);
    foreach (var item in routes.SelectMany(r => r.Declared))
    {
      if (item is IProvisionedItem { Provisioning: { } store })
        itemStores.TryAdd(item.Label, store);
    }
    var documents = StateDocuments(routing, routes, catalogs).ToList();
    var stateStores = new Dictionary<string, ISupportsProvisioning>(StringComparer.Ordinal);
    foreach (var document in documents)
    {
      if (StateStoreProvisioning.ProvisioningOf(document) is { } store)
        stateStores.TryAdd(document.Label, store);
    }
    IReadOnlyList<IItem<RecordedMetadata>> HeldBy(
      Func<ISupportsProvisioning, string?> keyOf,
      string key
    ) =>
      documents
        .Where(d => StateStoreProvisioning.ProvisioningOf(d) is { } s && keyOf(s) == key)
        .ToList();
    ISupportsProvisioning? StoreOf(string catalog, string item) =>
      catalog == StateStoreProvisioning.StateCatalogLabel
        ? stateStores.GetValueOrDefault(item)
        : itemStores.GetValueOrDefault(item);

    // ── Tables Flowthru recorded ──
    var tables = new List<TableWork>();
    foreach (
      var (key, (record, holder)) in ownership
        .Tables.OrderBy(t => t.Value.Record.RecordedAt)
        .ThenBy(t => t.Key, StringComparer.Ordinal)
    )
    {
      var table = new StorageTable(key, record.Table, record.Schema, record.Name);
      var holds = HeldBy(s => s.Table?.Key, key);
      if (StoreOf(record.Catalog, record.Item) is not { } store)
      {
        var inScope =
          everyCatalog
          || catalogs!.Contains(record.Catalog)
          || (record.Catalog == StateStoreProvisioning.StateCatalogLabel && holds.Count > 0);
        if (inScope)
          tables.Add(
            new TableWork(
              table,
              null,
              record.ObjectId,
              holder,
              holds,
              new TableCleanup(
                table,
                record.Item,
                CleanAction.Keep,
                $"no item the catalogs declare is labelled {record.Item}, so clean can't reach "
                  + "it; it and its ownership record are kept"
              )
            )
          );
        continue;
      }
      var identified = await store
        .IdentifyTable(table)
        .Run(cancellationToken)
        .ConfigureAwait(false);
      TableCleanup entry;
      if (identified is EffResult<string?>.Failure failed)
        entry = new TableCleanup(
          table,
          record.Item,
          CleanAction.Refuse,
          $"looking it up failed: {failed.Error.Message.TrimEnd('.')}"
        );
      else
      {
        var id = ((EffResult<string?>.Success)identified).Value;
        entry = id switch
        {
          null => new TableCleanup(
            table,
            record.Item,
            CleanAction.Forget,
            $"it no longer exists; its ownership record ({Describe(record)}) is removed"
          ),
          _ when id == record.ObjectId => new TableCleanup(
            table,
            record.Item,
            CleanAction.Drop,
            Describe(record)
          ),
          _ => new TableCleanup(
            table,
            record.Item,
            CleanAction.Forget,
            $"its object ID is {id}, not the {record.ObjectId} Flowthru recorded: it was created "
              + "again, or changed, outside Flowthru, so it is kept and its ownership record "
              + "removed"
          ),
        };
      }
      tables.Add(new TableWork(table, store, record.ObjectId, holder, holds, entry));
    }

    // ── Namespaces, grouped by the items that live in them ──
    // In declaration order, then the recorded-metadata documents' namespaces.
    var groups =
      new List<(StorageNamespace Namespace, ISupportsProvisioning Store, List<string> Items)>();
    void Add(string label, ISupportsProvisioning store, StorageNamespace ns)
    {
      var group = groups.FirstOrDefault(g => g.Namespace.Key == ns.Key);
      if (group.Items is null)
        groups.Add((ns, store, [label]));
      else if (!group.Items.Contains(label))
        group.Items.Add(label);
    }
    foreach (var item in routes.SelectMany(r => r.Declared))
    {
      if (item is IProvisionedItem { Provisioning: { Namespace: { } ns } store })
        Add(item.Label, store, ns);
    }
    var holdingState = new HashSet<string>(StringComparer.Ordinal);
    foreach (var document in documents)
    {
      if (StateStoreProvisioning.ProvisioningOf(document) is { Namespace: { } ns } store)
      {
        Add(document.Label, store, ns);
        holdingState.Add(ns.Key);
      }
    }
    groups = groups.OrderBy(g => holdingState.Contains(g.Namespace.Key)).ToList();

    var namespaces = new List<NamespaceWork>();
    foreach (var (ns, store, items) in groups)
    {
      var found = ownership.Namespaces.TryGetValue(ns.Key, out var recorded);
      OwnershipRecord? record = found ? recorded.Record : null;
      var document = found ? recorded.Document : null;
      var holds = holdingState.Contains(ns.Key);
      NamespaceWork Make(CleanAction action, string reason) =>
        new(ns, store, record, document, holds, new NamespaceCleanup(ns, items, action, reason));

      var identified = await store.IdentifyNamespace().Run(cancellationToken).ConfigureAwait(false);
      if (identified is EffResult<string?>.Failure failed)
      {
        namespaces.Add(
          Make(CleanAction.Refuse, $"looking it up failed: {failed.Error.Message.TrimEnd('.')}")
        );
        continue;
      }
      var objectId = ((EffResult<string?>.Success)identified).Value;
      switch (record, objectId)
      {
        case (null, null):
          continue;
        case (null, _):
          namespaces.Add(
            Make(
              CleanAction.Keep,
              "Flowthru didn't create it, so it is never dropped. Run `flowthru clean adopt "
                + $"{items[0]}` to let flowthru clean drop it once it is empty"
            )
          );
          continue;
        case ({ } r, null):
          namespaces.Add(
            Make(
              CleanAction.Forget,
              $"it no longer exists; its ownership record ({Describe(r)}) is removed"
            )
          );
          continue;
        case ({ } r, var id) when id != r.ObjectId:
          namespaces.Add(
            Make(
              CleanAction.Refuse,
              $"its object ID is {id}, not the {r.ObjectId} Flowthru recorded: it was dropped and "
                + "created again outside Flowthru. Run `flowthru clean adopt "
                + $"{items[0]}` if Flowthru should own it now"
            )
          );
          continue;
      }

      // Flowthru owns it as it is. A namespace it created before it recorded
      // tables claims the tables its declared items write there.
      if (record is { TablesUnrecorded: true, Origin: OwnershipOrigin.Created })
      {
        foreach (var label in items)
        {
          var itemStore =
            itemStores.GetValueOrDefault(label) ?? stateStores.GetValueOrDefault(label);
          if (
            itemStore?.Table is not { } table
            || ownership.Tables.ContainsKey(table.Key)
            || tables.Any(t => t.Table.Key == table.Key)
          )
            continue;
          var claimed = await itemStore
            .IdentifyTable(table)
            .Run(cancellationToken)
            .ConfigureAwait(false);
          if (claimed is not EffResult<string?>.Success { Value: { } tableId })
            continue;
          tables.Add(
            new TableWork(
              table,
              itemStore,
              tableId,
              null,
              HeldBy(s => s.Table?.Key, table.Key),
              new TableCleanup(
                table,
                label,
                CleanAction.Drop,
                $"{label} writes it in {ns.Display}, which Flowthru created before it recorded "
                  + $"the tables it creates ({Describe(record)})"
              )
            )
          );
        }
      }
      var listed = await store.ListNamespace().Run(cancellationToken).ConfigureAwait(false);
      if (listed is EffResult<IReadOnlyList<StorageObject>>.Failure listFailed)
      {
        namespaces.Add(
          Make(
            CleanAction.Refuse,
            $"listing what it holds failed: {listFailed.Error.Message.TrimEnd('.')}"
          )
        );
        continue;
      }
      var owned = Make(CleanAction.Drop, Describe(record!));
      owned.Contents = ((EffResult<IReadOnlyList<StorageObject>>.Success)listed).Value;
      namespaces.Add(owned);
    }

    var work = new Work(tables, namespaces, ownership);
    Settle(work, routing, documents);
    return work;
  }

  /// <summary>
  /// Keep what can't go: a namespace that would still hold something once the
  /// tables clean drops are gone, and a table holding a recorded-metadata
  /// document that would still record something clean keeps, or that holds a
  /// document of another catalog. Each keep can force others, so this repeats
  /// until nothing changes.
  /// </summary>
  private static void Settle(
    Work work,
    RecordedMetadataRouting routing,
    IReadOnlyList<IItem<RecordedMetadata>> inScope
  )
  {
    bool changed;
    do
    {
      changed = false;
      var dropping = work
        .Tables.Where(t => t.Entry.Action == CleanAction.Drop)
        .Select(t => t.Table.Key)
        .ToHashSet(StringComparer.Ordinal);
      foreach (var ns in work.Namespaces.Where(n => n.Contents is not null))
      {
        if (ns.Entry.Action != CleanAction.Drop)
          continue;
        var left = ns.Contents!.Where(o => !dropping.Contains(o.Key)).ToList();
        if (left.Count == 0)
          continue;
        ns.Entry = ns.Entry with
        {
          Action = CleanAction.Keep,
          Reason =
            $"it still holds {Listed(left.Select(o => o.Display).ToList())}, which clean doesn't "
            + $"drop, so it is kept with its ownership record ({Describe(ns.Record!)})",
        };
        changed = true;
      }
      foreach (var table in work.Tables.Where(t => t.HoldsState))
      {
        if (table.Entry.Action != CleanAction.Drop)
          continue;
        var reason =
          Others(table)
          ?? (
            KeptRecords(work, table.Holds, table.Table.Key) is { } kept
              ? $"the recorded metadata it holds still records {kept}, which clean keeps"
              : null
          );
        if (reason is null)
          continue;
        table.Entry = table.Entry with { Action = CleanAction.Keep, Reason = reason };
        changed = true;
      }
    } while (changed);

    string? Others(TableWork table)
    {
      var others = routing
        .Items.Where(d =>
          !inScope.Contains(d)
          && StateStoreProvisioning.ProvisioningOf(d)?.Table?.Key == table.Table.Key
        )
        .Select(d => d.Label)
        .ToList();
      return others.Count == 0
        ? null
        : $"it also holds the recorded metadata {string.Join(", ", others)}, which isn't being "
          + "cleaned";
    }
  }

  /// <summary>
  /// The records <paramref name="holds"/> keep once clean is done (all but
  /// those it drops or forgets, and <paramref name="except"/>), named for a
  /// message; <c>null</c> when there are none.
  /// </summary>
  private static string? KeptRecords(
    Work work,
    IReadOnlyList<IItem<RecordedMetadata>> holds,
    string except
  )
  {
    bool Held(IItem<RecordedMetadata> document) => holds.Contains(document);
    bool Goes(CleanAction? action) => action is CleanAction.Drop or CleanAction.Forget;
    var kept = work
      .Ownership.Tables.Where(t =>
        t.Key != except
        && Held(t.Value.Document)
        && !Goes(work.Tables.FirstOrDefault(w => w.Table.Key == t.Key)?.Entry.Action)
      )
      .Select(t => t.Value.Record.Table)
      .Concat(
        work.Ownership.Namespaces.Where(n =>
            Held(n.Value.Document)
            && !Goes(work.Namespaces.FirstOrDefault(w => w.Namespace.Key == n.Key)?.Entry.Action)
          )
          .Select(n => n.Value.Record.Namespace)
      )
      .ToList();
    return kept.Count == 0 ? null : Listed(kept);
  }

  /// <summary>
  /// What <paramref name="holds"/> still record that applying didn't settle
  /// (a drop that failed, or a record that wasn't removed); <c>null</c> when
  /// nothing.
  /// </summary>
  private static string? Unsettled(Work work, IReadOnlyList<IItem<RecordedMetadata>> holds)
  {
    var unsettled = work
      .Tables.Where(t =>
        t.Document is { } d && holds.Contains(d) && t.Entry.Failure is not null && !t.HoldsState
      )
      .Select(t => t.Table.Display)
      .Concat(
        work.Namespaces.Where(n =>
            n.Document is { } d && holds.Contains(d) && n.Entry.Failure is not null && !n.HoldsState
          )
          .Select(n => n.Namespace.Display)
      )
      .ToList();
    return unsettled.Count == 0 ? null : Listed(unsettled);
  }

  // ── Applying ───────────────────────────────────────────────────────────

  /// <summary>
  /// Drop each table planned to go. One that fails is tried again after the
  /// others, since a foreign key between two owned tables lets only the
  /// referencing one go first; what still fails then is reported.
  /// </summary>
  private static async Task DropTablesAsync(
    IEnumerable<TableWork> tables,
    CancellationToken cancellationToken
  )
  {
    var pending = tables.Where(t => t.Entry.Action == CleanAction.Drop).ToList();
    var failures = new Dictionary<TableWork, string>();
    bool progressed;
    do
    {
      progressed = false;
      foreach (var table in pending.ToList())
      {
        var dropped = await table
          .Store!.DropTable(table.Table, table.ObjectId!)
          .Run(cancellationToken)
          .ConfigureAwait(false);
        if (dropped is EffResult<FlowUnit>.Failure failed)
        {
          failures[table] = failed.Error.Message.TrimEnd('.');
          continue;
        }
        table.Entry = table.Entry with { Done = true };
        pending.Remove(table);
        progressed = true;
      }
    } while (progressed && pending.Count > 0);
    foreach (var table in pending)
      table.Entry = table.Entry with { Failure = failures[table] };
  }

  private static async Task DropNamespacesAsync(
    IEnumerable<NamespaceWork> namespaces,
    CancellationToken cancellationToken
  )
  {
    foreach (var ns in namespaces.Where(n => n.Entry.Action == CleanAction.Drop))
    {
      var dropped = await ns
        .Store.DropNamespace(ns.Record!.ObjectId)
        .Run(cancellationToken)
        .ConfigureAwait(false);
      ns.Entry = dropped is EffResult<FlowUnit>.Failure failed
        ? ns.Entry with
        {
          Failure = failed.Error.Message.TrimEnd('.'),
        }
        : ns.Entry with
        {
          Done = true,
        };
    }
  }

  /// <summary>
  /// Remove the record of each table and namespace dropped, or found gone,
  /// that isn't removed yet, one save per document. A record in a document
  /// that went with a dropped table went with it.
  /// </summary>
  private static async Task ForgetAsync(
    Work work,
    IReadOnlySet<IItem<RecordedMetadata>> dropped,
    StateLockSession stateLock,
    CancellationToken cancellationToken
  )
  {
    static bool Settled(CleanAction action, bool done) =>
      action == CleanAction.Forget || (action == CleanAction.Drop && done);
    var tables = work
      .Tables.Where(t =>
        !t.Forgotten && t.Document is not null && Settled(t.Entry.Action, t.Entry.Done)
      )
      .ToList();
    var namespaces = work
      .Namespaces.Where(n =>
        !n.Forgotten && n.Document is not null && Settled(n.Entry.Action, n.Entry.Done)
      )
      .ToList();
    var now = stateLock.Clock.GetUtcNow();
    foreach (
      var document in tables
        .Select(t => t.Document!)
        .Concat(namespaces.Select(n => n.Document!))
        .Distinct()
    )
    {
      var ofTables = tables.Where(t => ReferenceEquals(t.Document, document)).ToList();
      var ofNamespaces = namespaces.Where(n => ReferenceEquals(n.Document, document)).ToList();
      var saved =
        dropped.Contains(document)
        || await RecordedMetadataStore
          .SaveOwnershipAsync(
            document,
            ofNamespaces.ToDictionary(
              n => n.Namespace.Key,
              _ => new OwnershipChange(null, now),
              StringComparer.Ordinal
            ),
            ofTables.ToDictionary(
              t => t.Table.Key,
              _ => new TableOwnershipChange(null, now),
              StringComparer.Ordinal
            ),
            StateWriteLock.Holding(stateLock),
            cancellationToken
          )
          .ConfigureAwait(false);
      const string failure = "removing its ownership record from the recorded metadata failed";
      foreach (var table in ofTables)
      {
        table.Forgotten = true;
        table.Entry = saved
          ? table.Entry with
          {
            Done = true,
          }
          : table.Entry with
          {
            Failure = failure,
          };
      }
      foreach (var ns in ofNamespaces)
      {
        ns.Forgotten = true;
        ns.Entry = saved ? ns.Entry with { Done = true } : ns.Entry with { Failure = failure };
      }
    }
  }

  // ── Helpers ────────────────────────────────────────────────────────────

  /// <summary>
  /// The recorded-metadata documents in scope: each selected catalog's, and
  /// the host's when every catalog is.
  /// </summary>
  private static IEnumerable<IItem<RecordedMetadata>> StateDocuments(
    RecordedMetadataRouting routing,
    IReadOnlyList<RecordedMetadataRouting.CatalogRoute> routes,
    IReadOnlyCollection<string>? catalogs
  ) =>
    (catalogs is null || catalogs.Count == 0 ? new[] { routing.Host } : [])
      .Concat(routes.Select(r => r.Item))
      .Distinct();

  private static string Listed(IReadOnlyList<string> names) =>
    names.Count <= MaxListed
      ? string.Join(", ", names)
      : $"{string.Join(", ", names.Take(MaxListed))} and {names.Count - MaxListed} more";

  private static string Describe(TableOwnershipRecord record) =>
    $"created for {record.Item} on {record.RecordedAt:yyyy-MM-dd HH:mm} UTC";

  /// <summary>
  /// Record that Flowthru owns the namespace each of <paramref name="itemLabels"/>
  /// lives in, as it is now, so <c>flowthru clean</c> may drop it once it is
  /// empty. Adopting a namespace never adopts the tables in it: only those
  /// Flowthru creates are dropped. Drops nothing.
  /// </summary>
  /// <param name="itemLabels">Labels of items the registered catalogs declare (staging items included).</param>
  /// <param name="stateLockWait">How long to wait for the state lock, which adopting holds alone.</param>
  /// <param name="cancellationToken">Cancels the adoption.</param>
  /// <exception cref="Validation.PreFlight.PreFlightFailedException">The state lock wasn't taken (FT3030, FT3031, FT3032).</exception>
  /// <exception cref="InvalidOperationException">A recorded-metadata document can't be used.</exception>
  public async Task<IReadOnlyList<Adoption>> AdoptAsync(
    IReadOnlyList<string> itemLabels,
    TimeSpan stateLockWait = default,
    CancellationToken cancellationToken = default
  )
  {
    ArgumentNullException.ThrowIfNull(itemLabels);
    await using var stateLock = await HoldAsync("adopt", stateLockWait, cancellationToken)
      .ConfigureAwait(false);
    var routing = Routing();
    var ownership = await routing.LoadOwnershipAsync(cancellationToken).ConfigureAwait(false);
    ThrowOnRefusals(ownership.Refusals);
    var records = ownership.Namespaces;
    var adoptions = new List<Adoption>();
    foreach (var label in itemLabels)
    {
      var route = routing.CatalogFor(label);
      var item = route?.Declared.FirstOrDefault(i => i.Label == label);
      if (route is null || item is null)
      {
        adoptions.Add(
          new Adoption(
            label,
            null,
            AdoptionOutcome.UnknownItem,
            "no registered catalog declares an item with this label"
          )
        );
        continue;
      }
      if (item is not IProvisionedItem { Provisioning: { Namespace: { } ns } store } provisioned)
      {
        adoptions.Add(
          new Adoption(
            label,
            null,
            AdoptionOutcome.NoNamespace,
            "its store has no namespace Flowthru can identify, so there is nothing to clean"
          )
        );
        continue;
      }
      var identified = await store.IdentifyNamespace().Run(cancellationToken).ConfigureAwait(false);
      if (identified is EffResult<string?>.Failure failed)
      {
        adoptions.Add(
          new Adoption(label, ns, AdoptionOutcome.Failed, failed.Error.Message.TrimEnd('.'))
        );
        continue;
      }
      var objectId = ((EffResult<string?>.Success)identified).Value;
      if (objectId is null)
      {
        adoptions.Add(
          new Adoption(
            label,
            ns,
            AdoptionOutcome.Missing,
            "it doesn't exist; a run creates it and records it"
          )
        );
        continue;
      }
      if (records.TryGetValue(ns.Key, out var existing) && existing.Record.ObjectId == objectId)
      {
        adoptions.Add(
          new Adoption(label, ns, AdoptionOutcome.AlreadyOwned, "Flowthru already owns it")
        );
        continue;
      }
      var now = DateTimeOffset.UtcNow;
      var record = new OwnershipRecord(
        ns.Display,
        objectId,
        route.Catalog,
        label,
        provisioned.StoreName,
        route.Environment,
        OwnershipOrigin.Adopted,
        now
      );
      var saved = await RecordedMetadataStore
        .SaveOwnershipAsync(
          routing.DocumentFor(label),
          new Dictionary<string, OwnershipChange>(StringComparer.Ordinal)
          {
            [ns.Key] = new(record, now),
          },
          StateWriteLock.Holding(stateLock),
          cancellationToken
        )
        .ConfigureAwait(false);
      adoptions.Add(
        saved
          ? new Adoption(
            label,
            ns,
            AdoptionOutcome.Adopted,
            "recorded: flowthru clean may now drop it once it holds only tables Flowthru created"
          )
          : new Adoption(label, ns, AdoptionOutcome.Failed, "writing the recorded metadata failed")
      );
    }
    return adoptions;
  }

  private static string Describe(OwnershipRecord record) =>
    $"{(record.Origin == OwnershipOrigin.Created ? "created" : "adopted")} for {record.Item} "
    + $"on {record.RecordedAt:yyyy-MM-dd HH:mm} UTC";

  private static void ThrowOnRefusals(IReadOnlyList<Validation.PreFlight.PreFlightError> refusals)
  {
    if (refusals.Count > 0)
      throw new InvalidOperationException(
        "The ownership records can't be read, so nothing was cleaned: "
          + string.Join(" ", refusals.Select(r => r.Message))
      );
  }

  private Task<StateLockSession> HoldAsync(
    string operation,
    TimeSpan wait,
    CancellationToken cancellationToken
  ) =>
    (_services.GetService(typeof(StateLocking)) as StateLocking ?? new StateLocking()).HoldAsync(
      Routing().Items,
      StateLockMode.Exclusive,
      operation,
      wait,
      cancellationToken
    );

  private RecordedMetadataRouting Routing() =>
    RecordedMetadataRouting.Build(_services, _registry.CatalogTypes, declareAll: true)
    ?? throw new InvalidOperationException(
      "No recorded-metadata item is registered. Call services.AddFlowthru(…) first."
    );

  private static IReadOnlyList<RecordedMetadataRouting.CatalogRoute> Select(
    RecordedMetadataRouting routing,
    IReadOnlyCollection<string>? catalogs
  )
  {
    if (catalogs is null || catalogs.Count == 0)
      return routing.Catalogs;
    var unknown = catalogs.Where(l => routing.Catalogs.All(c => c.Catalog != l)).ToList();
    if (unknown.Count > 0)
      throw new ArgumentException(
        $"No registered catalog is labelled {string.Join(", ", unknown.Select(u => $"'{u}'"))}. "
          + $"The catalogs are: {string.Join(", ", routing.Catalogs.Select(c => c.Catalog))}.",
        nameof(catalogs)
      );
    return routing.Catalogs.Where(c => catalogs.Contains(c.Catalog)).ToList();
  }
}

/// <summary>What <c>flowthru clean</c> does with a table or a namespace.</summary>
public enum CleanAction
{
  /// <summary>
  /// Flowthru owns it and its object ID still matches (a namespace: and it is
  /// empty once the tables clean drops are gone): it is dropped.
  /// </summary>
  Drop,

  /// <summary>
  /// Its record is removed and nothing is dropped: it no longer exists, or a
  /// table's object ID changed outside Flowthru, so it isn't Flowthru's.
  /// </summary>
  Forget,

  /// <summary>
  /// It is never dropped: Flowthru doesn't own it, or a namespace it owns
  /// still holds something clean doesn't drop. Any record is kept.
  /// </summary>
  Keep,

  /// <summary>
  /// Flowthru's record doesn't match a namespace (its object ID changed), or
  /// it can't be looked up: it isn't dropped.
  /// </summary>
  Refuse,
}

/// <summary>A table <c>flowthru clean</c> considered, and what it does with it.</summary>
/// <param name="Table">The table.</param>
/// <param name="Item">The label of the item it was created for.</param>
/// <param name="Action">What clean does with it.</param>
/// <param name="Reason">Why, as a phrase.</param>
public sealed record TableCleanup(
  StorageTable Table,
  string Item,
  CleanAction Action,
  string Reason
)
{
  /// <summary><c>true</c> once <c>--apply</c> dropped it, or removed its record.</summary>
  public bool Done { get; init; }

  /// <summary>Why applying failed; <c>null</c> when it didn't.</summary>
  public string? Failure { get; init; }
}

/// <summary>A namespace <c>flowthru clean</c> considered, and what it does with it.</summary>
/// <param name="Namespace">The namespace.</param>
/// <param name="Items">The labels of the declared items that live in it.</param>
/// <param name="Action">What clean does with it.</param>
/// <param name="Reason">Why, as a phrase.</param>
public sealed record NamespaceCleanup(
  StorageNamespace Namespace,
  IReadOnlyList<string> Items,
  CleanAction Action,
  string Reason
)
{
  /// <summary><c>true</c> once <c>--apply</c> dropped it, or removed its record.</summary>
  public bool Done { get; init; }

  /// <summary>Why applying failed; <c>null</c> when it didn't.</summary>
  public string? Failure { get; init; }
}

/// <summary>
/// What <c>flowthru clean</c> would do, or did with <c>--apply</c>: each
/// table Flowthru recorded, and each namespace the catalogs' items live in.
/// Applying drops the tables first, then the namespaces, and what holds
/// Flowthru's own state last.
/// </summary>
/// <param name="Tables">Each table, those holding recorded metadata last.</param>
/// <param name="Namespaces">Each namespace, in the order its first item is declared.</param>
public sealed record CleanPlan(
  IReadOnlyList<TableCleanup> Tables,
  IReadOnlyList<NamespaceCleanup> Namespaces
)
{
  /// <summary><c>true</c> when a table or namespace is refused, or applying one failed.</summary>
  public bool HasProblems =>
    Tables.Any(t => t.Action == CleanAction.Refuse || t.Failure is not null)
    || Namespaces.Any(n => n.Action == CleanAction.Refuse || n.Failure is not null);

  /// <summary><c>true</c> when the plan drops something or removes a record.</summary>
  public bool ChangesAnything =>
    Tables.Any(t => t.Action is CleanAction.Drop or CleanAction.Forget)
    || Namespaces.Any(n => n.Action is CleanAction.Drop or CleanAction.Forget);
}

/// <summary>How <c>flowthru clean adopt</c> went for one item.</summary>
public enum AdoptionOutcome
{
  /// <summary>Its namespace is now recorded as Flowthru's.</summary>
  Adopted,

  /// <summary>Flowthru already owned its namespace, as it is now.</summary>
  AlreadyOwned,

  /// <summary>Its namespace doesn't exist, so there is nothing to adopt.</summary>
  Missing,

  /// <summary>Its store has no namespace Flowthru can identify.</summary>
  NoNamespace,

  /// <summary>No registered catalog declares an item with that label.</summary>
  UnknownItem,

  /// <summary>Looking the namespace up, or recording it, failed.</summary>
  Failed,
}

/// <summary>One item <c>flowthru clean adopt</c> was given, and how it went.</summary>
/// <param name="Item">The item's label.</param>
/// <param name="Namespace">The namespace it lives in; <c>null</c> when there is none.</param>
/// <param name="Outcome">How it went.</param>
/// <param name="Detail">Why, as a phrase.</param>
public sealed record Adoption(
  string Item,
  StorageNamespace? Namespace,
  AdoptionOutcome Outcome,
  string Detail
)
{
  /// <summary><c>true</c> unless the item is unknown or adopting it failed.</summary>
  public bool Succeeded => Outcome is not (AdoptionOutcome.UnknownItem or AdoptionOutcome.Failed);
}
