using Flowthru.Caching;
using Flowthru.Data.Catalog;
using Flowthru.Flow;
using Flowthru.State;
using Flowthru.Validation.PreFlight;
using Microsoft.Extensions.Logging;

namespace Flowthru.Hosting;

/// <summary>
/// How an operation opens its <see cref="RunState"/>: whether it reads
/// recorded state at all, how it holds the state lock, and what it does when
/// the lock or a state document is refused.
/// </summary>
/// <param name="Operation">The operation's name in the lock record (<c>run</c>, <c>check</c>).</param>
/// <param name="Mode">How the operation holds the state lock.</param>
/// <param name="Wait">How long to wait for a lock another operation holds.</param>
/// <param name="Hermetic">
/// Read no recorded state at all: a dry run that needs no live environment.
/// </param>
/// <param name="Locks">Take the state lock; a dry run doesn't, since it writes nothing.</param>
/// <param name="ForceChecks">Re-run every check rather than reuse a cached pass (<c>--no-cache</c>, <c>--force</c>).</param>
/// <param name="GoesAheadRefused">
/// Go ahead when the lock or a state document is refused, saving the marks
/// without the lock: a run with validation off. The refusals still come back,
/// for the caller to warn about.
/// </param>
internal sealed record RunStateOptions(
  string Operation,
  StateLockMode Mode,
  TimeSpan Wait,
  bool Hermetic,
  bool Locks,
  bool ForceChecks,
  bool GoesAheadRefused
);

/// <summary>
/// An operation's <see cref="RunState"/>, opened: the state lock it holds
/// (released on dispose), and where its recorded state is saved.
/// </summary>
internal sealed class OpenedRunState : IAsyncDisposable
{
  internal OpenedRunState(
    RunState run,
    StateLockSession? stateLock,
    IItem<CacheManifest>? manifestItem,
    RecordedMetadataRouting? metadata,
    bool metadataUsable,
    IReadOnlyList<PreFlightError> refusals
  )
  {
    Run = run;
    StateLock = stateLock;
    ManifestItem = manifestItem;
    Metadata = metadata;
    MetadataUsable = metadataUsable;
    Refusals = refusals;
  }

  /// <summary>The run state every step, load and save of the operation works against.</summary>
  public RunState Run { get; }

  /// <summary>The state lock the operation holds; <c>null</c> when it holds none.</summary>
  public StateLockSession? StateLock { get; }

  /// <summary>The cache manifest; <c>null</c> when the operation reads none.</summary>
  public IItem<CacheManifest>? ManifestItem { get; }

  /// <summary>Where the marks are recorded; <c>null</c> when the operation reads none.</summary>
  public RecordedMetadataRouting? Metadata { get; }

  /// <summary>
  /// <c>true</c> when the recorded metadata may be written: nothing about it
  /// was refused, or the operation goes ahead refused and the documents
  /// themselves could be read.
  /// </summary>
  public bool MetadataUsable { get; }

  /// <summary>Where the marks are saved; <c>null</c> when they aren't.</summary>
  public RecordedMetadataRouting? SavesMetadataTo => MetadataUsable ? Metadata : null;

  /// <summary>
  /// Recorded state that was refused: a store that can't hold it, a document
  /// this Flowthru can't use, a lock another operation holds.
  /// </summary>
  public IReadOnlyList<PreFlightError> Refusals { get; }

  public ValueTask DisposeAsync() => StateLock?.DisposeAsync() ?? ValueTask.CompletedTask;
}

