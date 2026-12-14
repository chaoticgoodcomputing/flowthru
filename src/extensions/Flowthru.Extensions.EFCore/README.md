# Flowthru.Extensions.EFCore

Read and write Flowthru Catalog Items against a relational database through an EF Core
`DbContext`. Declare an Item as an EF Core table, a single-row entity, or a deferred query,
point it at your `DbContext`, and a Flow loads typed rows from — and saves typed rows to —
the database with the same one-line declaration any other Item uses.

[![coverage](https://codecov.io/gh/chaoticgoodcomputing/flowthru/branch/main/graph/badge.svg?component=flowthru_extensions_efcore)](https://codecov.io/gh/chaoticgoodcomputing/flowthru)

## Mental model

This bridges your EF Core `DbContext` into the Catalog. Bring everything you already know —
`DbSet<T>` per table, an entity type with a key, `IDbContextFactory<TContext>` for a fresh
context per operation, LINQ `Include`/`Where`/`OrderBy` for shaping a read. The Item is just a
named handle on a table: the read is your `DbContext` query, the write is a save you can
customize. Three shapes match the SQL you mean — `EFCoreTable` (multi-row, eager),
`EFCoreEntity` (single row), and `EFCoreQuery` (multi-row, deferred — the step decides when to
materialise).

A run creates what an item writes when it is missing: the table, the tables its foreign keys
reference and, on PostgreSQL, its schema. It only adds, never on `--dry-run`, and never drops;
`flowthru clean` drops the tables runs created on PostgreSQL and SQLite, then each PostgreSQL
schema runs created once it is empty, checking each one's object ID first. A table no run created
is never dropped.

## Install

```bash
dotnet add package Flowthru.Extensions.EFCore
```

Register your `DbContext` factory, then declare an EF Core-backed Item in your Catalog:

```csharp
// Host wiring — a fresh DbContext per Load/Save is the idiomatic concurrent pattern.
services.AddDbContextFactory<SpaceflightsDbContext>(options =>
    options.UseSqlite($"Data Source={dbPath}"));

services.AddFlowthru(b =>
{
    // The catalog takes no factory: each item names its context type in its
    // binding, and the factory is resolved from DI when the item binds.
    b.RegisterCatalog<Catalog>();

    // Optional pre-flight hook: builds the model offline, so a misconfigured
    // entity fails even a Hermetic smoke test. (Each EF Core item already
    // checks that its database is reachable at pre-flight.)
    b.VerifyEFCoreConfiguration<SpaceflightsDbContext>();
});

// In the Catalog — a multi-row table, ordered on read:
public IItem<IEnumerable<ModelInputTableSchema>> ModelInputTable =>
    Declare(Item.Of<IEnumerable<ModelInputTableSchema>>("ModelInputTable")
        .Bind(b => b.Using<SpaceflightsDbContext>()
            .EFCoreTable()
            .WithQuery(q => q.OrderBy(r => r.ShuttleId))));
```

`b.Using<TContext>()` names the context; `.EFCoreTable()`, `.EFCoreEntity()` and `.EFCoreQuery()`
pick the shape. Every item checks it exists before a run that reads it; the other built-in checks
are opt-in: declare `.CheckWriteTarget()` on a table a Flow writes so pre-flight confirms it's
reachable and its columns match the entity, and `.CheckConformsToSchema()` on a table no Flow writes. Register the factory as a singleton (`AddDbContextFactory` does): the catalog
resolves it once, when it binds the item.

An EF Core item has no fingerprint unless its binding names a timestamp column,
`EFCoreTable().WithFingerprintColumn(e => e.UpdatedAt)` (as on `EFCoreQuery()`, `EFCoreEntity()`
and `NpgsqlTable()`). With one, the cache plan reuses the steps that read the item while its row
count and that column's latest value are unchanged.

An item declared `.Transient()` has its rows deleted after a run that succeeds; the table stays. A
`.WithSave(…)` names what the save does to the stored rows (`WriteMode.Append`, `WriteMode.Merge`),
or takes an `EFCoreSave<TContext, T>` that carries it. For large writes, `.WithBulkSave(…)`
replaces the save with a bulk one (see [Bulk saves](#bulk-saves)).

`UseEFCore()` is the opt-in scheduler gate that serializes concurrent writes to a single-writer
database (e.g. SQLite) when running at `Parallelism > 1`; reads and pooled-server writes stay
parallel.

A step's save runs inside a transaction when the item has `AfterWrite` checks, such as a
`.WithSave(…, WriteMode.Merge)` upsert. The checks read the merged rows inside that transaction,
and a failure rolls the write back. The previous rows stay in place, unchanged. Outputs over one
SQLite file share the transaction. A custom save must not begin a transaction of its own. A
context with a retrying execution strategy, or a non-relational provider, saves directly instead:
a failed write stays in the table, marked invalid.

SQLite admits one writer at a time, so a step may stage all of its writes into one SQLite file or
none. A step that stages some (items with `AfterWrite` checks) and writes others directly (items
without, or a context that can't stage) fails pre-flight with
`FT3025`. PostgreSQL and other pooled servers take the mix.

## Bulk saves

A step that writes tens of thousands of rows spends most of its time in EF Core's change tracker.
`.WithBulkSave(…)` on an `EFCoreTable()` or `EFCoreQuery()` binding skips it: the rows go to the
database with the provider's bulk path (binary `COPY` on PostgreSQL, `SqlBulkCopy` on SQL Server,
multi-row `INSERT`s on SQLite), all in one transaction, through
[linq2db.EntityFrameworkCore](https://github.com/linq2db/linq2db) (MIT) over the context's own
connection.

```csharp
public IItem<IEnumerable<Order>> Orders =>
    Declare(Item.Of<IEnumerable<Order>>("Orders")
        .Bind(b => b.Using<ShopDbContext>()
            .EFCoreTable()
            .WithBulkSave(BulkSave.InsertOrUpdate, new BulkSaveOptions { BatchSize = 5000 })));
```

| `BulkSave` | Does | Write mode | SQLite | PostgreSQL | SQL Server |
|---|---|---|---|---|---|
| `Insert` | Appends the rows | `Append` | yes | yes | yes |
| `TruncateAndInsert` | Empties the table, then inserts | `Overwrite` | yes | yes | yes |
| `InsertOrUpdate` | Upserts by primary key (`MERGE`) | `Merge` | no | 15 or later | yes |
| `InsertOrUpdateOrDelete` | Upserts, and deletes the rows the input doesn't have | `Overwrite` | no | 17 or later | yes |

The two that match rows copy the input into a temporary table and run one `MERGE` from it. The
binding reports the save's write mode, so `Auto` checks also run after an `Insert` or an
`InsertOrUpdate`. `BulkSaveOptions` tunes the write: `BatchSize` (2000 rows a round trip),
`TimeoutSeconds`, and `KeepIdentity`. Without `KeepIdentity`, the database numbers the rows of a
key it generates on add (an `int` key by EF Core's convention); set it, or configure the key
`.ValueGeneratedNever()`, to write the rows' own keys. On PostgreSQL the key's identity sequence
doesn't move past the keys written that way.

A bulk save the item can't run fails pre-flight, never partway through a write:

- **`FTEF3001`**, when the item binds, at every depth: the provider isn't SQLite, PostgreSQL or
  SQL Server (or isn't relational, like the in-memory provider); the save matches rows on SQLite,
  which has no `MERGE`; or the entity has a member the bulk copy can't write (an owned collection,
  an owned type stored as JSON or in a table of its own, a complex property, or an owned type that
  may be null and has non-nullable value properties). Owned types stored in the entity's own table
  (`OwnsOne`) are written.
- **`FTEF3002`**, in the database's pre-flight resource check (`Shallow` depth and deeper): the
  server is too old for the save's `MERGE`. A `Hermetic` run doesn't connect, so on an old server
  the `MERGE` fails when the step writes and its transaction rolls back.
- **`FTEF3003`**, at every depth, whichever environment is selected: an item bound per environment
  (`.Bind((env, b) => env switch { … })`) whose `EFCoreTable()` and `EFCoreQuery()` bindings don't
  all declare the same `BulkSave`, or all none. Pre-flight evaluates every environment's binding,
  not only the selected one, without building it, so an environment whose context the host doesn't
  register is still judged. Only bindings that can declare a bulk save take part: an environment
  bound to `NpgsqlTable()` (which writes with `COPY` and has no `MERGE` to vary) or to another
  medium (a CSV file, memory) doesn't count, so SQLite with a bulk save in development and an
  Npgsql table in production passes. Only the mode
  is compared: `BulkSaveOptions` may differ per environment. That includes `KeepIdentity`, which
  decides whether the rows' own keys are written, so an item that sets it in one environment and
  not another writes different keys there.

A bulk save writes the rows' properties without EF Core: interceptors, value generators that run in
.NET, and shadow properties the database doesn't fill are skipped.

For a stream larger than memory, `BulkSink.Insert<T, TContext>(factory, options)` is the sink end of
`flow.AddBulkLoad(source.AsStream(), sink)`: one bulk copy per batch inside one transaction, which
commits when the stream ends and rolls back if it fails partway.

## Flowthru's state in the database

Flowthru keeps two documents of its own: the recorded metadata (invalid-item marks, the schemas
runs created) and the cache manifest. Instead of files beside the project, they can be rows of
one table in the database your catalogs already use. Map the table in your context, one line in
`OnModelCreating`:

```csharp
protected override void OnModelCreating(ModelBuilder modelBuilder)
{
    // … your entities …
    modelBuilder.AddFlowthruState();
}
```

and bind each document to a row of it, with any file format before it:

```csharp
services.AddFlowthru(b =>
{
    b.UseRecordedMetadataStorage(m => m.Json().Using<SalesDbContext>().EFCoreDocument("metadata"));
    b.UseCacheStorage(c => c.Json().Using<SalesDbContext>().EFCoreDocument("cache"));
});
```

`AddFlowthruState(schema: …, table: …)` names where the table lives (`flowthru_state` in the
model's default schema otherwise). Its columns are `Key` (the primary key), `Content` (the
document's text) and `Version` (a concurrency token). Flowthru never opens a context of its own:
each document reads and writes through the context factory you registered.

- **The state lock is a sibling row.** A run, `flowthru check`, `migrate --apply` and
  `clean --apply` take the recorded metadata's state lock, kept in the row keyed
  `<key>.lock`. Creating it is an `INSERT` the primary key lets only one writer win; replacing it
  is an `UPDATE` at the version the writer read, which a writer holding a stale version loses. The
  lock is its own row so its renewals never contend with the document's saves.
- **Who creates the table.** A context without migrations gets it from Flowthru, created the
  first time an operation takes the state lock (never by a plan or a dry run). A PostgreSQL schema
  other than `public` that Flowthru created for it, and the table itself, are recorded like any
  other, and `flowthru clean --apply` drops them last, after everything whose records the table
  holds, and only when it holds no record of something clean keeps. A context whose
  migrations create the table owns it: Flowthru never creates or drops it, so add a migration
  (`dotnet ef migrations add AddFlowthruState`) and apply it.
- **Refused before the run** (FT3034): a context whose model doesn't map the table, one whose
  migrations don't create it, and one on the EF Core InMemory provider, which keeps nothing once
  the process ends.

## Staged tables

Declare a table `.Staged()` to have a step's rows audited before the table's readers see them
([write-audit-publish](https://github.com/chaoticgoodcomputing/flowthru/blob/main/docs/guides/write-audit-publish.md)).
The item derives its staging table: the same table, through the same context type, in another
place in the same database.

```csharp
public IItem<IEnumerable<Order>> Orders =>
    Declare(Item.Of<IEnumerable<Order>>("Orders")
        .CheckEach(o => o.Amount >= 0, label: "amounts should not be negative", at: CheckAt.AfterWrite)
        .Staged()
        .Bind(b => b.Using<SalesDbContext>().EFCoreTable()));
```

- A table in schema `sales` stages in `sales_staging`; a table in no schema the model names
  stages in `staging`. `.WithStagingSchema("audit")` names the schema instead (configuration key
  `StagingSchema`).
- On SQLite, which has no schemas, `orders` stages in the table `orders_staging` in the same
  database.
- A provider without tables (the in-memory provider) can't derive one: give the staging binding
  yourself with `.Staged(b => …)`.

A run creates the staging schema and table, records each it created, and
`flowthru clean --apply` drops the table, then the schema once it is empty. The staging table has the table's columns and keys but none of
its foreign keys, so a child can be audited before its parents are published; the keys are
enforced on publish. On PostgreSQL and SQLite the publish is one `DELETE` plus
`INSERT … SELECT` inside the database, in a transaction; other relational providers copy the rows
through .NET. A failed audit leaves the staging table's rows for inspection, marked invalid.

The staging context is your context type, built over your factory's options with its model moved
to the staging table. It needs a constructor that takes `DbContextOptions<TContext>`, and options
that don't replace `IModelCustomizer` or `IModelCacheKeyFactory`; otherwise the item fails when it
binds, saying so.

## Collection properties

An item schema's read-only collections (FT1005) map like this:

- `IReadOnlyList<T>` of a primitive is stored as a JSON column and round-trips.
- `IReadOnlyList<Record>` round-trips when the record is owned: `OwnsMany(e => e.Children, b => b.ToJson())`
  (or `OwnsMany` to a table). Leave the property without a `= []` initializer (mark it `required`),
  because EF Core adds loaded rows to the initial collection.
- A navigation to a related entity (a nested record with its own key) is rejected when the item
  binds unless the item's query `Include`s it, since the load would otherwise drop it silently.
- `ImmutableArray<T>` is rejected when the item binds: EF Core can't track or load it. Use
  `IReadOnlyList<T>`. EF Core itself rejects `IReadOnlyDictionary<TKey, TValue>` when it builds the model.
