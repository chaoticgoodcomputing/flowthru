using Flowthru.Data.Catalog;
using Flowthru.Data.Storage;
using Flowthru.Prelude;

namespace Flowthru.Tests.Kits.Storage;

/// <summary>
/// A fake database server for provisioning and <c>flowthru clean</c> tests:
/// schemas and the tables in them, each with an object ID that is new every
/// time one is created, as PostgreSQL's OIDs are. A drop behaves as
/// PostgreSQL's without <c>CASCADE</c>: a schema that still holds a table is
/// never dropped.
/// </summary>
public sealed class FakeSchemaServer
{
  private long _nextId = 16384;

  /// <summary>Each schema by name, with its object ID.</summary>
  public Dictionary<string, long> Namespaces { get; } = new(StringComparer.Ordinal);

  /// <summary>Each table by <c>schema.table</c>, with its object ID.</summary>
  public Dictionary<string, long> Tables { get; } = new(StringComparer.Ordinal);

  /// <summary>What was dropped, in order: a schema's name, or a table's <c>schema.table</c>.</summary>
  public List<string> Dropped { get; } = [];

  /// <summary>How many times a store provisioned.</summary>
  public int ProvisionCalls { get; set; }

  /// <summary>When <c>true</c>, provisioning fails.</summary>
  public bool FailProvisioning { get; set; }

  /// <summary>Create the schema <paramref name="name"/> (outside Flowthru); returns its object ID.</summary>
  public long Create(string name) => Namespaces[name] = ++_nextId;

  /// <summary>Create the table <paramref name="schema"/>.<paramref name="table"/> (outside Flowthru); returns its object ID.</summary>
  public long CreateTable(string schema, string table)
  {
    if (!Namespaces.ContainsKey(schema))
      Create(schema);
    return Tables[$"{schema}.{table}"] = ++_nextId;
  }

  /// <summary>Drop the table, outside Flowthru.</summary>
  public void DropTable(string schema, string table) => Tables.Remove($"{schema}.{table}");

  /// <summary>Drop the schema and everything in it, outside Flowthru.</summary>
  public void DropSchemaCascade(string schema)
  {
    Namespaces.Remove(schema);
    foreach (var key in TablesIn(schema).ToList())
      Tables.Remove(key);
  }

  /// <summary>The <c>schema.table</c> keys of the tables in <paramref name="schema"/>.</summary>
  public IEnumerable<string> TablesIn(string schema) =>
    Tables.Keys.Where(k => k.StartsWith(schema + ".", StringComparison.Ordinal));

  /// <summary>The key a table of this server has (<see cref="StorageTable.Key"/>).</summary>
  public static string TableKey(string schema, string table) => $"fake|{schema}|{table}";

  /// <summary>The table of this server, as a store reports it.</summary>
  public static StorageTable Table(string schema, string table) =>
    new(TableKey(schema, table), $"table \"{schema}\".\"{table}\"", schema, table);
}

