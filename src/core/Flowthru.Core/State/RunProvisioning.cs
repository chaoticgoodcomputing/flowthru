using Flowthru.Data.Catalog;
using Flowthru.Data.Storage;
using Flowthru.Flow;
using Flowthru.Validation.PreFlight;
using Microsoft.Extensions.Logging;

namespace Flowthru.State;

/// <summary>
/// Provisioning before a run's first write: every item the run writes whose
/// store can provision (<see cref="ISupportsProvisioning"/>) creates what it
/// is missing, and each namespace and table a store created gets an
/// ownership record in the recorded metadata, so <c>flowthru clean</c> may
/// drop it later.
/// Provisioning only adds; a dry run never provisions.
/// </summary>
internal static class RunProvisioning
{
  /// <summary>
  /// Provision every item <paramref name="flow"/> writes. Returns the
  /// failures as pre-flight errors (FT3024); the items before a failure stay
  /// provisioned.
  /// </summary>
  /// <param name="flow">The flow the run executes.</param>
  /// <param name="routing">
  /// Where ownership records go; <c>null</c> when the run's recorded metadata
  /// can't be written, in which case what was created is logged as
  /// unrecorded.
  /// </param>
  /// <param name="writeLock">The state lock the ownership records are saved under.</param>
  /// <param name="logger">The run's logger.</param>
  /// <param name="cancellationToken">Cancels provisioning.</param>
  public static async Task<IReadOnlyList<PreFlightError>> RunAsync(
    BuiltFlow flow,
    RecordedMetadataRouting? routing,
    StateWriteLock writeLock,
    ILogger logger,
    CancellationToken cancellationToken
  )
  {
    var failures = new List<PreFlightError>();
    var changes = new Dictionary<IItem<RecordedMetadata>, Changes>();
    foreach (var (item, provisioned) in ItemsWritten(flow))
    {
      if (provisioned.Provisioning is not { } store)
        continue;
      var outcome = await store.Provision().Run(cancellationToken).ConfigureAwait(false);
      if (outcome is EffResult<ProvisionResult>.Failure failed)
      {
        failures.Add(new PreFlightError.ProvisioningFailed(item.Label, failed.Error.Message));
        continue;
      }
      var result = ((EffResult<ProvisionResult>.Success)outcome).Value;
      var createdNamespace =
        result.CreatedNamespaceObjectId is { } id && store.Namespace is { } ns
          ? (ns, id)
          : ((StorageNamespace, string)?)null;
      if (createdNamespace is null && result.CreatedTables.Count == 0)
        continue;
      var created = string.Join(
        ", ",
        (createdNamespace is { } n ? [n.Item1.Display] : Array.Empty<string>()).Concat(
          result.CreatedTables.Select(t => t.Table.Display)
        )
      );

      if (routing is null)
      {
        logger.LogWarning(
          "  ⊕ Created {Created} for {Item}, but couldn't record that Flowthru owns it: the "
            + "recorded metadata can't be written, so `flowthru clean` won't drop it.",
          created,
          item.Label
        );
        continue;
      }
      logger.LogInformation("  ⊕ Created {Created} for {Item}", created, item.Label);
      var route = routing.CatalogFor(item.Label);
      var now = DateTimeOffset.UtcNow;
      var document = routing.DocumentFor(item.Label);
      if (!changes.TryGetValue(document, out var forDocument))
      {
        forDocument = new Changes();
        changes[document] = forDocument;
      }
      if (createdNamespace is { } made)
        forDocument.Namespaces[made.Item1.Key] = new OwnershipChange(
          new OwnershipRecord(
            made.Item1.Display,
            made.Item2,
            route?.Catalog ?? "(host)",
            item.Label,
            provisioned.StoreName,
            route?.Environment,
            OwnershipOrigin.Created,
            now
          ),
          now
        );
      foreach (var table in result.CreatedTables)
        forDocument.Tables[table.Table.Key] = new TableOwnershipChange(
          TableRecord(
            table,
            route?.Catalog ?? "(host)",
            item.Label,
            provisioned.StoreName,
            route?.Environment,
            now
          ),
          now
        );
    }

    foreach (var (document, forDocument) in changes)
    {
      var saved = await RecordedMetadataStore
        .SaveOwnershipAsync(
          document,
          forDocument.Namespaces,
          forDocument.Tables,
          writeLock,
          cancellationToken
        )
        .ConfigureAwait(false);
      if (!saved)
      {
        foreach (
          var name in forDocument
            .Namespaces.Values.Select(c => c.Record!.Namespace)
            .Concat(forDocument.Tables.Values.Select(c => c.Record!.Table))
        )
          logger.LogWarning(
            "  ⚠ Couldn't record that Flowthru owns {Created}: writing the recorded metadata "
              + "failed, so `flowthru clean` won't drop it.",
            name
          );
      }
    }
    return failures;
  }

  /// <summary>The ownership record of a table provisioning created.</summary>
  internal static TableOwnershipRecord TableRecord(
    ProvisionedTable table,
    string catalog,
    string item,
    string store,
    string? environment,
    DateTimeOffset at
  ) =>
    new(
      table.Table.Display,
      table.Table.Schema,
      table.Table.Name,
      table.ObjectId,
      catalog,
      item,
      store,
      environment,
      at
    );

  private sealed class Changes
  {
    public Dictionary<string, OwnershipChange> Namespaces { get; } = new(StringComparer.Ordinal);

    public Dictionary<string, TableOwnershipChange> Tables { get; } = new(StringComparer.Ordinal);
  }

  /// <summary>
  /// The declared items <paramref name="flow"/>'s steps write (a view stands
  /// for its item), each once, in step order.
  /// </summary>
  internal static IEnumerable<(IItem Item, IProvisionedItem Provisioned)> ItemsWritten(
    BuiltFlow flow
  )
  {
    var seen = new HashSet<string>(StringComparer.Ordinal);
    foreach (var output in flow.Steps.SelectMany(s => s.Outputs))
    {
      var declared = output as IProvisionedItem ?? output.Checking.Declared as IProvisionedItem;
      if (declared is not IItem item || !seen.Add(item.Label))
        continue;
      yield return (item, declared);
    }
  }
}
