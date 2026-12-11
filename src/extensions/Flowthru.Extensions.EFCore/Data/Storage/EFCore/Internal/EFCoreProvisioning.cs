using System.Data;
using System.Data.Common;
using Flowthru.Prelude;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.EntityFrameworkCore.Storage;

namespace Flowthru.Data.Storage.EFCore.Internal;

/// <summary>
/// Provisioning for an EF Core item (<see cref="ISupportsProvisioning"/>):
/// before a run's first write, create the schema the entity's table lives in
/// and the table itself (with the tables its foreign keys need) when they
/// are missing. It only adds: nothing is dropped, altered or emptied.
/// </summary>
/// <remarks>
/// <para>
/// Tables are created from the model through EF Core's own migration SQL
/// generator, so every relational provider gets its own DDL. Only the
/// missing tables are created, so a context whose other tables exist (the
/// case <c>EnsureCreated</c> gives up on) still gets this one.
/// </para>
/// <para>
/// A namespace Flowthru can own needs an object ID from the provider, so
/// only PostgreSQL schemas are namespaces here (<see cref="PostgresNamespaces"/>);
/// its system schemas (<c>public</c>, <c>pg_*</c>, <c>information_schema</c>)
/// never are. Other providers still get their schemas (through EF Core's
/// <c>EnsureSchema</c>) and tables, without ownership. A non-relational
/// provider (EF Core InMemory) has nothing to create.
/// </para>
/// <para>
/// A derived staging table (<see cref="EFCoreStagingTables"/>) is created
/// without foreign keys, and without the tables they reference: the keys
/// are enforced when its rows are published into the item's table.
/// </para>
/// </remarks>
internal sealed class EFCoreProvisioning : ISupportsProvisioning
{
  private readonly Func<DbContext> _open;
  private readonly bool _ownsContext;
  private readonly Type _entity;
  private readonly bool _writable;
  private readonly bool _relational;
  private readonly string? _schema;
  private readonly bool _staging;
  private readonly PostgresNamespaces? _namespaces;

  /// <param name="open">Opens the context the item reads and writes through.</param>
  /// <param name="ownsContext">Whether a context <paramref name="open"/> returns is disposed after use.</param>
  /// <param name="entity">The entity type the item stores.</param>
  /// <param name="writable"><c>false</c> for a read-only view, which provisions nothing.</param>
  /// <param name="probe">A context to read the model and connection from, with no I/O.</param>
  public EFCoreProvisioning(
    Func<DbContext> open,
    bool ownsContext,
    Type entity,
    bool writable,
    DbContext probe
  )
  {
    _open = open;
    _ownsContext = ownsContext;
    _entity = entity;
    _writable = writable;
    _relational = probe.Database.IsRelational();
    _schema = probe.Model.FindEntityType(entity)?.GetSchema();
    _staging = EFCoreStagingTables.Of(probe) is not null;
    _namespaces = PostgresNamespaces.For(probe);
    if (_namespaces is not null && _schema is not null && !PostgresNamespaces.IsSystem(_schema))
    {
      var identity = EFCoreConflictProfile.Probe(probe).Identity;
      var database = identity[(identity.IndexOf('|') + 1)..];
      Namespace = new StorageNamespace(
        $"{identity}|{_schema}",
        $"schema \"{_schema}\" on {database}"
      );
    }
  }

  /// <inheritdoc/>
  public StorageNamespace? Namespace { get; }

  /// <inheritdoc/>
  public FlowIO<ProvisionResult> Provision() =>
    FlowIO.LiftAsync(
      async ct =>
      {
        if (!_writable || !_relational)
          return ProvisionResult.NothingCreated; // a view, or a store with no tables (InMemory)
        return await WithConnectionAsync(
            async (context, connection) =>
            {
              string? created = null;
              if (Namespace is not null && _namespaces is not null)
              {
                created = await _namespaces
                  .IdentifyAsync(connection, _schema!, null, ct)
                  .ConfigureAwait(false)
                  is null
                  ? await _namespaces.TryCreateAsync(connection, _schema!, ct).ConfigureAwait(false)
                  : null;
              }
              await CreateMissingTablesAsync(context, connection, ct).ConfigureAwait(false);
              return created is null
                ? ProvisionResult.NothingCreated
                : ProvisionResult.CreatedNamespace(created);
            },
            ct
          )
          .ConfigureAwait(false);
      },
      source: $"EFCore.Provision[{_entity.Name}]"
    );

  /// <inheritdoc/>
  public FlowIO<string?> IdentifyNamespace() =>
    FlowIO.LiftAsync(
      async ct =>
        Namespace is null || _namespaces is null
          ? null
          : await WithConnectionAsync(
              (_, connection) => _namespaces.IdentifyAsync(connection, _schema!, null, ct),
              ct
            )
            .ConfigureAwait(false),
      source: $"EFCore.IdentifyNamespace[{_entity.Name}]"
    );

