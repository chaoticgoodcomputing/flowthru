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
/// are missing, and report each table it created. It only adds: nothing is
/// dropped, altered or emptied. <c>flowthru clean</c> drops through it only a
/// table whose object ID still matches, and a schema only once it is empty.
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
/// never are. A table Flowthru can own needs an identity too
/// (<see cref="TableIdentities"/>): a PostgreSQL table's <c>pg_class</c> OID,
/// in any schema, <c>public</c> included, and a SQLite table's definition.
/// Other providers still get their schemas (through EF Core's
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
  private readonly TableIdentities? _tables;
  private readonly string _identity = "";
  private readonly string _database = "";
  private readonly string _storeName = "";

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
    _tables = _relational ? TableIdentities.For(probe) : null;
    if (_namespaces is null && _tables is null)
      return;
    var profile = EFCoreConflictProfile.Probe(probe);
    _identity = profile.Identity;
    _database = _identity[(_identity.IndexOf('|') + 1)..];
    if (_namespaces is not null && _schema is not null && !PostgresNamespaces.IsSystem(_schema))
    {
      Namespace = new StorageNamespace(
        $"{_identity}|{_schema}",
        $"schema \"{_schema}\" on {_database}"
      );
    }
    var table = probe.Model.FindEntityType(entity)?.GetTableName();
    if (_writable && _tables is not null && table is not null)
      Table = TableFor(_schema, table, profile.StoreName);
    _storeName = profile.StoreName;
  }

  /// <inheritdoc/>
  public StorageNamespace? Namespace { get; }

  /// <inheritdoc/>
  public StorageTable? Table { get; }

  /// <summary>The table <paramref name="schema"/>.<paramref name="name"/> in this item's database.</summary>
  private StorageTable TableFor(string? schema, string name, string storeName) =>
    new(
      $"{_identity}|{schema}|{name}",
      _namespaces is not null
        ? schema is null
          ? $"table \"{name}\" on {_database}"
          : $"table \"{schema}\".\"{name}\" on {_database}"
        : $"table \"{name}\" in {storeName}",
      schema,
      name
    );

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
              var tables = await CreateMissingTablesAsync(context, connection, ct)
                .ConfigureAwait(false);
              var claimed = new List<ProvisionedTable>();
              if (_tables is not null)
              {
                foreach (var table in tables)
                {
                  if (
                    await _tables
                      .IdentifyAsync(connection, null, table.Schema, table.Name, ct)
                      .ConfigureAwait(false) is
                    { } id
                  )
                    claimed.Add(
                      new ProvisionedTable(TableFor(table.Schema, table.Name, _storeName), id)
                    );
                }
              }
              var result = created is null
                ? ProvisionResult.NothingCreated
                : ProvisionResult.CreatedNamespace(created);
              return claimed.Count == 0 ? result : result.WithTables(claimed);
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

  /// <inheritdoc/>
  public FlowIO<IReadOnlyList<StorageObject>> ListNamespace() =>
    FlowIO.LiftAsync(
      async ct =>
        Namespace is null || _namespaces is null
          ? (IReadOnlyList<StorageObject>)[]
          : await WithConnectionAsync(
              (_, connection) => _namespaces.ListAsync(connection, _schema!, _identity, ct),
              ct
            )
            .ConfigureAwait(false),
      source: $"EFCore.ListNamespace[{_entity.Name}]"
    );

  /// <inheritdoc/>
  public FlowIO<string?> IdentifyTable(StorageTable table) =>
    FlowIO.LiftAsync(
      async ct =>
      {
        var tables = Reaching(table);
        return await WithConnectionAsync(
            (_, connection) => tables.IdentifyAsync(connection, null, table.Schema, table.Name, ct),
            ct
          )
          .ConfigureAwait(false);
      },
      source: $"EFCore.IdentifyTable[{_entity.Name}]"
    );

  /// <inheritdoc/>
  public FlowIO<FlowUnit> DropTable(StorageTable table, string expectedObjectId) =>
    FlowIO.LiftAsync(
      async ct =>
      {
        var tables = Reaching(table);
        await WithConnectionAsync(
            async (context, connection) =>
            {
              await using var transaction = await connection
                .BeginTransactionAsync(ct)
                .ConfigureAwait(false);
              var current = await tables
                .IdentifyAsync(connection, transaction, table.Schema, table.Name, ct)
                .ConfigureAwait(false);
              if (current != expectedObjectId)
                throw new InvalidOperationException(
                  current is null
                    ? $"{Capitalized(table.Display)} no longer exists; nothing was dropped."
                    : $"{Capitalized(table.Display)} now has object ID {current}, not the "
                      + $"{expectedObjectId} Flowthru recorded; nothing was dropped."
                );
              await using (var command = connection.CreateCommand())
              {
                command.Transaction = transaction;
                command.CommandText =
                  "DROP TABLE "
                  + context
                    .GetService<ISqlGenerationHelper>()
                    .DelimitIdentifier(table.Name, table.Schema);
                try
                {
                  await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                }
                catch (DbException ex)
                {
                  throw new InvalidOperationException(
                    $"{Capitalized(table.Display)} wasn't dropped: {ex.Message.TrimEnd('.')}. "
                      + "Nothing was dropped.",
                    ex
                  );
                }
              }
              await transaction.CommitAsync(ct).ConfigureAwait(false);
              return FlowUnit.Default;
            },
            ct
          )
          .ConfigureAwait(false);
        return FlowUnit.Default;
      },
      source: $"EFCore.DropTable[{_entity.Name}]"
    );

  /// <summary>
  /// The table identities that reach <paramref name="table"/>: this store's,
  /// when the table is one it reported, in its own database.
  /// </summary>
  /// <exception cref="InvalidOperationException">This store can't identify tables, or the table is in another database.</exception>
  private TableIdentities Reaching(StorageTable table)
  {
    if (_tables is null)
      throw new InvalidOperationException(
        $"The {_entity.Name} item's database gives its tables no identity Flowthru can own, so "
          + "there is nothing to drop."
      );
    if (table.Key != TableFor(table.Schema, table.Name, _storeName).Key)
      throw new InvalidOperationException(
        $"{Capitalized(table.Display)} isn't in the {_entity.Name} item's database "
          + $"({_database}); nothing was looked up or dropped."
      );
    return _tables;
  }

  private static string Capitalized(string text) =>
    text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];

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
  /// Returns the tables it created.
  /// </summary>
  private async Task<IReadOnlyList<TableName>> CreateMissingTablesAsync(
    DbContext context,
    DbConnection connection,
    CancellationToken ct
  )
  {
    var entityType = context.Model.FindEntityType(_entity);
    var table = entityType?.GetTableName();
    if (entityType is null || table is null)
      return []; // a view or a query-backed entity has no table to create
    var root = new TableName(entityType.GetSchema(), table);
    if (await TableExistsAsync(context, connection, root, ct).ConfigureAwait(false))
      return [];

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
    var missing = new List<TableName>();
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
    return missing;
  }

  internal readonly record struct TableName(string? Schema, string Name);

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
/// (<c>pg_namespace.oid</c>), which a drop checks again before it runs, and
/// a drop never takes what the schema still holds.
/// </summary>
internal sealed class PostgresNamespaces
{
  private const string ProviderName = "Npgsql.EntityFrameworkCore.PostgreSQL";

