using System.Data;
using System.Data.Common;
using System.Text;
using Flowthru.Prelude;
using Flowthru.Validation.Runtime;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Storage;

namespace Flowthru.Data.Storage.EFCore.Internal;

/// <summary>
/// The live EF Core document medium: one row of Flowthru's state table
/// (<see cref="FlowthruStateDocument"/>) holds the document's bytes, and a
/// sibling row keyed <c>&lt;key&gt;.lock</c> holds its state lock.
/// </summary>
/// <remarks>
/// <para>
/// <strong>Lock.</strong> The lock record is a row of its own, so the lease
/// renewals every few seconds never contend with the document's saves on one
/// row's concurrency token. Creating it is an <c>INSERT</c>, which the primary
/// key lets only one writer win; replacing it is an <c>UPDATE</c> whose
/// <c>WHERE</c> names the version the writer read (the
/// <see cref="FlowthruStateDocument.Version"/> concurrency token), so a
/// writer that read a stale version updates no row and loses.
/// </para>
/// <para>
/// <strong>Documents.</strong> A save replaces the row's content, or inserts
/// it. Core's state lock already orders writers, so the save only retries a
/// lost race; it doesn't compare versions.
/// </para>
/// <para>
/// Constructing it reads the context's model and nothing else: it never
/// throws for a model that lacks the state table, which
/// <see cref="CheckStateStore"/> reports instead.
/// </para>
/// </remarks>
internal class EFCoreDocumentStore : IStorageMedium, ISupportsStateLock, ISupportsStateStoreCheck
{
  private const string InMemoryProvider = "Microsoft.EntityFrameworkCore.InMemory";
  private const string SqliteProvider = "Microsoft.EntityFrameworkCore.Sqlite";
  private const int Attempts = 5;

  private readonly Func<DbContext> _open;
  private readonly string _key;
  private readonly string _contextName;
  private readonly IReadOnlyList<string> _problems;
  private readonly IReadOnlyList<ServiceDependency> _dependencies;
  private readonly bool _sqlite;

  /// <summary>
  /// The store of document <paramref name="key"/> in the state table of the
  /// contexts <paramref name="open"/> returns, each disposed after use.
  /// </summary>
  protected EFCoreDocumentStore(
    Func<DbContext> open,
    string key,
    DbContext probe,
    StateTableOwner owner
  )
  {
    _open = open;
    _key = key;
    _contextName = probe.GetType().Name;
    Owner = owner;
    var conflict = EFCoreConflictProfile.Probe(probe);
    _dependencies = [conflict.Dependency];
    var entity = probe.Model.FindEntityType(typeof(FlowthruStateDocument));
    var table = entity?.GetTableName() ?? FlowthruStateModelBuilderExtensions.DefaultTable;
    var schema = entity?.GetSchema();
    Table = schema is null ? table : $"{schema}.{table}";
    var database = conflict.Identity[(conflict.Identity.IndexOf('|') + 1)..];
    Location = $"efcore://{database}/{Table}/{key}";
    var provider = ProviderOf(probe);
    _sqlite = provider == SqliteProvider;
    _problems = Problems(probe, provider, entity is not null, owner);
  }

  /// <summary>
  /// The store of <paramref name="key"/> over <paramref name="open"/>'s
  /// contexts: one that provisions the state table when no migration of the
  /// context's creates it, or one that leaves it to the migrations.
  /// </summary>
  public static EFCoreDocumentStore Create(Func<DbContext> open, string key)
  {
    using var probe = open();
    var owner = OwnerOf(probe);
    return owner == StateTableOwner.Flowthru
      ? new ProvisionedEFCoreDocumentStore(open, key, probe)
      : new EFCoreDocumentStore(open, key, probe, owner);
  }

  /// <summary>Who creates the state table.</summary>
  public StateTableOwner Owner { get; }

  /// <summary>The state table, schema-qualified when the model names a schema.</summary>
  public string Table { get; }

  /// <summary>Where the document is, for messages (<c>efcore://db/flowthru_state/metadata</c>).</summary>
  public string Location { get; }

  /// <inheritdoc/>
  public StorageTraits Traits { get; } = new();

  /// <inheritdoc/>
  public IReadOnlyList<ServiceDependency> ServiceDependencies => _dependencies;

  /// <inheritdoc/>
  public IReadOnlyList<string> CheckStateStore() => _problems;

  // ── The document ──────────────────────────────────────────────────────

  /// <inheritdoc/>
  public FlowIO<Stream> ReadStream() =>
    FlowIO.LiftAsync<Stream>(
      async ct =>
      {
        var content = await WithContextAsync(context => ContentOfAsync(context, _key, ct), ct)
          .ConfigureAwait(false);
        return content is null
          ? throw new FileNotFoundException($"No document is stored at {Location}.")
          : new MemoryStream(Encoding.UTF8.GetBytes(content), writable: false);
      },
      source: $"EFCoreDocument.Read[{_key}]"
    );

