using System.Text.Json.Nodes;
using Flowthru.Caching;
using Flowthru.Data.Catalog;
using Flowthru.Data.Storage;
using Flowthru.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace Flowthru.State;

/// <summary>
/// The engine behind <c>flowthru migrate</c>: plans and applies the upgrade
/// of every versioned document holding durable state (each catalog's
/// recorded metadata, a version 3 cache manifest's invalid marks, and the
/// documents extensions register) to the version this Flowthru reads.
/// </summary>
/// <remarks>
/// <para>
/// <strong>One document, one version.</strong> Each document's
/// <c>SchemaVersion</c> is the record of what ran, so there's no history
/// table. Upgraders (<see cref="IDocumentUpgrader"/>) run one version step at
/// a time on the raw JSON.
/// </para>
/// <para>
/// <strong>Safe to repeat.</strong> Planning writes nothing. Applying writes
/// nothing while any document is blocked, writes each document whole through
/// its binding's staged write when it has one, and writes durable state to its
/// new home before removing it from its old one. Running it again at the
/// current versions finds nothing to do.
/// </para>
/// </remarks>
public sealed class StateMigrator
{
  private const string InvalidItemsProperty = "InvalidItems";

  private readonly IServiceProvider _services;
  private readonly FlowthruServiceBuilder _registry;

  internal StateMigrator(IServiceProvider services, FlowthruServiceBuilder registry)
  {
    _services = services;
    _registry = registry;
  }

  /// <summary>The label of every registered catalog, in registration order.</summary>
  public IReadOnlyList<string> CatalogLabels => Routing().Catalogs.Select(c => c.Catalog).ToList();

  /// <summary>What migrating <paramref name="scope"/> would do. Writes nothing.</summary>
  /// <exception cref="ArgumentException"><paramref name="scope"/> names a catalog the host doesn't register.</exception>
  public async Task<MigrationPlan> PlanAsync(
    MigrationScope scope,
    CancellationToken cancellationToken = default
  ) => (await BuildAsync(scope, cancellationToken).ConfigureAwait(false)).Plan;

  /// <summary>
  /// Migrate <paramref name="scope"/> and return the plan that was applied.
  /// When the plan has blocked documents nothing is written.
  /// </summary>
  /// <param name="scope">What to migrate.</param>
  /// <param name="stateLockWait">
  /// How long to wait for the state lock of the recorded metadata while a run
  /// or another operation holds it. Applying holds every document's lock
  /// alone, from planning until the last write.
  /// </param>
  /// <param name="cancellationToken">Cancels the migration; documents already written stay written.</param>
  /// <exception cref="ArgumentException"><paramref name="scope"/> names a catalog the host doesn't register.</exception>
  /// <exception cref="Validation.PreFlight.PreFlightFailedException">The state lock wasn't taken (FT3030, FT3031, FT3032).</exception>
  /// <exception cref="InvalidOperationException">A document couldn't be written; those before it were.</exception>
  public async Task<MigrationPlan> ApplyAsync(
    MigrationScope scope,
    TimeSpan stateLockWait = default,
    CancellationToken cancellationToken = default
  )
  {
    await using var stateLock = await Locking
      .HoldAsync(
        Routing().Items,
        StateLockMode.Exclusive,
        "migrate",
        stateLockWait,
        cancellationToken
      )
      .ConfigureAwait(false);
    var (plan, writes) = await BuildAsync(scope, cancellationToken).ConfigureAwait(false);
    if (plan.Blocked.Count > 0)
      return plan;
    foreach (var write in writes)
      await write(cancellationToken).ConfigureAwait(false);
    return plan;
  }

  private StateLocking Locking => _services.GetService<StateLocking>() ?? new StateLocking();

  private RecordedMetadataRouting Routing() =>
    RecordedMetadataRouting.Build(_services, _registry.CatalogTypes, declareAll: true)
    ?? throw new InvalidOperationException(
      "No recorded-metadata item is registered. Call services.AddFlowthru(…) first."
    );

