using Flowthru.Data.Catalog;
using Flowthru.Data.Storage;
using Flowthru.Flow;
using Flowthru.Validation.PreFlight;
using Microsoft.Extensions.Logging;

namespace Flowthru.State;

/// <summary>
/// Provisioning before a run's first write: every item the run writes whose
/// store can provision (<see cref="ISupportsProvisioning"/>) creates what it
/// is missing, and each namespace a store created gets an ownership record in
/// the recorded metadata, so <c>flowthru clean</c> may drop it later.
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
  /// can't be written, in which case a created namespace is logged with how
  /// to adopt it.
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
    var changes = new Dictionary<IItem<RecordedMetadata>, Dictionary<string, OwnershipChange>>();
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
      var created = ((EffResult<ProvisionResult>.Success)outcome).Value.CreatedNamespaceObjectId;
      if (created is null || store.Namespace is not { } ns)
        continue;

      if (routing is null)
      {
        logger.LogWarning(
          "  ⊕ Created {Namespace} for {Item}, but couldn't record that Flowthru owns it: the "
            + "recorded metadata can't be written. Run `flowthru clean adopt {Item}` once it "
            + "can, so `flowthru clean` may drop it.",
          ns.Display,
          item.Label,
          item.Label
        );
        continue;
      }
      logger.LogInformation("  ⊕ Created {Namespace} for {Item}", ns.Display, item.Label);
      var route = routing.CatalogFor(item.Label);
      var now = DateTimeOffset.UtcNow;
      var record = new OwnershipRecord(
        ns.Display,
        created,
        route?.Catalog ?? "(host)",
        item.Label,
        provisioned.StoreName,
        route?.Environment,
        OwnershipOrigin.Created,
        now
      );
      var document = routing.DocumentFor(item.Label);
      if (!changes.TryGetValue(document, out var forDocument))
      {
        forDocument = new Dictionary<string, OwnershipChange>(StringComparer.Ordinal);
        changes[document] = forDocument;
      }
      forDocument[ns.Key] = new OwnershipChange(record, now);
    }

    foreach (var (document, forDocument) in changes)
    {
      var saved = await RecordedMetadataStore
        .SaveOwnershipAsync(document, forDocument, writeLock, cancellationToken)
        .ConfigureAwait(false);
      if (!saved)
      {
        foreach (var change in forDocument.Values)
          logger.LogWarning(
            "  ⚠ Couldn't record that Flowthru owns {Namespace}: writing the recorded metadata "
              + "failed. Run `flowthru clean adopt {Item}` so `flowthru clean` may drop it.",
            change.Record!.Namespace,
            change.Record.Item
          );
      }
    }
    return failures;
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