/// <summary>
/// Opens the <see cref="RunState"/> a run and <c>flowthru check</c> share:
/// one prologue for both, so neither can forget a step of it.
/// </summary>
/// <remarks>
/// <para>
/// In order: the cache manifest is loaded (a store that can't hold it, or a
/// document a newer Flowthru wrote or that can't be read, is refused); the
/// recorded metadata's stores are checked; the state lock is taken over the
/// recorded metadata and the manifest's lock record; then the invalid marks
/// are loaded from the recorded metadata alone.
/// </para>
/// <para>
/// The marks don't depend on the manifest: a manifest that is lost or refused
/// costs only the cached check passes, and the run still refuses every marked
/// item and records the marks it finds.
/// </para>
/// </remarks>
internal static class RunStateOpening
{
  public static async Task<OpenedRunState> OpenAsync(
    BuiltFlow flow,
    RunStateOptions options,
    IItem<CacheManifest>? manifestItem,
    Func<RecordedMetadataRouting?> metadata,
    StateLocking locking,
    ILogger logger,
    CancellationToken cancellationToken
  )
  {
    var clock = locking.Clock;
    var written = flow.Steps.SelectMany(s => s.Outputs.Select(o => o.Label));
    if (options.Hermetic)
      return new OpenedRunState(
        new RunState(written, null, null, StateWriteLock.Unlocked, clock, logger),
        null,
        null,
        null,
        metadataUsable: false,
        []
      );

    var refusals = new List<PreFlightError>();
    // A store that says it can't hold Flowthru's state here (a database model
    // without the state table) is refused before it is read.
    var manifestStoreRefusals = manifestItem is null ? [] : StateStores.ChecksOf(manifestItem);
    refusals.AddRange(manifestStoreRefusals);
    var manifestLoad =
      manifestItem is null || manifestStoreRefusals.Count > 0
        ? null
        : await CacheManifestStore.LoadAsync(manifestItem, cancellationToken).ConfigureAwait(false);
    if (manifestLoad is not null && CacheManifestStore.RefusalOf(manifestLoad) is { } refusal)
      refusals.Add(refusal);

    var routing = metadata();
    var metadataUsable = true;
    StateLockSession? stateLock = null;
    // Recorded metadata that isn't persistent, or whose store can't hold it
    // here or lock it, is refused from its binding before anything is read.
    var storeRefusals = routing is null
      ? []
      : await StateStores.RefusalsAsync(routing.Items, cancellationToken).ConfigureAwait(false);
    if (storeRefusals.Count > 0)
    {
      refusals.AddRange(storeRefusals);
      metadataUsable = options.GoesAheadRefused;
    }
    else if (routing is not null && options.Locks)
    {
      switch (
        await locking
          .AcquireAsync(
            routing.Items,
            options.Mode,
            options.Operation,
            options.Wait,
            cancellationToken,
            // The cache manifest's lock record, held alongside so concurrent
            // saves of the manifest take turns; none when the manifest is in
            // memory or its store can't hold one.
            StateLocking.LockOf(manifestItem)
              is { } store
              ? [store]
              : []
          )
          .ConfigureAwait(false)
      )
      {
        case StateLockAcquisition.Acquired acquired:
          stateLock = acquired.Session;
          break;
        case StateLockAcquisition.Refused refused:
          refusals.AddRange(refused.Errors);
          metadataUsable = options.GoesAheadRefused;
          break;
      }
    }

    try
    {
      IReadOnlyDictionary<string, InvalidItemMark>? marks = null;
      if (routing is not null && (storeRefusals.Count == 0 || metadataUsable))
      {
        var loaded = await routing.LoadAsync(cancellationToken).ConfigureAwait(false);
        marks = loaded.Marks;
        refusals.AddRange(loaded.Refusals);
        metadataUsable = metadataUsable && loaded.Refusals.Count == 0;
      }
      var checks =
        manifestLoad is not null && manifestLoad.TryGetManifest(out var manifest)
          ? new CheckCache(manifest, clock, options.ForceChecks)
          : null;
      // Saved without the lock only where the operation goes ahead refused:
      // asked for, and warned about by the caller.
      var writeLock = stateLock is not null
        ? StateWriteLock.Holding(stateLock)
        : StateWriteLock.Unlocked;
      var run = new RunState(
        written,
        checks,
        new MarkLedger(marks, clock),
        writeLock,
        clock,
        logger
      );
      return new OpenedRunState(run, stateLock, manifestItem, routing, metadataUsable, refusals);
    }
    catch
    {
      if (stateLock is not null)
        await stateLock.DisposeAsync().ConfigureAwait(false);
      throw;
    }
  }

  /// <summary>
  /// Save what the operation recorded: its check outcomes to the cache
  /// manifest, and its mark changes to the recorded metadata, each on its own,
  /// so a manifest that is lost or refused doesn't lose the marks. Not under
  /// the operation's token: an operation cancelled by Ctrl-C still records the
  /// marks it found, under a bounded deadline.
  /// </summary>
  /// <param name="opened">The operation's run state.</param>
  /// <param name="saveCache">Save the check outcomes; a dry run saves nothing.</param>
  /// <param name="logger">Where a save that failed is reported.</param>
  public static async Task SaveAsync(OpenedRunState opened, bool saveCache, ILogger logger)
  {
    var run = opened.Run;
    using var deadline = run.CleanupDeadline();
    if (saveCache && run.Checks is { } cache && opened.ManifestItem is { } manifestItem)
      WarnCacheNotSaved(
        logger,
        await cache.SaveAsync(manifestItem, run.WriteLock, deadline.Token).ConfigureAwait(false)
      );
    if (run.Marks is { } marks && opened.SavesMetadataTo is { } routing)
    {
      var unsaved = await routing
        .SaveAsync(marks.InvalidityChanges(), run.WriteLock, deadline.Token)
        .ConfigureAwait(false);
      if (unsaved.Count > 0)
        logger.LogWarning(
          "Couldn't save recorded metadata, so invalid-mark changes for {Items} were lost. A later run may read an item a check failed.",
          string.Join(", ", unsaved)
        );
    }
  }

  // A missed cache write isn't fatal (the next run redoes the work), but it
  // isn't silent either.
  internal static void WarnCacheNotSaved(ILogger logger, Validation.Runtime.RuntimeError? error)
  {
    if (error is not null)
      logger.LogWarning(
        "Couldn't save the cache manifest, so the next run redoes what this one recorded: {Error}",
        error.Message
      );
  }
}
