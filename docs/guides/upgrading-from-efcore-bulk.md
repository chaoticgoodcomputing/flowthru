---
title: Upgrading from EFCore.Bulk
description: Move the bulk saves and the streaming bulk sink from the retired Flowthru.Extensions.EFCore.Bulk package to the EF Core extension, and what behaves differently.
review: draft
---

`Flowthru.Extensions.EFCore.Bulk` is retired. Its bulk saves and its streaming sink now ship in `Flowthru.Extensions.EFCore`, built on [linq2db.EntityFrameworkCore](https://github.com/linq2db/linq2db) instead of [EFCore.BulkExtensions](https://github.com/borisdj/EFCore.BulkExtensions).

## Why the package was retired

EFCore.BulkExtensions moved to a dual license in January 2024 ("DUAL LICENSE AGREEMENT, Version 1.0"): it is free only under the conditions that agreement sets, and a commercial license otherwise. linq2db.EntityFrameworkCore and linq2db are MIT-licensed, like Flowthru. The bulk saves now run on linq2db, and the EF Core extension depends on it directly, so no separate package is needed.

## Update the packages

Remove the Bulk package. `Flowthru.Extensions.EFCore` brings everything the saves need:

```bash
dotnet remove package Flowthru.Extensions.EFCore.Bulk
dotnet add package Flowthru.Extensions.EFCore
```

Remove `using Flowthru.Extensions.EFCore.Bulk;`. `BulkSave` and `BulkSaveOptions` are in `Flowthru.Data.Catalog`, which a catalog already imports, and `BulkSink` is in `Flowthru.Data.Storage.EFCore`.

## Rewrite each bulk save

A bulk save is a method on the binding now, `.WithBulkSave(…)`, instead of a save handed to `.WithSave(…)`. `BulkSave` is an enum, so the type arguments go: the binding already knows the row type and the context.

| Was | Now |
|---|---|
| `.WithSave(BulkSave.Insert<T, TContext>())` | `.WithBulkSave(BulkSave.Insert)` |
| `.WithSave(BulkSave.TruncateAndInsert<T, TContext>())` | `.WithBulkSave(BulkSave.TruncateAndInsert)` |
| `.WithSave(BulkSave.InsertOrUpdate<T, TContext>())` | `.WithBulkSave(BulkSave.InsertOrUpdate)` |
| `.WithSave(BulkSave.InsertOrUpdateOrDelete<T, TContext>())` | `.WithBulkSave(BulkSave.InsertOrUpdateOrDelete)` |
| `.WithSave(BulkSave.X<T, TContext>(options))` | `.WithBulkSave(BulkSave.X, options)` |
| `BulkSink.Insert<T, TContext>(factory, options)` | unchanged; add `using Flowthru.Data.Storage.EFCore;` |

```csharp
// Before
.Bind(b => b.Using<ShopDbContext>().EFCoreTable()
  .WithSave(BulkSave.InsertOrUpdate<Order, ShopDbContext>(new BulkSaveOptions { BatchSize = 5000 })))

// After
.Bind(b => b.Using<ShopDbContext>().EFCoreTable()
  .WithBulkSave(BulkSave.InsertOrUpdate, new BulkSaveOptions { BatchSize = 5000 }))
```

Each save reports the same write mode as before: `Insert` appends, `InsertOrUpdate` merges, and `TruncateAndInsert` and `InsertOrUpdateOrDelete` overwrite.

A bulk save called directly, outside a binding (`BulkSave.Insert<T, TContext>().Write(db, rows, ct)`), has no replacement: declare the save on the item.

## Options

`BulkSaveOptions` keeps `BatchSize` (still 2000 by default) and `TimeoutSeconds`, and adds `KeepIdentity`. The other options are gone:

| Option | Now |
|---|---|
| `BatchSize` | Unchanged. |
| `TimeoutSeconds` | Unchanged. |
| `PreserveInsertOrder` | Removed. |
| `SetOutputIdentity` | Removed. The rows the step returned aren't updated with the keys the database generated; read the item back if a later step needs them. |
| `UseUnlogged` | Removed. |
| `PropertiesToInclude`, `PropertiesToExclude` | Removed. Every mapped column is written. Use a custom `.WithSave(…)` to write some columns only. |
| `OnProgress` | Removed. |
| (new) `KeepIdentity` | Write the rows' own values into a key the database generates on add. Off by default. |

## What behaves differently

- **SQLite has no upsert.** EFCore.BulkExtensions upserted on SQLite with `INSERT … ON CONFLICT`. linq2db runs `InsertOrUpdate` and `InsertOrUpdateOrDelete` as a SQL `MERGE`, and SQLite has none, so on SQLite those two fail pre-flight with `FTEF3001`. For `InsertOrUpdateOrDelete`, `TruncateAndInsert` leaves the table holding the same rows. For `InsertOrUpdate`, write the upsert as a custom `.WithSave(…, WriteMode.Merge)`, as in [Using EFCore Catalog Entries](/docs/guides/using-efcore-catalog-entries.md#custom-save-strategies).
- **PostgreSQL needs a version with `MERGE`.** `InsertOrUpdate` needs PostgreSQL 15 or later, and `InsertOrUpdateOrDelete` PostgreSQL 17 or later (`WHEN NOT MATCHED BY SOURCE`). An older server fails the database's pre-flight resource check with `FTEF3002`. A `Hermetic` run doesn't connect to the database, so it can't check the version: there the `MERGE` fails when the step writes, and its transaction rolls back.
- **Unsupported combinations fail before the run.** A provider other than SQLite, PostgreSQL or SQL Server, a matching save on SQLite, or an entity member the bulk copy can't write fails the item when it binds (`FTEF3001`), at every pre-flight depth.
- **Generated keys are the database's.** With `KeepIdentity` off (the default), the database numbers the rows of a key it generates on add, which is an `int` key by EF Core's convention. EFCore.BulkExtensions kept the rows' own keys on SQLite. If your rows carry keys of their own, configure the key `.ValueGeneratedNever()`, or set `KeepIdentity = true`. On PostgreSQL, keys written that way don't move the key's identity sequence.
- **Owned types are checked.** Owned types stored in the entity's own table (`OwnsOne`) are written. An owned collection, an owned type stored as JSON or in a table of its own, a complex property, or an owned type that may be null and has non-nullable value properties fails `FTEF3001`: a bulk copy would leave it out, or write a null one as zeros.
- **Truncate on SQLite is `DELETE`.** `TruncateAndInsert` empties a SQLite table with `DELETE FROM`, in or out of a transaction. On PostgreSQL and SQL Server it runs `TRUNCATE TABLE`, which fails on a table other tables' foreign keys reference, as before.
- **SQL Server is untested.** linq2db supports all four saves on SQL Server 2008 and later; Flowthru's tests cover SQLite and PostgreSQL.

## NuGet

`Flowthru.Extensions.EFCore.Bulk` stays on NuGet at its last version and gets no new releases. Pin that version until you've moved to `.WithBulkSave(…)`.