  /// <inheritdoc/>
  /// <remarks>
  /// The row keeps the document as text, so the payload must be UTF-8 without
  /// NUL, as every text format writes. Other bytes (a binary format's) fail
  /// the write, naming the document, before anything is stored.
  /// </remarks>
  public FlowIO<FlowUnit> WriteStream(Stream stream) =>
    FlowIO
      .LiftAsync(
        async ct =>
        {
          using var buffer = new MemoryStream();
          await stream.CopyToAsync(buffer, ct).ConfigureAwait(false);
          return buffer.ToArray();
        },
        source: WriteSource
      )
      .Bind(payload =>
        TextOf(payload, out var problem) is { } content
          ? Keep(content)
          : FlowIO.Fail<FlowUnit>(
            new RuntimeError.External(
              WriteSource,
              new InvalidDataException(
                $"Can't store the document at {Location}: its bytes {problem}. The EF Core "
                  + "document store keeps a document as UTF-8 text, so it can't hold a binary "
                  + "format's bytes. Keep the document in a text format (b.Json()), or in a file."
              )
            )
          )
      );

  private string WriteSource => $"EFCoreDocument.Write[{_key}]";

  private static readonly UTF8Encoding StrictUtf8 =
    new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

  /// <summary>
  /// <paramref name="payload"/> as the text the row keeps, or <c>null</c> with
  /// the <paramref name="problem"/> when the row can't keep it: bytes that
  /// aren't UTF-8, or a NUL (which PostgreSQL's text can't hold). A byte-order
  /// mark is kept as a character, so the bytes read back as written.
  /// </summary>
  private static string? TextOf(byte[] payload, out string problem)
  {
    string content;
    try
    {
      content = StrictUtf8.GetString(payload);
    }
    catch (DecoderFallbackException)
    {
      problem = "aren't valid UTF-8";
      return null;
    }
    if (content.Contains('\0'))
    {
      problem = "contain a NUL";
      return null;
    }
    problem = "";
    return content;
  }

  private FlowIO<FlowUnit> Keep(string content) =>
    FlowIO.LiftAsync(
      async ct =>
      {
        for (var attempt = 1; ; attempt++)
        {
          try
          {
            await WithContextAsync(
                async context =>
                {
                  var set = context.Set<FlowthruStateDocument>();
                  var row = await set.SingleOrDefaultAsync(d => d.Key == _key, ct)
                    .ConfigureAwait(false);
                  if (row is null)
                    set.Add(
                      new FlowthruStateDocument
                      {
                        Key = _key,
                        Content = content,
                        Version = NewVersion(),
                      }
                    );
                  else
                  {
                    row.Content = content;
                    row.Version = NewVersion();
                  }
                  await context.SaveChangesAsync(ct).ConfigureAwait(false);
                  return FlowUnit.Default;
                },
                ct
              )
              .ConfigureAwait(false);
            return FlowUnit.Default;
          }
          catch (DbUpdateException) when (attempt < Attempts)
          {
            // Another writer inserted or replaced the row first: read it again.
          }
        }
      },
      source: WriteSource
    );

  /// <inheritdoc/>
  /// <remarks>
  /// <c>false</c> when the state table doesn't exist yet: a database Flowthru
  /// hasn't provisioned holds no document. A database that can't be reached
  /// fails.
  /// </remarks>
  public FlowIO<bool> Exists() =>
    FlowIO.LiftAsync(
      ct =>
        WithContextAsync(
          async context =>
            await ContentOfAsync(context, _key, ct).ConfigureAwait(false) is not null,
          ct
        ),
      source: $"EFCoreDocument.Exists[{_key}]"
    );

  /// <inheritdoc/>
  public FlowIO<ValidationResult> ProbeWriteTarget() => FlowIO.Pure(ValidationResult.Success());

  // ── The lock record ───────────────────────────────────────────────────

  private string LockKey => _key + ".lock";

  /// <inheritdoc/>
  public string LockLocation => Location + ".lock";

  /// <inheritdoc/>
  public FlowIO<StateLockRecord?> ReadLock() =>
    FlowIO.LiftAsync(
      ct =>
        WithContextAsync(
          async context =>
          {
            if (!await TableExistsAsync(context, ct).ConfigureAwait(false))
              return null;
            var row = await context
              .Set<FlowthruStateDocument>()
              .AsNoTracking()
              .Where(d => d.Key == LockKey)
              .Select(d => new { d.Content, d.Version })
              .SingleOrDefaultAsync(ct)
              .ConfigureAwait(false);
            return row is null ? null : new StateLockRecord(row.Content, row.Version);
          },
          ct
        ),
      source: $"EFCoreDocument.ReadLock[{_key}]"
    );