  private sealed class Builder
  {
    public List<DocumentMigration> Documents { get; } = [];
    public List<BlockedDocument> Blocked { get; } = [];
    public List<string> Notes { get; } = [];
    public List<Func<CancellationToken, Task>> Writes { get; } = [];

    public void Add(DocumentMigration migration, Func<CancellationToken, Task> write)
    {
      Documents.Add(migration);
      Writes.Add(write);
    }
  }

  private async Task<(
    MigrationPlan Plan,
    IReadOnlyList<Func<CancellationToken, Task>> Writes
  )> BuildAsync(MigrationScope scope, CancellationToken cancellationToken)
  {
    ArgumentNullException.ThrowIfNull(scope);
    var routing = Routing();
    var all = scope is MigrationScope.AllCatalogs;
    var selected = SelectRoutes(routing, scope);
    bool InScope(string label) => all || selected.Any(r => r.Labels.Contains(label));
    var upgraders = _services.GetServices<IDocumentUpgrader>().ToList();
    var builder = new Builder();

    // The cache manifest: a version 3 one may still hold invalid marks.
    var manifestItem = _services.GetService<IItem<CacheManifest>>();
    JsonObject? manifest = null;
    var moving = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
    var remaining = new List<string>();
    var manifestLocation = "";
    if (manifestItem is not null)
    {
      manifestLocation = await StoredDocuments
        .LocationOfAsync(manifestItem, cancellationToken)
        .ConfigureAwait(false);
      switch (
        await StoredDocuments.ReadRawAsync(manifestItem, cancellationToken).ConfigureAwait(false)
      )
      {
        case RawRead.Read { Document: var document }
          when StoredDocuments.VersionOf(document)
            == CacheManifestSchema.LastVersionWithInvalidMarks:
          manifest = document;
          foreach (var (label, mark) in CacheManifestUpgrader.InvalidMarksOf(document))
          {
            if (InScope(label))
              moving[label] = mark;
            else
              remaining.Add(label);
          }
          break;
        case RawRead.Read { Document: var document }
          when all && StoredDocuments.VersionOf(document) > CacheManifestSchema.CurrentVersion:
          builder.Blocked.Add(
            new BlockedDocument(
              CacheManifestSchema.Document,
              manifestLocation,
              $"It's at schema version {StoredDocuments.VersionOf(document)}, newer than the "
                + $"version {CacheManifestSchema.CurrentVersion} this Flowthru reads: run the "
                + "Flowthru that wrote it."
            )
          );
          break;
        case RawRead.Failed failed when all:
          builder.Blocked.Add(
            new BlockedDocument(
              CacheManifestSchema.Document,
              manifestLocation,
              $"It can't be read: {failed.Detail}."
            )
          );
          break;
      }
    }

    // Recorded metadata: each document in scope, with the marks it receives.
    var targets =
      new List<(
        string Location,
        IItem<RecordedMetadata> Item,
        Dictionary<string, JsonObject> Moves
      )>();
    var documents = all ? routing.Items : selected.Select(r => r.Item).Distinct().ToList();
    foreach (var item in documents)
    {
      var location = await StoredDocuments
        .LocationOfAsync(item, cancellationToken)
        .ConfigureAwait(false);
      var target = targets.FirstOrDefault(t => t.Location == location);
      if (target.Item is null)
      {
        target = (location, item, new Dictionary<string, JsonObject>(StringComparer.Ordinal));
        targets.Add(target);
      }
      foreach (var (label, mark) in moving)
      {
        if (ReferenceEquals(routing.DocumentFor(label), item))
          target.Moves[label] = mark;
      }
    }
    foreach (var (location, item, moves) in targets)
    {
      await PlanRecordedMetadataAsync(builder, item, location, moves, upgraders, cancellationToken)
        .ConfigureAwait(false);
    }

    // Documents extensions persist: project-wide, so only with every catalog.
    if (all)
    {
      foreach (var document in _services.GetServices<IVersionedDocument>())
        await PlanExtensionDocumentAsync(builder, document, upgraders, cancellationToken)
          .ConfigureAwait(false);
    }

    // The manifest last, once its marks have a new home.
    if (
      manifest is not null
      && manifestItem is not null
      && (moving.Count > 0 || (all && remaining.Count == 0))
    )
    {
      var steps = new List<string>();
      var upgraded = (JsonObject)manifest.DeepClone();
      if (moving.Count > 0)
      {
        CacheManifestUpgrader.RemoveInvalidMarks(upgraded, moving.Keys);
        steps.Add(
          $"remove {Count(moving.Count, "invalid-item mark")}, now kept in recorded metadata: "
            + string.Join(", ", moving.Keys.Order(StringComparer.Ordinal))
        );
      }
      var to = CacheManifestSchema.LastVersionWithInvalidMarks;
      if (remaining.Count == 0)
      {
        var chain = Chain(
          upgraders,
          CacheManifestSchema.Document,
          to,
          CacheManifestSchema.CurrentVersion
        );
        if (chain.Blocked is { } reason)
        {
          builder.Blocked.Add(
            new BlockedDocument(CacheManifestSchema.Document, manifestLocation, reason)
          );
        }
        else
        {
          upgraded = Run(chain.Steps, upgraded);
          steps.AddRange(chain.Steps.Select(Describe));
          to = CacheManifestSchema.CurrentVersion;
        }
      }
      else
      {
        builder.Notes.Add(
          $"The cache manifest at {manifestLocation} stays at version "
            + $"{CacheManifestSchema.LastVersionWithInvalidMarks} until every catalog's marks have "
            + $"moved: {string.Join(", ", remaining.Order(StringComparer.Ordinal))} still "
            + "wait. Migrate their catalogs, or run with --all."
        );
      }
      var final = upgraded;
      builder.Add(
        new DocumentMigration(
          CacheManifestSchema.Document,
          manifestLocation,
          CacheManifestSchema.LastVersionWithInvalidMarks,
          to,
          steps
        ),
        to == CacheManifestSchema.CurrentVersion
          ? ct =>
            WriteTypedAsync(
              manifestItem,
              StoredDocuments.Deserialize<CacheManifest>(final),
              manifestLocation,
              ct
            )
          : ct => WriteRawLocalAsync(manifestLocation, final, ct)
      );
    }

    var plan = new MigrationPlan(builder.Documents, builder.Blocked, builder.Notes);
    return (plan, builder.Writes);
  }

