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
        .Bind(b => b.Parquet().AtPath("_03_Primary/orders.parquet")));
```

The staging item's binding is derived from the item's own: a local file stages at a file of the same name in a hidden `.staging` directory beside it (`_03_Primary/.staging/orders.parquet`). Every environment's binding derives its own, so staging follows the environment with no extra configuration. `.Staged()` doesn't compile for a binding that can't derive a staging binding.

To stage somewhere of your choosing, or for a binding that can't derive one, give the staging binding yourself:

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

Pre-flight picks the cheapest way for each item, without reading or writing any data, and the run log prints it:

| Way | When |
|---|---|
| In place | Both bindings can hand data over without copying it, and the item overwrites: a local file is renamed into place. The staging file is gone afterwards, so the writing step runs again next time. |
| Native copy | The staging item's binding exports in bulk and the item's imports the same wire format (Postgres `COPY`). |
| Copy | Otherwise: the staging item is read and written to the item, staged in the item's store when it can be. |

Publishing several items publishes them one at a time. If one fails, the items before it keep their new data, the rest keep their old data, and the run log says which published.

## Clear intermediates after a run

`.Transient()` marks an item that only matters during a run. Flowthru clears it after a run that succeeds, and keeps it after a run that fails, so you can inspect it:

```csharp
Item.Of<IEnumerable<Order>>("JoinedOrders")
    .Transient()
    .Bind(b => b.Parquet().AtPath("_02_Intermediate/joined.parquet"))
```

Its binding must be able to delete what it stores; pre-flight fails when it can't ([FT3023](/docs/diagnostics/FT3023.md)).
