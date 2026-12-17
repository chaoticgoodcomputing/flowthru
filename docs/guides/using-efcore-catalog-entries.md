---
title: Using EFCore Catalog Entries
description: Move some or all of a Flowthru pipeline's catalog entries from file-based storage (CSV, JSON, Parquet) to a relational database via the Flowthru.Extensions.EFCore package.
---

This guide is for teams who already have a working Flowthru pipeline backed by file-based catalog entries (CSV, JSON, Parquet) and want to move some or all entries to a relational database. You should be comfortable with Entity Framework Core at a conceptual level — DbContext, `OnModelCreating`, and `IDbContextFactory`.

## Install the extension

```bash
dotnet add package Flowthru.Extensions.EFCore
```

This package adds EF Core bindings to `.Bind(…)`: `b.Using<TContext>().EFCoreTable()`, `.EFCoreEntity()` and `.EFCoreQuery()`.

## What your schemas need

FlowthruSchemas work as EF entities without modification. The only requirement EF adds is a primary key — EF cannot infer one by convention from `record` types, so you must declare it explicitly in `OnModelCreating`.

```csharp
// Catalogs/_02_Intermediate/Schemas/PreprocessedCompany.cs
[FlowthruSchema]
public partial record PreprocessedCompany
{
    public required int Id { get; init; }
    public required string Name { get; init; }
    public required double Rating { get; init; }
}
```

No new attributes on the schema. The key configuration goes in the DbContext, not on the type.

## Create a DbContext

```csharp
public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<PreprocessedCompany>().HasKey(e => e.Id);
        // Add HasKey() for each entity type you plan to use as a catalog entry
    }
}
```

The adapter calls `context.Set<T>()` directly, so explicit `DbSet<T>` properties are optional. They're useful for testing or querying from your own code, but the Flowthru adapter doesn't require them.

## Register the factory in DI

Always register `IDbContextFactory<TContext>` — not `AddDbContext`. Flowthru executes nodes concurrently, and `IDbContextFactory` is EFCore's answer to that: each operation gets a fresh, isolated context. The catalog is a singleton and resolves the factory once, when it binds the item, so the factory must be a singleton too (`AddDbContextFactory` registers it as one).

```csharp
// Program.cs
services.AddDbContextFactory<AppDbContext>(opts =>
    opts.UseNpgsql(connectionString)
    // or: opts.UseSqlite("Data Source=pipeline.db")
    // or: opts.UseSqlServer(connectionString)
);
```

## Register the catalog

The catalog doesn't take the factory. Each EF Core item names its context type in its binding, and Flowthru resolves `IDbContextFactory<TContext>` from DI when the catalog binds the item. Create the database schema in `Program.cs`, before the flows run:

```csharp
// Catalogs/Catalog.cs
public partial class Catalog : CatalogAbstract { }
```

```csharp
// Program.cs
services.AddFlowthru(flowthru =>
{
    flowthru.BindRoot(LocalRoot.Data, Path.Combine(basePath, "Data"));
    flowthru.RegisterCatalog<Catalog>();
    // …register flows
});

// Create the database schema on first run.
// For production pipelines, use migrations instead of EnsureCreated.
using (var provider = services.BuildServiceProvider())
using (var ctx = provider.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContext())
{
    ctx.Database.EnsureCreated();
}
```

## Create catalog entries

Bind the item with `b.Using<TContext>()` followed by the shape you want. `EFCoreTable()` reads every row eagerly:

```csharp
// Catalogs/_02_Intermediate/Catalog.Intermediate.cs
using Flowthru.Data.Catalog;

public partial class Catalog
{
    public IItem<IEnumerable<PreprocessedCompany>> PreprocessedCompanies =>
        Declare(Item.Of<IEnumerable<PreprocessedCompany>>("PreprocessedCompanies")
            .Bind(b => b.Using<AppDbContext>().EFCoreTable()));
}
```

`Using<AppDbContext>()` carries the concrete context type through to save delegates — no casting inside callbacks. Use `EFCoreQuery()` instead when the step should receive a deferred `DbQuery<T>` and decide when to read.

## Single-entity entries

For tables that store exactly one row — a trained model, a configuration record, aggregated metrics — use `EFCoreEntity()`. The adapter enforces exactly one row during pre-flight validation and throws if the table is empty or has multiple rows.

```csharp
// Catalogs/_06_Models/Catalog.Models.cs
public partial class Catalog
{
    public IItem<TrainedModel> Regressor =>
        Declare(Item.Of<TrainedModel>("Regressor")
            .Bind(b => b.Using<AppDbContext>().EFCoreEntity()));
}
```

