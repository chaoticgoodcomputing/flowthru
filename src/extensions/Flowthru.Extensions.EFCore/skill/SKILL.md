---
name: flowthru-efcore
description: Deep skill for the Flowthru EFCore extension — backing Catalog Items with a relational database through an EF Core DbContext in a Flowthru (.NET) pipeline. Use when a project reads or writes a SQL database, declares .EFCoreTable/.EFCoreEntity/.EFCoreQuery items, or wires a DbContext into a Flow. Pairs with the umbrella `flowthru` skill.
metadata:
  flowthru:
    extension: Flowthru.Extensions.EFCore
    surface: database
    capability: Back Catalog Items with a relational DB via an EF Core DbContext — as a table, single entity, or deferred query.
    register: AddDbContextFactory(…) + b.UseEFCore()
---

# flowthru-efcore

Bridges an EF Core `DbContext` into the Catalog. Declare an Item as a table, a single-row entity, or a deferred query, point it at your `DbContext`, and a Flow loads typed rows from — and saves typed rows to — the database with the same one-line declaration any other Item uses.

Bring everything you know from EF Core: `DbSet<T>` per table, an entity with a key, `IDbContextFactory<TContext>` for a fresh context per operation, LINQ `Include`/`Where`/`OrderBy` to shape a read. An Item is just a named handle on a table.

## Three item shapes — match the SQL you mean

| Binding | Shape | Use when |
|---------|-------|----------|
| `b.Using<TContext>().EFCoreTable()` | Multi-row, eager | You want all rows (optionally ordered/filtered) materialized. |
| `b.Using<TContext>().EFCoreEntity()` | Single row | The Item is one record. |
| `b.Using<TContext>().EFCoreQuery()` | Multi-row, deferred | The consuming step decides when to materialize. |

## Register

```bash
dotnet add package Flowthru.Extensions.EFCore
```

```csharp
// A fresh DbContext per Load/Save is the idiomatic concurrent pattern.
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
```

## Declare an item