  /// <inheritdoc/>
  public FlowIO<bool> WriteLock(string content, string? expectedVersion) =>
    FlowIO.LiftAsync(
      ct =>
      {
        ArgumentNullException.ThrowIfNull(content);
        return WithContextAsync(
          async context =>
          {
            var set = context.Set<FlowthruStateDocument>();
            if (expectedVersion is null)
            {
              set.Add(
                new FlowthruStateDocument
                {
                  Key = LockKey,
                  Content = content,
                  Version = NewVersion(),
                }
              );
              try
              {
                await context.SaveChangesAsync(ct).ConfigureAwait(false);
                return true;
              }
              catch (DbUpdateException)
              {
                // The key is taken: another writer created the record first.
                // Anything else (no table, no connection) is a failure.
                context.ChangeTracker.Clear();
                if (await ContentOfAsync(context, LockKey, ct).ConfigureAwait(false) is not null)
                  return false;
                throw;
              }
            }

            var row = new FlowthruStateDocument
            {
              Key = LockKey,
              Content = content,
              Version = expectedVersion,
            };
            set.Attach(row);
            row.Content = content;
            row.Version = NewVersion();
            var entry = context.Entry(row);
            entry.Property(d => d.Content).IsModified = true;
            entry.Property(d => d.Version).OriginalValue = expectedVersion;
            entry.Property(d => d.Version).IsModified = true;
            try
            {
              await context.SaveChangesAsync(ct).ConfigureAwait(false);
              return true;
            }
            catch (DbUpdateConcurrencyException)
            {
              // No row at the version read: replaced, or gone.
              return false;
            }
          },
          ct
        );
      },
      source: $"EFCoreDocument.WriteLock[{_key}]"
    );

  // ── Shared ────────────────────────────────────────────────────────────

  private static string NewVersion() => Guid.NewGuid().ToString("N");

  /// <summary>
  /// The content of the row keyed <paramref name="key"/>; <c>null</c> when
  /// there is no such row, or no state table yet.
  /// </summary>
  private static async Task<string?> ContentOfAsync(
    DbContext context,
    string key,
    CancellationToken ct
  )
  {
    if (!await TableExistsAsync(context, ct).ConfigureAwait(false))
      return null;
    return await context
      .Set<FlowthruStateDocument>()
      .AsNoTracking()
      .Where(d => d.Key == key)
      .Select(d => d.Content)
      .SingleOrDefaultAsync(ct)
      .ConfigureAwait(false);
  }

  /// <summary>
  /// Whether the state table exists. The connection is opened first, so a
  /// database that can't be reached throws rather than reading as empty.
  /// </summary>
  private static async Task<bool> TableExistsAsync(DbContext context, CancellationToken ct)
  {
    var entity = context.Model.FindEntityType(typeof(FlowthruStateDocument));
    var table = entity?.GetTableName();
    if (entity is null || table is null)
      return false;
    await context.Database.OpenConnectionAsync(ct).ConfigureAwait(false);
    var qualified = context
      .GetService<ISqlGenerationHelper>()
      .DelimitIdentifier(table, entity.GetSchema());
    await using var command = context.Database.GetDbConnection().CreateCommand();
    command.CommandText = $"SELECT 1 FROM {qualified} WHERE 1 = 0";
    command.CommandType = CommandType.Text;
    try
    {
      await using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
      return true;
    }
    catch (DbException)
    {
      return false;
    }
  }

  private async Task<TResult> WithContextAsync<TResult>(
    Func<DbContext, Task<TResult>> use,
    CancellationToken ct
  )
  {
    if (_problems.Count > 0)
      throw new InvalidOperationException(_problems[0]);
    for (var attempt = 1; ; attempt++)
    {
      var context = _open();
      await using (context.ConfigureAwait(false))
      {
        ct.ThrowIfCancellationRequested();
        try
        {
          return await use(context).ConfigureAwait(false);
        }
        catch (Exception ex) when (attempt < TransientAttempts && IsTransient(ex))
        {
          // A busy database (SQLite's writer lock): nothing was written, so
          // the whole operation runs again.
        }
      }
      await Task.Delay(TimeSpan.FromMilliseconds(Math.Min(10 * attempt, 200)), ct)
        .ConfigureAwait(false);
    }
  }

  private const int TransientAttempts = 50;

  private bool IsTransient(Exception ex)
  {
    for (Exception? current = ex; current is not null; current = current.InnerException)
    {
      if (current is DbException { IsTransient: true })
        return true;
      // SQLite reports a writer it won't wait for as SQLITE_BUSY (5) or
      // SQLITE_LOCKED (6), and doesn't mark either transient. Its exception
      // keeps that code in SqliteErrorCode alone (DbException.ErrorCode is
      // E_FAIL), and the provider's type isn't referenced here, so the code
      // is read by name, and only from a SQLite context's exceptions.
      if (
        _sqlite
        && current is DbException sqlite
        && sqlite.GetType().GetProperty("SqliteErrorCode")?.GetValue(sqlite) is 5 or 6
      )
        return true;
    }
    return false;
  }