See [AllowEmpty](#optional-tables) below if the entry may legitimately be empty on first run.

## Customizing the load query

`.WithQuery(…)` receives the raw `IQueryable<T>` before the adapter executes it. Use it for ordering, filtering, or loading navigation properties:

```csharp
// Order for deterministic output
.Bind(b => b.Using<AppDbContext>().EFCoreTable().WithQuery(q => q.OrderBy(s => s.Id)))

// Load with a navigation property
.Bind(b => b.Using<AppDbContext>().EFCoreTable()
    .WithQuery(q => q.Include(p => p.Address).AsNoTracking()))

// Filter to a subset
.Bind(b => b.Using<AppDbContext>().EFCoreTable().WithQuery(q => q.Where(r => r.IsActive)))
```

The query customizer is purely for shaping the query — you don't call `ToListAsync()` yourself; the adapter handles execution. Every read goes through it: loading, `Exists`, counts, the pre-flight probes and the fingerprint all see the same rows. A filter that matches no row reads as an item that doesn't exist.

### A filtered entry is read-only

An EF Core save replaces the whole table. An entry that filters (`Where`, `Take`, `Skip`, `IgnoreQueryFilters`, anything beyond ordering, `Include` and tracking options like `AsNoTracking`) reads a subset of the rows, so saving through it would delete the rows the filter hides. Flowthru therefore treats a filtered entry as read-only:

- A step that writes it fails pre-flight with [FT3013](/docs/diagnostics/FT3013.md), naming the entry and the step, before anything touches the table.
- With validation off, the save fails as an error value and writes nothing.
- A bulk transfer can't write it either. A transfer *from* a filtered `NpgsqlTable()` entry streams the filtered rows instead of copying the whole table, so it takes the streaming rung, and an in-place transfer from it (`AddBulkTransfer(source.InPlace(), target.InPlace())`) fails pre-flight.

An entry that only orders rows or loads navigation properties still reads the whole table, so steps can write it as usual. When the flow itself writes the table, keep the entry unfiltered and filter in the reading step: Flowthru orders steps by entry, so a step that reads a second, filtered entry over the same table wouldn't wait for the step that writes it.

### Global query filters

A global query filter (`HasQueryFilter` in the `DbContext`) is different: it doesn't make the entry read-only. The default save deletes only the rows the filter shows and adds the new ones, so the rows the filter hides survive, and loads and saves see the same rows. An `NpgsqlTable()` entry follows the same rule:

- A bulk transfer *from* it takes the streaming rung (and an in-place transfer from it fails pre-flight), because a `COPY` of the table would carry the hidden rows.
- A `Replace` bulk transfer *into* it deletes the visible rows through EF Core instead of truncating the table, on either rung, so the hidden rows survive.

Mind what you write: a row the filter hides once it's saved (a soft-deleted row, say) disappears from the next load.

## Custom save strategies

The default save strategy is `RemoveRange` + `AddRange` (full replace semantics, matching file-based adapters). Override it with `.WithSave(…)` when you need something different:

```csharp
// Upsert instead of replace
.Bind(b => b.Using<AppDbContext>().EFCoreTable()
    .WithSave(async (ctx, data, ct) =>
    {
        foreach (var company in data)
        {
            var existing = await ctx.Set<Company>().FindAsync(new object[] { company.Id }, ct);
            if (existing is null)
                ctx.Set<Company>().Add(company);
            else
                ctx.Entry(existing).CurrentValues.SetValues(company);
        }
        await ctx.SaveChangesAsync(ct);
    }, WriteMode.Merge))
```

The second argument says what the save does to the rows already stored: `WriteMode.Overwrite` (the default) replaces them, `WriteMode.Append` adds to them and `WriteMode.Merge` upserts. A save that appends or merges stores something other than what the step returned, so the entry's `Auto` checks also run after the write. A save built elsewhere can carry its mode with it as an `EFCoreSave<TContext, T>`, which `.WithSave(save)` takes alone:

```csharp
public static readonly EFCoreSave<AppDbContext, IEnumerable<Company>> UpsertCompanies =
    new(async (ctx, data, ct) => { /* … */ }, WriteMode.Merge);

.Bind(b => b.Using<AppDbContext>().EFCoreTable().WithSave(UpsertCompanies))
```

For provider-specific strategies (for example, PostgreSQL `TRUNCATE CASCADE`), extract the delegate into a static helper class so the catalog stays readable and the strategy is testable in isolation:

```csharp
// Catalogs/Storage/MyProjectSaveFuncs.cs
internal static class MyProjectSaveFuncs
{
    public static async Task ReplaceCompanies(
        AppDbContext ctx,
        IEnumerable<Company> data,
        CancellationToken ct)
    {
        await ctx.Database.ExecuteSqlRawAsync("TRUNCATE TABLE companies", ct);
        await ctx.Set<Company>().AddRangeAsync(data, ct);
        await ctx.SaveChangesAsync(ct);
    }
}

// In your catalog entry:
.Bind(b => b.Using<AppDbContext>().EFCoreTable().WithSave(MyProjectSaveFuncs.ReplaceCompanies))
```

To add a wrapper around the default save (e.g., logging or metrics), reference `EFCoreStorageAdapter<T>.DefaultSave` directly:

```csharp
.WithSave(async (ctx, data, ct) =>
{
    Console.WriteLine($"Saving {data.Count()} records");
    await EFCoreStorageAdapter<Company>.DefaultSave(ctx, data, ct);
})
```

## Bulk saves

When an entry is written tens of thousands of rows at a time, the change tracker is most of the cost. `.WithBulkSave(…)` replaces the save with the provider's bulk path, in one transaction:

```csharp
.Bind(b => b.Using<AppDbContext>().EFCoreTable().WithBulkSave(BulkSave.InsertOrUpdate))
```

`BulkSave.Insert` appends, `TruncateAndInsert` replaces the table, `InsertOrUpdate` upserts by primary key and `InsertOrUpdateOrDelete` also deletes the rows the input doesn't have; the entry reports the matching write mode. SQLite runs only the first two, and PostgreSQL needs version 15 for `InsertOrUpdate` and 17 for `InsertOrUpdateOrDelete`. A bulk save the database can't run fails pre-flight (`FTEF3001`, `FTEF3002`) instead of partway through a write. An item bound per environment declares the same bulk save on its `EFCoreTable()` or `EFCoreQuery()` binding in every environment that has one, or none in any (`FTEF3003`); an environment bound to `NpgsqlTable()` doesn't count. The [extension's README](/src/extensions/Flowthru.Extensions.EFCore/README.md#bulk-saves) covers the options and what a bulk save skips.

## Read-only entries

Declare source or reference tables `.ReadOnly()`, so a step that writes one fails the build (or pre-flight, where the build can't see the declaration) before any data moves. See [Constraining Catalog Entries](constraining-catalog-entries.md).

## Optional tables

By default, an empty table fails pre-flight validation. The adapter expects each catalog entry to have data before the pipeline runs. For tables that are legitimately empty on first run — audit logs, optional output tables, or incremental pipelines — add `.AllowEmpty()`:

```csharp
public IItem<IEnumerable<AuditEvent>> AuditEvents =>
    Declare(Item.Of<IEnumerable<AuditEvent>>("AuditEvents")
        .Bind(b => b.Using<AppDbContext>().EFCoreTable().AllowEmpty()));
```

`EFCoreEntity()` supports it too: without `.AllowEmpty()`, an empty table is a validation failure. Configuration can also set it per item, as `Flowthru:Catalog:AuditEvents:AllowEmpty`.

## Cacheable tables

An EF Core entry has no fingerprint by default, so the cache plan can't tell whether its table changed, and the steps that read it always run. Name a timestamp column with `.WithFingerprintColumn(…)` on any EF Core entry (`EFCoreTable()`, `EFCoreQuery()`, `EFCoreEntity()` or `NpgsqlTable()`):

```csharp
public IItem<IEnumerable<Order>> Orders =>
    Declare(Item.Of<IEnumerable<Order>>("Orders")
        .Bind(b => b.Using<AppDbContext>().EFCoreTable().WithFingerprintColumn(o => o.UpdatedAt)));
```

Pre-flight then fingerprints the table by its row count and the column's latest value, read through the entry's `WithQuery` and the entity's global query filters, and the cache plan reuses the steps that read it while both are unchanged. Rows a filter hides don't change the fingerprint. An edit that changes neither, such as an update that doesn't touch the column, goes unseen, so pick a column every write sets. The column must be a `DateTime` or `DateTime?` property, named by a simple selector (`o => o.UpdatedAt`). Every kind of entry computes it with the same query, `EFCoreFingerprint.ComputeAsync`, which a custom EF Core binding can use too.

## Transient tables

Declare an intermediate table `.Transient()` (before `.Bind`) and Flowthru deletes its rows after a run that succeeds, keeping them when the run fails so they can be inspected. The table stays: the model and its migrations own it.

```csharp
public IItem<IEnumerable<Order>> MatchedOrders =>
    Declare(Item.Of<IEnumerable<Order>>("MatchedOrders")
        .Transient()
        .Bind(b => b.Using<AppDbContext>().EFCoreTable()));
```

The delete is one `DELETE` of the entity's rows, so the entity's global query filters apply and rows they hide survive, as they survive a save. An entry whose `WithQuery` filters the table can't be cleared, because the delete would remove rows it doesn't show; a flow that writes one fails pre-flight with [FT3023](/docs/diagnostics/FT3023.md).

## Schema initialization

`EnsureCreated()` is the simplest way to initialize the database for non-production pipelines. For production, use EF migrations:

```csharp
// Development / starter pattern: EnsureCreated at startup
using var ctx = sp.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContext();
ctx.Database.EnsureCreated();

// Production pattern: run migrations at startup before catalog is resolved
using var ctx = sp.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContext();
await ctx.Database.MigrateAsync();
```

For non-EF schema setup (e.g., PostgreSQL `CREATE SCHEMA IF NOT EXISTS`), handle this in `Program.cs` before the flows run — the catalog holds no connections, so it should only see a schema that already exists.