  // duplicate_schema, and the unique violation a concurrent CREATE SCHEMA can
  // raise on pg_namespace's name index.
  private static readonly string[] AlreadyExists = ["42P06", "23505"];

  // dependent_objects_still_exist: a drop without CASCADE that would take
  // something else with it.
  private const string DependentObjectsStillExist = "2BP01";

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
  /// What the schema holds: its tables, keyed as <see cref="StorageTable.Key"/>
  /// keys them under <paramref name="identity"/>, and every other object
  /// dropping it without its contents would refuse over: views, sequences no
  /// column owns, functions, standalone types.
  /// </summary>
  public async Task<IReadOnlyList<StorageObject>> ListAsync(
    DbConnection connection,
    string schema,
    string identity,
    CancellationToken ct
  )
  {
    await using var command = connection.CreateCommand();
    command.CommandText = """
      SELECT c.relname::text, c.relkind::text
      FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
      WHERE n.nspname = @name
        AND c.relkind IN ('r', 'p', 'v', 'm', 'f', 'c', 'S')
        AND NOT (c.relkind = 'S' AND EXISTS (
          SELECT 1 FROM pg_depend d
          WHERE d.classid = 'pg_class'::regclass AND d.objid = c.oid AND d.deptype IN ('a', 'i')))
      UNION ALL
      SELECT p.proname::text, 'function' FROM pg_proc p JOIN pg_namespace n ON n.oid = p.pronamespace
      WHERE n.nspname = @name
      UNION ALL
      SELECT t.typname::text, 'type' FROM pg_type t JOIN pg_namespace n ON n.oid = t.typnamespace
      WHERE n.nspname = @name AND t.typtype IN ('e', 'd', 'r')
      ORDER BY 1
      """;
    var name = command.CreateParameter();
    name.ParameterName = "name";
    name.Value = schema;
    command.Parameters.Add(name);
    var objects = new List<StorageObject>();
    await using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
    while (await reader.ReadAsync(ct).ConfigureAwait(false))
    {
      var objectName = reader.GetString(0);
      var kind = reader.GetString(1);
      var qualified = $"\"{schema}\".\"{objectName}\"";
      objects.Add(
        kind is "r" or "p"
          ? new StorageObject($"{identity}|{schema}|{objectName}", $"table {qualified}")
          : new StorageObject(
            $"{identity}|{schema}|{kind}:{objectName}",
            $"{KindName(kind)} {qualified}"
          )
      );
    }
    return objects;
  }

