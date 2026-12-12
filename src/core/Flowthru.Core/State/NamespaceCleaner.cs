using Flowthru.Data.Catalog;
using Flowthru.Data.Storage;
using Flowthru.Hosting;

namespace Flowthru.State;

/// <summary>
/// The engine behind <c>flowthru clean</c>: plans, and with <c>--apply</c>
/// makes, the drop of every namespace the catalogs' items live in that
/// Flowthru owns, and adopts a namespace that already exists
/// (<c>flowthru clean adopt</c>).
/// </summary>
/// <remarks>
/// <para>
/// <strong>Only what Flowthru owns.</strong> A namespace is dropped only when
/// the recorded metadata holds an ownership record for it and the provider
/// still reports the object ID the record holds. A namespace with no record,
/// or whose object ID changed (dropped and created again outside Flowthru),
/// is never dropped. Normal runs, dry runs included, never drop anything.
/// </para>
/// <para>
/// <strong>Scoped to the catalogs.</strong> Only the namespaces of items the
/// registered catalogs declare (with their staging items) are considered, in
/// each catalog's selected environment.
/// </para>
/// </remarks>
public sealed class NamespaceCleaner
{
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
  ) => (await BuildAsync(catalogs, cancellationToken).ConfigureAwait(false)).Plan;

  /// <summary>
  /// Drop every namespace the plan drops, and remove the records of those
  /// already gone. Returns the plan with each entry's outcome.
  /// </summary>
  /// <param name="catalogs">The labels of the catalogs to clean; <c>null</c> or empty for every one.</param>
  /// <param name="stateLockWait">
  /// How long to wait for the state lock of the recorded metadata while a run
  /// or another operation holds it. Cleaning holds every document's lock
  /// alone, so no run provisions into a namespace while it is dropped.
  /// </param>
  /// <param name="cancellationToken">Cancels the clean-up; namespaces already dropped stay dropped.</param>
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
    var (plan, targets) = await BuildAsync(catalogs, cancellationToken).ConfigureAwait(false);
    var applied = new List<NamespaceCleanup>();
    foreach (var entry in plan.Namespaces)
    {
      if (entry.Action is not (CleanAction.Drop or CleanAction.Forget))
      {
        applied.Add(entry);
        continue;
      }
      var target = targets[entry.Namespace.Key];
      if (entry.Action == CleanAction.Drop)
      {
        var dropped = await target
          .Store.DropNamespace(target.Record!.ObjectId)
          .Run(cancellationToken)
          .ConfigureAwait(false);
        if (dropped is EffResult<FlowUnit>.Failure failed)
        {
          applied.Add(entry with { Failure = failed.Error.Message });
          continue;
        }
      }
      // A record kept in a document this drop removed went with it.
      if (
        entry.Action == CleanAction.Drop
        && target.HoldsState
        && target.Document is { } holder
        && StateStoreProvisioning.ProvisioningOf(holder)?.Namespace?.Key == entry.Namespace.Key
      )
      {
        applied.Add(entry with { Done = true });
        continue;
      }
      var forgotten = await RecordedMetadataStore
        .SaveOwnershipAsync(
          target.Document!,
          new Dictionary<string, OwnershipChange>(StringComparer.Ordinal)
          {
            [entry.Namespace.Key] = new(null, DateTimeOffset.UtcNow),
          },
          StateWriteLock.Holding(stateLock),
          cancellationToken
        )
        .ConfigureAwait(false);
      applied.Add(
        forgotten
          ? entry with
          {
            Done = true,
          }
          : entry with
          {
            Done = entry.Action == CleanAction.Drop,
            Failure = "removing its ownership record from the recorded metadata failed",
          }
      );
    }
    return plan with { Namespaces = applied };
  }

  /// <summary>
  /// Record that Flowthru owns the namespace each of <paramref name="itemLabels"/>
  /// lives in, as it is now, so <c>flowthru clean</c> may drop it. Drops
  /// nothing.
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
    var (records, refusals) = await routing
      .LoadOwnershipAsync(cancellationToken)
      .ConfigureAwait(false);
    ThrowOnRefusals(refusals);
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
            "recorded: flowthru clean may now drop it"
          )
          : new Adoption(label, ns, AdoptionOutcome.Failed, "writing the recorded metadata failed")
      );
    }
    return adoptions;
  }

  private sealed record Target(
    ISupportsProvisioning Store,
    OwnershipRecord? Record,
    IItem<RecordedMetadata>? Document,
    bool HoldsState
  );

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

  private async Task<(CleanPlan Plan, IReadOnlyDictionary<string, Target> Targets)> BuildAsync(
    IReadOnlyCollection<string>? catalogs,
    CancellationToken cancellationToken
  )
  {
    var routing = Routing();
    var routes = Select(routing, catalogs);
    var (records, refusals) = await routing
      .LoadOwnershipAsync(cancellationToken)
      .ConfigureAwait(false);
    ThrowOnRefusals(refusals);

    // Group the items by the namespace they live in, in declaration order,
    // then the recorded-metadata documents in scope by theirs. A namespace
    // that holds a document is dropped last, since the records of the others
    // are written to their documents first.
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
    foreach (var document in StateDocuments(routing, routes, catalogs))
    {
      if (StateStoreProvisioning.ProvisioningOf(document) is { Namespace: { } ns } store)
      {
        Add(document.Label, store, ns);
        holdingState.Add(ns.Key);
      }
    }
    groups = groups.OrderBy(g => holdingState.Contains(g.Namespace.Key)).ToList();

    var entries = new List<NamespaceCleanup>();
    var targets = new Dictionary<string, Target>(StringComparer.Ordinal);
    foreach (var (ns, store, items) in groups)
    {
      var identified = await store.IdentifyNamespace().Run(cancellationToken).ConfigureAwait(false);
      var found = records.TryGetValue(ns.Key, out var recorded);
      OwnershipRecord? record = found ? recorded.Record : null;
      targets[ns.Key] = new Target(
        store,
        record,
        found ? recorded.Document : null,
        holdingState.Contains(ns.Key)
      );
      if (identified is EffResult<string?>.Failure failed)
      {
        entries.Add(
          new NamespaceCleanup(
            ns,
            items,
            CleanAction.Refuse,
            $"looking it up failed: {failed.Error.Message.TrimEnd('.')}"
          )
        );
        continue;
      }
      var objectId = ((EffResult<string?>.Success)identified).Value;
      NamespaceCleanup? entry = (record, objectId) switch
      {
        (null, null) => null,
        (null, _) => new NamespaceCleanup(
          ns,
          items,
          CleanAction.Keep,
          "Flowthru didn't create it, so it is never dropped. Run `flowthru clean adopt "
            + $"{items[0]}` to let flowthru clean drop it"
        ),
        ({ } r, null) => new NamespaceCleanup(
          ns,
          items,
          CleanAction.Forget,
          $"it no longer exists; its ownership record ({Describe(r)}) is removed"
        ),
        ({ } r, var id) when id == r.ObjectId => new NamespaceCleanup(
          ns,
          items,
          CleanAction.Drop,
          Describe(r)
        ),
        ({ } r, var id) => new NamespaceCleanup(
          ns,
          items,
          CleanAction.Refuse,
          $"its object ID is {id}, not the {r.ObjectId} Flowthru recorded: it was dropped and "
            + "created again outside Flowthru. Run `flowthru clean adopt "
            + $"{items[0]}` if Flowthru should own it now"
        ),
      };
      if (entry is not null)
        entries.Add(entry);
    }
    return (new CleanPlan(entries), targets);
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

/// <summary>What <c>flowthru clean</c> does with a namespace.</summary>
public enum CleanAction
{
  /// <summary>Flowthru owns it and its object ID still matches: it is dropped.</summary>
  Drop,

  /// <summary>Flowthru owns it but it no longer exists: its record is removed.</summary>
  Forget,

  /// <summary>Flowthru doesn't own it: it is never dropped.</summary>
  Keep,

  /// <summary>
  /// Flowthru's record doesn't match it (its object ID changed), or it can't
  /// be looked up: it isn't dropped.
  /// </summary>
  Refuse,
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
/// What <c>flowthru clean</c> would do, or did with <c>--apply</c>, with each
/// namespace the catalogs' items live in.
/// </summary>
/// <param name="Namespaces">Each namespace, in the order its first item is declared.</param>
public sealed record CleanPlan(IReadOnlyList<NamespaceCleanup> Namespaces)
{
  /// <summary><c>true</c> when a namespace is refused or applying one failed.</summary>
  public bool HasProblems =>
    Namespaces.Any(n => n.Action == CleanAction.Refuse || n.Failure is not null);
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
