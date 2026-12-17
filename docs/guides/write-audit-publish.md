---
title: Auditing Data Before Publishing It
description: Give a catalog item a staging item so a step's output is checked where nobody reads it, and published to the item only when its checks pass.
---

Write-audit-publish (WAP) keeps bad data away from an item's readers. A step's output lands first in the item's **staging item**, the item's checks **audit** it there, and Flowthru **publishes** it to the item only when they pass. When the audit fails, the item keeps its old data and the staging item keeps the new data, so you can look at what went wrong.

## Give an item a staging item

Add `.Staged()` to the item's declaration, before `.Bind`:

```csharp
public IItem<IEnumerable<Order>> Orders =>
    Declare(Item.Of<IEnumerable<Order>>("Orders")
        .CheckEach(o => o.Amount >= 0, label: "amounts should not be negative", at: CheckAt.AfterWrite)
        .Staged()
        .Bind(b => b.Parquet().OnLocal(LocalRoot.Data).At("03_Primary/orders.parquet")));
```

The staging item's binding is derived from the item's own, and each binding decides where its staging goes:

- a local file stages at a file of the same name in a hidden `.staging` directory beside it (`_03_Primary/.staging/orders.parquet`);
- an S3 object stages at an object of the same name under `.staging/` beside it, in the same bucket (`s3://lake/primary/.staging/orders.parquet`); configure another key as `Flowthru:Catalog:Orders.Staging:Key`;
- an EF Core table stages in the same table in another schema of the same database (see [Stage into a database schema](#stage-into-a-database-schema)).

Every environment's binding derives its own, so staging follows the environment with no extra configuration. `.Staged()` doesn't compile for a binding that can't derive a staging binding.

To stage somewhere of your choosing, or for a binding that can't derive one, give the staging binding yourself. It can be any binding of the item's type, in another store or format:

```csharp
Item.Of<IEnumerable<Order>>("Orders")
    .Staged(b => b.Parquet().OnS3("staging-bucket").At("orders.parquet"))
    .Bind(b => b.Parquet().OnS3("warehouse").At("orders.parquet"))
```

Bind the staging item to a binding that overwrites what it holds; one that appends fails pre-flight ([FT3022](/docs/diagnostics/FT3022.md)).

## Write the item as usual

Flows don't change. A step that writes `catalog.Orders` writes `Orders.Staging` instead, and Flowthru adds a step after it, `Publish_Orders`, that publishes the staging item to `Orders`. Steps that read `catalog.Orders` run after the publish.

```csharp
p.AddStep("clean", CleanOrders, catalog.RawOrders, catalog.Orders);
// Runs: clean (writes Orders.Staging) → Publish_Orders (writes Orders)
```

A step that writes several staged items gets one publish step for all of them.

## The audit

The staging item carries the item's checks, at their usual timings. An `AfterWrite` check judges what actually landed in the staging item. When one fails:

- the writing step fails;
- the staging item is marked invalid and keeps its data;
- the publish step doesn't run, so the item keeps its old data;
- any other staging item the step wrote is **discarded**: marked invalid, so it is never published.

A later run refuses to read or publish an invalid staging item until a step rewrites it and its checks pass.

## Read the staging item

`catalog.Orders.Staging()` is the staging item. Read it to inspect what failed, or hand an engine its in-place view when the engine writes the data itself:

```csharp
p.AddDuckDbTransform("join", sql, catalog.Customers.InPlace(), catalog.Orders.Staging().InPlace());
```

Writing a staged item through a view (`catalog.Orders.InPlace()`) is a build error: write its staging item's view instead. `.Staging()` on an item not declared `.Staged()` is a build error too ([FT1414](/docs/diagnostics/FT1414.md)).

## How Flowthru publishes

Pre-flight picks the cheapest way for each item, without reading or writing any data. The run log prints it (`⇪`), the JSON metadata records it on the publish step (`publishes[].rung`), and the Mermaid diagrams label the publish step's edge into the item with it, for a `--dry-run` as for a real run:

| Way | When |
|---|---|
| In place | Both bindings can hand data over without copying it, and the item overwrites: a local file is renamed into place; an S3 object is copied inside the store (a server-side copy, through the same endpoint and credentials) and the staging object deleted. The staging file or object is gone afterwards, so the writing step runs again next time. |
| Native copy | The item's store copies the staging data itself: a table copies its staging table in the same database with one `INSERT … SELECT`. Otherwise, the staging item's binding exports in bulk and the item's imports the same wire format (Postgres `COPY`). |
| Copy | Otherwise: the staging item is read and written to the item, staged in the item's store when it can be. |

Publishing several items publishes them one at a time. If one fails, the items before it keep their new data, the rest keep their old data, and the run log says which published.

## Stage into a database schema

An EF Core table declared `.Staged()` stages in the same table in another schema, through the item's own `DbContext`:

<!-- flowthru:snippet:docs:staged-efcore-item:start -->
```csharp
public IItem<IEnumerable<PreprocessedCompanySchema>> Companies =>
  Declare(
    Item.Of<IEnumerable<PreprocessedCompanySchema>>("ProductionCompanies")
      .CheckWriteTarget()
      .CheckEach(
        condition: c => c.CompanyRating is >= 0m and <= 1m,
        label: "rating should be between 0 and 1",
        at: CheckAt.AfterWrite
      )
      .Staged()
      .Bind(b =>
        b.Using<ProductionDbContext>()
          .EFCoreQuery()
          .WithScope(DbScope.Explicit(LandingCatalog.SharedScope))
      )
  );
```
_(source: [`SpaceflightsStagingSchema/Catalog.Intermediate.Production.cs`](https://github.com/chaoticgoodcomputing/flowthru/blob/main/examples/advanced/SpaceflightsStagingSchema/src/SpaceflightsStagingSchema/Catalogs/_02_Intermediate/Catalog.Intermediate.Production.cs))_
<!-- flowthru:snippet:docs:staged-efcore-item:end -->

The staging table is the item's table, with its columns and keys:

| The item's table is in | It stages in |
|---|---|
| a schema, `public` or `sales` | the schema `public_staging` or `sales_staging` |
| no schema the model names | the schema `staging` |
| a database without schemas (SQLite) | the table `{table}_staging` in the same database |

`.WithStagingSchema("audit")` on the binding stages in a schema you name, and configuration can set it per item as `Flowthru:Catalog:<Label>:StagingSchema`. A provider without tables, like EF Core's in-memory database, can't derive a staging table: give the staging binding yourself.

A staging table has none of its table's foreign keys, so a child can be staged and audited before its parents are published. The keys are enforced when the rows are published into the item's table, inside one transaction.

To stage a table somewhere derivation can't put it, such as another database or a table of another shape, map the entity there with a second `DbContext` and give it as the staging binding: `.Staged(b => b.Using<AuditDbContext>().EFCoreQuery())`. The publish then copies the rows through .NET.

A run creates what the items it writes need and is missing, before pre-flight: the schema, the table, and the tables its foreign keys reference (a staging table has none). It only adds, never drops, alters or empties anything, and a `--dry-run` creates nothing. When it can't create them, pre-flight fails with [FT3024](/docs/diagnostics/FT3024.md).

Each table a run created, and each PostgreSQL schema, is recorded, with its object ID, in the recorded metadata (`.flowthru/metadata.json` by default). No run drops them. To remove what runs created when you're done with it:

```bash
dotnet run --project src/Spaceflights -- clean                # show each recorded table and schema that would be dropped
dotnet run --project src/Spaceflights -- clean --apply        # drop the tables, then each schema left empty
dotnet run --project src/Spaceflights -- clean adopt Orders   # record the existing schema Orders lives in, so clean may drop it once empty
```

`clean` drops a table only if a run created it and its object ID still matches, so one someone recreated under the same name is kept. It drops a schema only if a run created it (or you adopted it), its object ID still matches, and nothing is left in it once those tables are gone: nothing goes with `CASCADE`, so a table no run created survives and keeps its schema. `public` and the system schemas are never recorded. On SQLite the tables runs created are dropped from the file; other providers' tables are created the same way, without an identity `clean` can check, so it never drops them.

## Clear intermediates after a run

`.Transient()` marks an item that only matters during a run. Flowthru clears it after a run that succeeds, and keeps it after a run that fails, so you can inspect it:

```csharp
Item.Of<IEnumerable<Order>>("JoinedOrders")
    .Transient()
    .Bind(b => b.Parquet().OnLocal(LocalRoot.Data).At("02_Intermediate/joined.parquet"))
```

`.Transient()` is an opt-in, so it comes before `.Bind`, and every environment's binding must be able to delete what it stores: the compiler rejects an arm that can't, the way it does for `.Persistent()`. A local file can delete; an in-memory item can't, and needs no clearing. Declared after `.Bind`, it fails the build ([FT1417](/docs/diagnostics/FT1417.md)), and its code fix moves it. If a store that can delete declines to in the selected environment, pre-flight fails ([FT3023](/docs/diagnostics/FT3023.md)).