  /// <inheritdoc/>
  public FlowIO<FlowUnit> DropNamespace(string expectedObjectId) =>
    FlowIO.LiftAsync(
      async ct =>
      {
        if (Namespace is null || _namespaces is null)
          throw new InvalidOperationException(
            $"The {_entity.Name} item's table has no namespace Flowthru can own, so there is "
              + "nothing to drop."
          );
        await WithConnectionAsync(
            async (_, connection) =>
            {
              await _namespaces
                .DropAsync(connection, _schema!, expectedObjectId, ct)
                .ConfigureAwait(false);
              return FlowUnit.Default;
            },
            ct
          )
          .ConfigureAwait(false);
        return FlowUnit.Default;
      },
      source: $"EFCore.DropNamespace[{_entity.Name}]"
    );

  /// <summary>
  /// <c>true</c> when the entity's table is missing and a run would create it
  /// (<see cref="Provision"/>) before writing: the write target probe then
  /// passes. A run provisions before pre-flight, so only a dry run, which
  /// creates nothing, sees a missing table here. <c>false</c> when the
  /// database can't be reached, so the probe still reports that.
  /// </summary>
  public async Task<bool> CreatesMissingTableAsync(CancellationToken ct)
  {
    if (!_writable || !_relational)
      return false;
    try
    {
      return await WithConnectionAsync(
          async (context, connection) =>
          {
            var entityType = context.Model.FindEntityType(_entity);
            var table = entityType?.GetTableName();
            return table is not null
              && !await TableExistsAsync(
                  context,
                  connection,
                  new TableName(entityType!.GetSchema(), table),
                  ct
                )
                .ConfigureAwait(false);
          },
          ct
        )
        .ConfigureAwait(false);
    }
    catch (Exception) when (!ct.IsCancellationRequested)
    {
      return false;
    }
  }

  private async Task<TResult> WithConnectionAsync<TResult>(
    Func<DbContext, DbConnection, Task<TResult>> use,
    CancellationToken ct
  )
  {
    var context = _open();
    try
    {
      await context.Database.OpenConnectionAsync(ct).ConfigureAwait(false);
      try
      {
        return await use(context, context.Database.GetDbConnection()).ConfigureAwait(false);
      }
      finally
      {
        await context.Database.CloseConnectionAsync().ConfigureAwait(false);
      }
    }
    finally
    {
      if (_ownsContext)
        await context.DisposeAsync().ConfigureAwait(false);
    }
  }

  /// <summary>
  /// Create the entity's table, and the tables its foreign keys reference,
  /// that don't exist yet, with their indexes and keys, in dependency order.
  /// </summary>
  private async Task CreateMissingTablesAsync(
    DbContext context,
    DbConnection connection,
    CancellationToken ct
  )
  {
    var entityType = context.Model.FindEntityType(_entity);
    var table = entityType?.GetTableName();
    if (entityType is null || table is null)
      return; // a view or a query-backed entity has no table to create
    var root = new TableName(entityType.GetSchema(), table);
    if (await TableExistsAsync(context, connection, root, ct).ConfigureAwait(false))
      return;

    var model = context.GetService<IDesignTimeModel>().Model;
    var operations = context
      .GetService<IMigrationsModelDiffer>()
      .GetDifferences(null, model.GetRelationalModel());
    var creates = operations
      .OfType<CreateTableOperation>()
      .ToDictionary(o => new TableName(o.Schema, o.Name));

    // The table and, transitively, the tables its foreign keys reference.
    var needed = new List<TableName>();
    var pending = new Queue<TableName>([root]);
    while (pending.TryDequeue(out var name))
    {
      if (needed.Contains(name) || !creates.TryGetValue(name, out var create))
        continue;
      needed.Add(name);
      if (_staging)
        create.ForeignKeys.Clear(); // a staging table's keys are enforced on publish
      foreach (var key in create.ForeignKeys)
        pending.Enqueue(new TableName(key.PrincipalSchema, key.PrincipalTable));
    }
    var missing = new HashSet<TableName>();
    foreach (var name in needed)
    {
      if (
        name == root
        || !await TableExistsAsync(context, connection, name, ct).ConfigureAwait(false)
      )
        missing.Add(name);
    }

    var selected = operations
      .Where(operation =>
        operation switch
        {
          EnsureSchemaOperation schema => missing.Any(m => m.Schema == schema.Name),
          CreateTableOperation create => missing.Contains(new(create.Schema, create.Name)),
          CreateIndexOperation index => missing.Contains(new(index.Schema, index.Table)),
          AddForeignKeyOperation key => !_staging && missing.Contains(new(key.Schema, key.Table)),
          _ => false,
        }
      )
      .ToList();
    var commands = context
      .GetService<IMigrationsSqlGenerator>()
      .Generate(selected, context.Model, MigrationsSqlGenerationOptions.Default);
    await context
      .GetService<IMigrationCommandExecutor>()
      .ExecuteNonQueryAsync(commands, context.GetService<IRelationalConnection>(), ct)
      .ConfigureAwait(false);
  }