/// <summary>
/// An in-memory store whose table <paramref name="table"/> lives in the
/// schema <paramref name="schema"/> of a <see cref="FakeSchemaServer"/>. It
/// provisions both, and writes only once they exist.
/// </summary>
public sealed class FakeSchemaStore<T>(FakeSchemaServer server, string schema, string table)
  : IStorageAdapter<T>,
    ISupportsProvisioning
{
  private readonly MemoryStorageAdapter<T> _data = new();

  /// <inheritdoc/>
  public StorageTraits Traits => _data.Traits;

  /// <inheritdoc/>
  public StorageNamespace? Namespace => new($"fake|{schema}", $"schema \"{schema}\"");

  /// <inheritdoc/>
  public StorageTable? Table => FakeSchemaServer.Table(schema, table);

  /// <inheritdoc/>
  public FlowIO<T> Load() => _data.Load();

  /// <inheritdoc/>
  public FlowIO<FlowUnit> Save(T data) =>
    server.Tables.ContainsKey($"{schema}.{table}")
      ? _data.Save(data)
      : FlowIO.Fail<FlowUnit>(
        new Flowthru.Validation.Runtime.RuntimeError.External(
          "fake.save",
          new InvalidOperationException($"table \"{schema}\".\"{table}\" does not exist")
        )
      );

  /// <inheritdoc/>
  public FlowIO<bool> Exists() => _data.Exists();

  /// <inheritdoc/>
  public FlowIO<ValidationResult> ProbeSample(int sampleSize) =>
    FlowIO.Pure(ValidationResult.Success());

  /// <inheritdoc/>
  public FlowIO<ValidationResult> ProbeAllRows() => FlowIO.Pure(ValidationResult.Success());

  /// <inheritdoc/>
  public FlowIO<ValidationResult> ProbeWriteTarget() => FlowIO.Pure(ValidationResult.Success());

  /// <inheritdoc/>
  public FlowIO<ProvisionResult> Provision() =>
    FlowIO.Lift(() =>
    {
      server.ProvisionCalls++;
      if (server.FailProvisioning)
        throw new InvalidOperationException("permission denied to create schema");
      var result = server.Namespaces.ContainsKey(schema)
        ? ProvisionResult.NothingCreated
        : ProvisionResult.CreatedNamespace(server.Create(schema).ToString());
      return server.Tables.ContainsKey($"{schema}.{table}")
        ? result
        : result.WithTables(
          [new ProvisionedTable(Table!, server.CreateTable(schema, table).ToString())]
        );
    });

  /// <inheritdoc/>
  public FlowIO<string?> IdentifyNamespace() =>
    FlowIO.Lift(() => server.Namespaces.TryGetValue(schema, out var id) ? id.ToString() : null);

  /// <inheritdoc/>
  public FlowIO<IReadOnlyList<StorageObject>> ListNamespace() =>
    FlowIO.Lift<IReadOnlyList<StorageObject>>(
      () =>
        server
          .TablesIn(schema)
          .Select(k => k[(schema.Length + 1)..])
          .Select(t => new StorageObject(
            FakeSchemaServer.TableKey(schema, t),
            $"table \"{schema}\".\"{t}\""
          ))
          .ToList()
    );

  /// <inheritdoc/>
  public FlowIO<FlowUnit> DropNamespace(string expectedObjectId) =>
    FlowIO.Lift(() =>
    {
      if (!server.Namespaces.TryGetValue(schema, out var id) || id.ToString() != expectedObjectId)
        throw new InvalidOperationException($"schema \"{schema}\" isn't {expectedObjectId}");
      if (server.TablesIn(schema).Any())
        throw new InvalidOperationException($"schema \"{schema}\" isn't empty");
      server.Namespaces.Remove(schema);
      server.Dropped.Add(schema);
      return FlowUnit.Default;
    });

  /// <inheritdoc/>
  public FlowIO<string?> IdentifyTable(StorageTable table) =>
    FlowIO.Lift(
      () => server.Tables.TryGetValue(Reach(table), out var id) ? id.ToString() : (string?)null
    );

  /// <inheritdoc/>
  public FlowIO<FlowUnit> DropTable(StorageTable table, string expectedObjectId) =>
    FlowIO.Lift(() =>
    {
      var key = Reach(table);
      if (!server.Tables.TryGetValue(key, out var id) || id.ToString() != expectedObjectId)
        throw new InvalidOperationException($"{table.Display} isn't {expectedObjectId}");
      server.Tables.Remove(key);
      server.Dropped.Add(key);
      return FlowUnit.Default;
    });

  private static string Reach(StorageTable table) =>
    table.Key == FakeSchemaServer.TableKey(table.Schema!, table.Name)
      ? $"{table.Schema}.{table.Name}"
      : throw new InvalidOperationException($"{table.Display} isn't on this server");
}

/// <summary>A binding over a <see cref="FakeSchemaStore{T}"/>.</summary>
public sealed record FakeSchemaBinding<T>(FakeSchemaServer Server, string Schema, string Table)
  : IBinding<T>
  where T : notnull
{
  /// <inheritdoc/>
  public IReadOnlyList<Flowthru.Data.Quality.ResourceCheck> ResourceChecks => [];

  /// <inheritdoc/>
  public IReadOnlyList<Flowthru.Validation.Runtime.ServiceDependency> ServiceDependencies => [];

  /// <inheritdoc/>
  public Flowthru.Data.Quality.StructuralChecks<T> StructuralChecks =>
    Flowthru.Data.Quality.StructuralChecks<T>.Standard;

  /// <inheritdoc/>
  public BindingTraits Traits => BindingTraits.Default;

  /// <inheritdoc/>
  public string Format => "fake";

  /// <inheritdoc/>
  public IReadOnlyDictionary<string, string> Values { get; } = new Dictionary<string, string>();

  public IReadOnlyList<string> AcceptedKeys => [];

  /// <inheritdoc/>
  public IBinding<T> WithValues(IReadOnlyDictionary<string, string> values) => this;

  /// <inheritdoc/>
  public IStorageAdapter<T> CreateAdapter(BindingContext context) =>
    new FakeSchemaStore<T>(Server, Schema, Table);
}
