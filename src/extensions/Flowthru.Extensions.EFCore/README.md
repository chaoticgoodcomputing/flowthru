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
`flowthru clean` drops the PostgreSQL schemas runs created, checking each one's object ID first.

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
pick the shape. Built-in checks are opt-in: declare `.CheckWriteTarget()` on a table a Flow writes
so pre-flight confirms it's reachable and its columns match the entity, and
`.CheckExists().CheckConformsToSchema()` on a table no Flow writes. Register the factory as a singleton (`AddDbContextFactory` does): the catalog
resolves it once, when it binds the item.

`UseEFCore()` is the opt-in scheduler gate that serializes concurrent writes to a single-writer
database (e.g. SQLite) when running at `Parallelism > 1`; reads and pooled-server writes stay
parallel.

A step's save runs inside a transaction when the item has `AfterWrite` checks, such as a
`.WithSave(…, WriteMode.Merge)` upsert. The checks read the merged rows inside that transaction,
and a failure rolls the write back. The previous rows stay in place, unchanged. Outputs over one
SQLite file share the transaction. A custom save must not begin a transaction of its own. A
context with a retrying execution strategy, or a non-relational provider, saves directly instead:
a failed write stays in the table, marked invalid.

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