  private static IReadOnlyList<RecordedMetadataRouting.CatalogRoute> SelectRoutes(
    RecordedMetadataRouting routing,
    MigrationScope scope
  )
  {
    switch (scope)
    {
      case MigrationScope.AllCatalogs:
        return routing.Catalogs;
      case MigrationScope.Catalogs { Labels: var labels }:
        var unknown = labels.Where(l => routing.Catalogs.All(c => c.Catalog != l)).ToList();
        if (unknown.Count > 0)
          throw new ArgumentException(
            $"No registered catalog is labelled {string.Join(", ", unknown.Select(u => $"'{u}'"))}. "
              + $"The catalogs are: {string.Join(", ", routing.Catalogs.Select(c => c.Catalog))}.",
            nameof(scope)
          );
        return routing.Catalogs.Where(c => labels.Contains(c.Catalog)).ToList();
      default:
        throw new InvalidOperationException("Unreachable: MigrationScope is a closed sum");
    }
  }

  private async Task PlanRecordedMetadataAsync(
    Builder builder,
    IItem<RecordedMetadata> item,
    string location,
    IReadOnlyDictionary<string, JsonObject> moves,
    IReadOnlyList<IDocumentUpgrader> upgraders,
    CancellationToken cancellationToken
  )
  {
    const string document = RecordedMetadataSchema.Document;
    const int current = RecordedMetadataSchema.CurrentVersion;
    JsonObject working;
    int? from;
    var steps = new List<string>();
    switch (await StoredDocuments.ReadRawAsync(item, cancellationToken).ConfigureAwait(false))
    {
      case RawRead.Missing:
        if (moves.Count == 0)
          return;
        from = null;
        working = new JsonObject
        {
          [StoredDocuments.VersionProperty] = current,
          [InvalidItemsProperty] = new JsonObject(),
          [RecordedMetadataOwnershipUpgrader.OwnedNamespacesProperty] = new JsonObject(),
          [RecordedMetadataTableOwnershipUpgrader.OwnedTablesProperty] = new JsonObject(),
        };
        break;
      case RawRead.Read { Document: var stored }:
        var version = StoredDocuments.VersionOf(stored);
        if (version < 1)
        {
          builder.Blocked.Add(new BlockedDocument(document, location, "It has no schema version."));
          return;
        }
        if (version > current)
        {
          builder.Blocked.Add(
            new BlockedDocument(
              document,
              location,
              $"It's at schema version {version}, newer than the version {current} this "
                + "Flowthru reads: run the Flowthru that wrote it."
            )
          );
          return;
        }
        from = version;
        var chain = Chain(upgraders, document, version, current);
        if (chain.Blocked is { } reason)
        {
          builder.Blocked.Add(new BlockedDocument(document, location, reason));
          return;
        }
        working = Run(chain.Steps, (JsonObject)stored.DeepClone());
        steps.AddRange(chain.Steps.Select(Describe));
        break;
      case RawRead.Failed failed:
        builder.Blocked.Add(
          new BlockedDocument(document, location, $"It can't be read: {failed.Detail}.")
        );
        return;
      default:
        throw new InvalidOperationException("Unreachable: RawRead is a closed sum");
    }

    var added = MergeMarks(working, moves);
    if (added.Count > 0)
      steps.Add(
        $"add {Count(added.Count, "invalid-item mark")} moved from the cache manifest: "
          + string.Join(", ", added.Order(StringComparer.Ordinal))
      );
    if (steps.Count == 0)
      return;
    var final = working;
    builder.Add(
      new DocumentMigration(document, location, from, current, steps),
      ct =>
        WriteTypedAsync(item, StoredDocuments.Deserialize<RecordedMetadata>(final), location, ct)
    );
  }