<!-- flowthru:snippet:docs:item-efcore-table:start -->
```csharp
public IItem<IEnumerable<TrainingData>> TrainSplit =>
  Declare(
    Item.Of<IEnumerable<TrainingData>>("XTrain")
      .CheckWriteTarget()
      .Bind(b => b.Using<SpaceflightsDbContext>().EFCoreTable())
  );
```
_(source: [`SpaceflightsEFCore/Catalog.ModelInput.cs`](https://github.com/chaoticgoodcomputing/flowthru/blob/main/examples/starter/SpaceflightsEFCore/Data/_05_ModelInput/Catalog.ModelInput.cs))_
<!-- flowthru:snippet:docs:item-efcore-table:end -->

Add `.WithQuery(q => q.OrderBy(…))` to shape or order the read (a `WithQuery` that filters, such as `Where` or `Take`, makes the item read-only: a step that writes it fails pre-flight with FT3013), `.WithSave(…)` to replace the default save (pass `WriteMode.Append` or `WriteMode.Merge` when it keeps existing rows, so `Auto` checks also run after the write; a `BulkSave.*` or other `EFCoreSave<TContext, T>` carries its own mode), `.AllowEmpty()` for a table that may legitimately be empty, and `.WithFingerprintColumn(e => e.UpdatedAt)` (on any EF Core item) so the cache plan can reuse the steps that read it while its row count and that column's latest value are unchanged (without it the item has no fingerprint and its readers always run). `.Transient()` (before `.Bind`) deletes an intermediate table's rows after a run that succeeds.

"Should exist" runs on every item; the other built-in checks are opt-in. `.CheckWriteTarget()` on a table a Flow writes makes pre-flight confirm the table is reachable and its columns match the entity (the item above declares it). On a table no Flow writes, declare `.CheckConformsToSchema()` to compare the live columns with the entity on a sample of rows.

## Keep Flowthru's state in the database

Map Flowthru's state table in the context (from SpaceflightsStagingSchema):

<!-- flowthru:snippet:docs:add-flowthru-state:start -->
```csharp
modelBuilder.AddFlowthruState();
```
_(source: [`SpaceflightsStagingSchema/ProductionDbContext.cs`](https://github.com/chaoticgoodcomputing/flowthru/blob/main/examples/advanced/SpaceflightsStagingSchema/Data/ProductionDbContext.cs))_
<!-- flowthru:snippet:docs:add-flowthru-state:end -->

then bind the recorded metadata and the cache manifest to rows of it:

<!-- flowthru:snippet:docs:state-in-postgres:start -->
```csharp
flowthru.UseRecordedMetadataStorage(b =>
  b.Json().Using<ProductionDbContext>().EFCoreDocument("metadata")
);
flowthru.UseCacheStorage(b => b.Json().Using<ProductionDbContext>().EFCoreDocument("cache"));
```
_(source: [`SpaceflightsStagingSchema/Program.cs`](https://github.com/chaoticgoodcomputing/flowthru/blob/main/examples/advanced/SpaceflightsStagingSchema/Program.cs))_
<!-- flowthru:snippet:docs:state-in-postgres:end -->

## Notes

- **`b.UseEFCore()`** is the opt-in scheduler gate that serializes concurrent writes to a single-writer database (e.g. SQLite) when running at `Parallelism > 1`. Reads and pooled-server writes stay parallel — add it only when you write to a single-writer DB concurrently.
- **On SQLite, a step stages every write into one file or none.** An item with an `AfterWrite` check stages its write in a transaction, which holds SQLite's only write lock; a step that also writes an item without one (or through a context that can't stage) into the same file fails pre-flight with `FT3025`. Give all of them `AfterWrite` checks or none, split the step, or use separate files. PostgreSQL takes the mix.
- **Register factories as singletons.** The catalog is a singleton and resolves `IDbContextFactory<TContext>` once, when it binds the item. `AddDbContextFactory` registers a singleton; a scoped registration (or `AddDbContext` without a factory) fails scope validation or is captured for the host's lifetime.
- **Runs create missing tables; nothing drops them.** Before a run (not a dry run) writes an item, Flowthru creates its table, the tables its foreign keys reference and, on PostgreSQL, its schema, when they are missing. It never alters or drops. Each table a run created (on PostgreSQL or SQLite, in `public` too) and each PostgreSQL schema it created is recorded, and only `flowthru clean --apply` drops them: the tables, then a schema once it is empty. A table no run created is never dropped. Don't call `EnsureCreated()` just so a run can write; use migrations for schema changes.
- **`.Staged()` derives a staging table.** The same table in `{schema}_staging` (`staging` when the model names no schema, `.WithStagingSchema("…")` to name it), or `{table}_staging` on SQLite. It has no foreign keys; a run creates it and records the table and schema, and `clean` drops them. Publish is a same-database `DELETE` + `INSERT … SELECT` on PostgreSQL and SQLite. The in-memory provider can't derive one: use `.Staged(b => …)`. The context type needs a `DbContextOptions<TContext>` constructor.
- **Flowthru's state can live in the database.** `modelBuilder.AddFlowthruState()` in `OnModelCreating` maps one table (`flowthru_state`: `Key`, `Content`, `Version`); `b.UseRecordedMetadataStorage(m => m.Json().Using<MyDb>().EFCoreDocument("metadata"))` (and `UseCacheStorage` likewise) keeps the document in a row of it, with its state lock in the sibling row `metadata.lock`. A context without migrations gets the table from Flowthru when an operation first takes the state lock; one whose migrations create it owns it. A model without the table, migrations without it, or the InMemory provider are refused before the run (FT3034).
- **Sub-packages:** `Flowthru.Extensions.EFCore.Bulk` (high-throughput bulk saves) and `Flowthru.Extensions.EFCore.Npgsql` (PostgreSQL) build on this — pull `flowthru-efcore-bulk` / `flowthru-efcore-npgsql` if the project uses them.