  private static string KindName(string kind) =>
    kind switch
    {
      "v" => "view",
      "m" => "materialized view",
      "f" => "foreign table",
      "c" => "type",
      "S" => "sequence",
      _ => kind,
    };

  /// <summary>
  /// Drop the schema, never what it holds, in one transaction that first
  /// checks its object ID is still <paramref name="expectedObjectId"/>.
  /// </summary>
  /// <exception cref="InvalidOperationException">It doesn't exist, its object ID changed, or it isn't empty; nothing was dropped.</exception>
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
      command.CommandText = $"DROP SCHEMA {Quote(schema)} RESTRICT";
      try
      {
        await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
      }
      catch (DbException ex) when (ex.SqlState == DependentObjectsStillExist)
      {
        throw new InvalidOperationException(
          $"Schema \"{schema}\" still holds objects Flowthru doesn't drop; nothing was dropped.",
          ex
        );
      }
    }
    await transaction.CommitAsync(ct).ConfigureAwait(false);
  }

  /// <summary>One PostgreSQL identifier: double-quoted, with embedded quotes doubled.</summary>
  internal static string Quote(string identifier) =>
    "\"" + identifier.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
}

/// <summary>
/// Tables as objects Flowthru can own, on the providers that give them an
/// identity: a PostgreSQL table's <c>pg_class</c> OID, and a SQLite table's
/// definition (the SHA-256 of its <c>CREATE TABLE</c> text in
/// <c>sqlite_master</c>, since SQLite has no object IDs). A drop checks the
/// identity again before it runs.
/// </summary>
/// <remarks>
/// A SQLite table dropped and created again outside Flowthru with the same
/// definition can't be told apart from the one Flowthru created.
/// </remarks>
internal abstract class TableIdentities
{
  private const string PostgresProvider = "Npgsql.EntityFrameworkCore.PostgreSQL";
  private const string SqliteProvider = "Microsoft.EntityFrameworkCore.Sqlite";

  /// <summary>The table identities of <paramref name="context"/>'s provider; <c>null</c> when it gives none.</summary>
  public static TableIdentities? For(DbContext context)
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
    return provider switch
    {
      PostgresProvider => new Postgres(),
      SqliteProvider => new Sqlite(),
      _ => null,
    };
  }

  /// <summary>The table's object ID; <c>null</c> when it doesn't exist.</summary>
  /// <param name="connection">An open connection to the table's database.</param>
  /// <param name="transaction">The transaction to read in, if any.</param>
  /// <param name="schema">Its schema; <c>null</c> for the connection's default.</param>
  /// <param name="name">Its name.</param>
  /// <param name="ct">Cancels the lookup.</param>
  public abstract Task<string?> IdentifyAsync(
    DbConnection connection,
    DbTransaction? transaction,
    string? schema,
    string name,
    CancellationToken ct
  );

  private static DbCommand Command(
    DbConnection connection,
    DbTransaction? transaction,
    string sql,
    params (string Name, object Value)[] parameters
  )
  {
    var command = connection.CreateCommand();
    command.Transaction = transaction;
    command.CommandText = sql;
    foreach (var (name, value) in parameters)
    {
      var parameter = command.CreateParameter();
      parameter.ParameterName = name;
      parameter.Value = value;
      command.Parameters.Add(parameter);
    }
    return command;
  }

  private sealed class Postgres : TableIdentities
  {
    public override async Task<string?> IdentifyAsync(
      DbConnection connection,
      DbTransaction? transaction,
      string? schema,
      string name,
      CancellationToken ct
    )
    {
      var inSchema = schema is null ? "current_schema()" : "@schema";
      await using var command = Command(
        connection,
        transaction,
        "SELECT c.oid::bigint FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace "
          + $"WHERE n.nspname = {inSchema} AND c.relname = @name AND c.relkind IN ('r', 'p')",
        schema is null ? [("name", name)] : [("schema", schema), ("name", name)]
      );
      var id = await command.ExecuteScalarAsync(ct).ConfigureAwait(false);
      return id is null or DBNull
        ? null
        : Convert.ToString(id, System.Globalization.CultureInfo.InvariantCulture);
    }
  }

  private sealed class Sqlite : TableIdentities
  {
    public override async Task<string?> IdentifyAsync(
      DbConnection connection,
      DbTransaction? transaction,
      string? schema,
      string name,
      CancellationToken ct
    )
    {
      await using var command = Command(
        connection,
        transaction,
        "SELECT sql FROM sqlite_master WHERE type = 'table' AND name = @name",
        ("@name", name)
      );
      return await command.ExecuteScalarAsync(ct).ConfigureAwait(false) is string definition
        ? "sha256:"
          + Convert.ToHexStringLower(
            System.Security.Cryptography.SHA256.HashData(
              System.Text.Encoding.UTF8.GetBytes(definition)
            )
          )
        : null;
    }
  }
}