  /// <summary>
  /// Merge <paramref name="moves"/>, marks in the cache manifest's shape, into
  /// the document's marks in the current shape, keeping the later of two
  /// marks on one item. Returns the labels whose mark changed.
  /// </summary>
  private static List<string> MergeMarks(
    JsonObject document,
    IReadOnlyDictionary<string, JsonObject> moves
  )
  {
    if (document[InvalidItemsProperty] is not JsonObject marks)
    {
      marks = new JsonObject();
      document[InvalidItemsProperty] = marks;
    }
    var added = new List<string>();
    foreach (var (label, mark) in moves)
    {
      if (marks[label] is JsonObject existing && RecordedAt(existing) >= RecordedAt(mark))
        continue;
      marks[label] = RecordedMetadataMarkFailuresUpgrader.UpgradeMark(label, mark);
      added.Add(label);
    }
    return added;

    static DateTimeOffset RecordedAt(JsonObject mark) =>
      mark["RecordedAt"] is JsonValue value
      && value.TryGetValue<string>(out var text)
      && DateTimeOffset.TryParse(text, out var at)
        ? at
        : DateTimeOffset.MinValue;
  }

  private static async Task PlanExtensionDocumentAsync(
    Builder builder,
    IVersionedDocument document,
    IReadOnlyList<IDocumentUpgrader> upgraders,
    CancellationToken cancellationToken
  )
  {
    var stored = await document.ReadAsync(cancellationToken).ConfigureAwait(false);
    if (stored is null)
      return;
    var version = StoredDocuments.VersionOf(stored);
    if (version == document.CurrentVersion)
      return;
    if (version > document.CurrentVersion || version < 1)
    {
      builder.Blocked.Add(
        new BlockedDocument(
          document.Document,
          document.Location,
          version < 1
            ? "It has no schema version."
            : $"It's at schema version {version}, newer than the version "
              + $"{document.CurrentVersion} this build reads: run the build that wrote it."
        )
      );
      return;
    }
    var chain = Chain(upgraders, document.Document, version, document.CurrentVersion);
    if (chain.Blocked is { } reason)
    {
      builder.Blocked.Add(new BlockedDocument(document.Document, document.Location, reason));
      return;
    }
    var upgraded = Run(chain.Steps, (JsonObject)stored.DeepClone());
    builder.Add(
      new DocumentMigration(
        document.Document,
        document.Location,
        version,
        document.CurrentVersion,
        chain.Steps.Select(Describe).ToList()
      ),
      ct => document.WriteAsync(upgraded, ct)
    );
  }