  /// <summary>Who creates the state table of <paramref name="probe"/>'s database.</summary>
  private static StateTableOwner OwnerOf(DbContext probe)
  {
    if (!probe.Database.IsRelational())
      return StateTableOwner.Nobody;
    var snapshot = probe.GetService<IMigrationsAssembly>().ModelSnapshot;
    if (snapshot is null)
      return StateTableOwner.Flowthru;
    var mapped = snapshot.Model.FindEntityType(typeof(FlowthruStateDocument).FullName!) is not null;
    return mapped ? StateTableOwner.Migrations : StateTableOwner.MigrationsWithoutIt;
  }

  /// <summary>The provider <paramref name="probe"/> is configured with, or <c>null</c> when it has none.</summary>
  private static string? ProviderOf(DbContext probe)
  {
    try
    {
      return probe.Database.ProviderName;
    }
    catch (InvalidOperationException)
    {
      return null;
    }
  }

  private IReadOnlyList<string> Problems(
    DbContext probe,
    string? provider,
    bool mapped,
    StateTableOwner owner
  )
  {
    if (provider == InMemoryProvider)
      return
      [
        $"{_contextName} uses the EF Core InMemory provider, which keeps nothing once the "
          + "process ends. Keep Flowthru's state in a relational database, or in a local file "
          + "(b.Json().OnLocal(root).At(\"metadata.json\")).",
      ];
    if (!probe.Database.IsRelational())
      return
      [
        $"{_contextName} uses {provider ?? "a provider"}, which isn't relational, and the EF Core "
          + "document store needs a table. Keep Flowthru's state in a relational database.",
      ];
    if (!mapped)
      return
      [
        $"{_contextName}'s model doesn't map Flowthru's state table. Add "
          + "modelBuilder.AddFlowthruState() to its OnModelCreating.",
      ];
    if (owner == StateTableOwner.MigrationsWithoutIt)
      return
      [
        $"{_contextName} has migrations, and none of them creates Flowthru's state table, so "
          + "Flowthru won't create it either. Add a migration "
          + "(dotnet ef migrations add AddFlowthruState) and apply it.",
      ];
    return [];
  }
}

/// <summary>
/// An <see cref="EFCoreDocumentStore"/> whose context has no migrations, so
/// Flowthru creates the state table (and a PostgreSQL schema it names) the
/// first time an operation takes the state lock, records both as its own, and
/// <c>flowthru clean</c> may drop them last.
/// </summary>
internal sealed class ProvisionedEFCoreDocumentStore : EFCoreDocumentStore, ISupportsProvisioning
{
  private readonly EFCoreProvisioning _provisioning;

  public ProvisionedEFCoreDocumentStore(Func<DbContext> open, string key, DbContext probe)
    : base(open, key, probe, StateTableOwner.Flowthru) =>
    _provisioning = new EFCoreProvisioning(open, true, typeof(FlowthruStateDocument), true, probe);

  /// <inheritdoc/>
  public StorageNamespace? Namespace => _provisioning.Namespace;

  /// <inheritdoc/>
  public FlowIO<ProvisionResult> Provision() => _provisioning.Provision();

  /// <inheritdoc/>
  public FlowIO<string?> IdentifyNamespace() => _provisioning.IdentifyNamespace();

  /// <inheritdoc/>
  public FlowIO<FlowUnit> DropNamespace(string expectedObjectId) =>
    _provisioning.DropNamespace(expectedObjectId);

  /// <inheritdoc/>
  StorageTable? ISupportsProvisioning.Table => _provisioning.Table;

  /// <inheritdoc/>
  public FlowIO<IReadOnlyList<StorageObject>> ListNamespace() => _provisioning.ListNamespace();

  /// <inheritdoc/>
  public FlowIO<string?> IdentifyTable(StorageTable table) => _provisioning.IdentifyTable(table);

  /// <inheritdoc/>
  public FlowIO<FlowUnit> DropTable(StorageTable table, string expectedObjectId) =>
    _provisioning.DropTable(table, expectedObjectId);
}

/// <summary>Who creates a context's state table.</summary>
internal enum StateTableOwner
{
  /// <summary>Flowthru: the context has no migrations.</summary>
  Flowthru,

  /// <summary>The context's migrations: their latest snapshot maps it.</summary>
  Migrations,

  /// <summary>Nobody yet: the context has migrations, and none maps it.</summary>
  MigrationsWithoutIt,

  /// <summary>Nobody: the provider has no tables.</summary>
  Nobody,
}