  private readonly record struct TableName(string? Schema, string Name);

  private static async Task<bool> TableExistsAsync(
    DbContext context,
    DbConnection connection,
    TableName table,
    CancellationToken ct
  )
  {
    var qualified = context
      .GetService<ISqlGenerationHelper>()
      .DelimitIdentifier(table.Name, table.Schema);
    await using var command = connection.CreateCommand();
    command.CommandText = $"SELECT 1 FROM {qualified} WHERE 1 = 0";
    command.CommandType = CommandType.Text;
    command.Transaction = context.Database.CurrentTransaction?.GetDbTransaction();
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
}

/// <summary>
/// PostgreSQL schemas as namespaces Flowthru can own: each has an object ID
/// (<c>pg_namespace.oid</c>), which a drop checks again before it runs.
/// </summary>
internal sealed class PostgresNamespaces
{
  private const string ProviderName = "Npgsql.EntityFrameworkCore.PostgreSQL";

  // duplicate_schema, and the unique violation a concurrent CREATE SCHEMA can
  // raise on pg_namespace's name index.
  private static readonly string[] AlreadyExists = ["42P06", "23505"];

  private PostgresNamespaces() { }

  /// <summary>The namespaces of <paramref name="context"/>'s provider; <c>null</c> unless it is PostgreSQL.</summary>
  public static PostgresNamespaces? For(DbContext context)
  {
    string? provider;
    try
    {
      provider = context.Database.ProviderName;
    }
    catch (InvalidOperationException)
    {
      return null;
    }
    return string.Equals(provider, ProviderName, StringComparison.Ordinal)
      ? new PostgresNamespaces()
      : null;
  }

  /// <summary>
  /// <c>true</c> for a schema PostgreSQL or the database owns, which Flowthru
  /// never claims: <c>public</c>, <c>information_schema</c> and <c>pg_*</c>.
  /// </summary>
  public static bool IsSystem(string schema) =>
    schema is "public" or "information_schema"
    || schema.StartsWith("pg_", StringComparison.Ordinal);

  /// <summary>The schema's object ID; <c>null</c> when it doesn't exist.</summary>
  public async Task<string?> IdentifyAsync(
    DbConnection connection,
    string schema,
    DbTransaction? transaction,
    CancellationToken ct
  )
  {
    await using var command = connection.CreateCommand();
    command.Transaction = transaction;
    command.CommandText = "SELECT oid::bigint FROM pg_namespace WHERE nspname = @name";
    var name = command.CreateParameter();
    name.ParameterName = "name";
    name.Value = schema;
    command.Parameters.Add(name);
    var id = await command.ExecuteScalarAsync(ct).ConfigureAwait(false);
    return id is null or DBNull
      ? null
      : Convert.ToString(id, System.Globalization.CultureInfo.InvariantCulture);
  }

  /// <summary>
  /// Create the schema. Returns its object ID, or <c>null</c> when someone
  /// else created it first (this call then created nothing).
  /// </summary>
  public async Task<string?> TryCreateAsync(
    DbConnection connection,
    string schema,
    CancellationToken ct
  )
  {
    await using (var command = connection.CreateCommand())
    {
      command.CommandText = $"CREATE SCHEMA {Quote(schema)}";
      try
      {
        await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
      }
      catch (DbException ex) when (AlreadyExists.Contains(ex.SqlState))
      {
        return null;
      }
    }
    return await IdentifyAsync(connection, schema, null, ct).ConfigureAwait(false);
  }

  /// <summary>
  /// Drop the schema and everything in it, in one transaction that first
  /// checks its object ID is still <paramref name="expectedObjectId"/>.
  /// </summary>
  /// <exception cref="InvalidOperationException">It doesn't exist, or its object ID changed; nothing was dropped.</exception>
  public async Task DropAsync(
    DbConnection connection,
    string schema,
    string expectedObjectId,
    CancellationToken ct
  )
  {
    await using var transaction = await connection.BeginTransactionAsync(ct).ConfigureAwait(false);
    var current = await IdentifyAsync(connection, schema, transaction, ct).ConfigureAwait(false);
    if (current != expectedObjectId)
      throw new InvalidOperationException(
        current is null
          ? $"Schema \"{schema}\" no longer exists; nothing was dropped."
          : $"Schema \"{schema}\" now has object ID {current}, not the {expectedObjectId} "
            + "Flowthru recorded; nothing was dropped."
      );
    await using (var command = connection.CreateCommand())
    {
      command.Transaction = transaction;
      command.CommandText = $"DROP SCHEMA {Quote(schema)} CASCADE";
      await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }
    await transaction.CommitAsync(ct).ConfigureAwait(false);
  }

  /// <summary>One PostgreSQL identifier: double-quoted, with embedded quotes doubled.</summary>
  internal static string Quote(string identifier) =>
    "\"" + identifier.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
}