  private sealed record UpgradeChain(IReadOnlyList<IDocumentUpgrader> Steps, string? Blocked);

  /// <summary>The upgraders taking <paramref name="document"/> from <paramref name="from"/> to <paramref name="to"/>, one step each.</summary>
  private static UpgradeChain Chain(
    IReadOnlyList<IDocumentUpgrader> upgraders,
    string document,
    int from,
    int to
  )
  {
    var steps = new List<IDocumentUpgrader>();
    for (var version = from; version < to; version++)
    {
      var candidates = upgraders
        .Where(u => u.Document == document && u.FromVersion == version)
        .ToList();
      if (candidates.Count != 1)
        return new UpgradeChain(
          steps,
          candidates.Count == 0
            ? $"No upgrader is registered for {document} {version} → {version + 1}."
            : $"{candidates.Count} upgraders are registered for {document} {version} → {version + 1}; "
              + "register exactly one."
        );
      steps.Add(candidates[0]);
    }
    return new UpgradeChain(steps, null);
  }

  /// <summary>Run each upgrader in turn, stamping the version it upgrades to.</summary>
  private static JsonObject Run(IReadOnlyList<IDocumentUpgrader> steps, JsonObject document)
  {
    foreach (var step in steps)
    {
      document = step.Upgrade(document);
      document[StoredDocuments.VersionProperty] = step.FromVersion + 1;
    }
    return document;
  }

  private static string Describe(IDocumentUpgrader step) =>
    $"{step.FromVersion} → {step.FromVersion + 1}: {step.Description}";

  private static string Count(int count, string noun) =>
    count == 1 ? $"1 {noun}" : $"{count} {noun}s";

  private static async Task WriteTypedAsync<T>(
    IItem<T> item,
    T value,
    string location,
    CancellationToken ct
  )
    where T : notnull
  {
    var written = await StoredDocuments.WriteAsync(item, value, ct).ConfigureAwait(false);
    if (written is EffResult<FlowUnit>.Failure failed)
      throw new InvalidOperationException($"Writing {location} failed: {failed.Error.Message}");
  }

  /// <summary>
  /// Write a document still at an older version, whose shape the current C#
  /// types don't describe, as raw JSON. Only a local file can be written so.
  /// </summary>
  private static async Task WriteRawLocalAsync(
    string location,
    JsonObject document,
    CancellationToken ct
  )
  {
    if (!Path.IsPathRooted(location))
      throw new InvalidOperationException(
        $"The cache manifest at {location} isn't a local file, so its marks can only be moved "
          + "with every catalog at once: run with --all."
      );
    await AtomicFileWrite
      .WriteAsync(
        location,
        (file, token) =>
          file.WriteAsync(
              System.Text.Encoding.UTF8.GetBytes(
                document.ToJsonString(
                  new System.Text.Json.JsonSerializerOptions { WriteIndented = true }
                )
              ),
              token
            )
            .AsTask(),
        ct
      )
      .ConfigureAwait(false);
  }
}
