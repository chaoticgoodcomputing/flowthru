---
title: Constraining Catalog Entries
description: Declare what a catalog item may do — read-only, write-only, a capped number of concurrent writers — so pre-flight catches a flow that breaks the rule before any data moves.
---

Declare what a catalog item may do with `.Constrain(…)` on its declaration. Hermetic pre-flight checks the constraint against the item's binding and against how the flows use the item, so a flow that writes a read-only item fails before any step runs.

## When to Use Constraints

Use constraints when:

- **Data is read-only**: raw inputs, external APIs, reference data, or archived datasets that no flow should modify.
- **Writes must be serialized**: a store that tolerates one writer at a time.
- **Documentation**: make an implicit rule explicit for other developers.

Constraints don't manage permissions outside Flowthru. If a catalog item points at a production database you must never write to, still give Flowthru's connection read-only credentials. A constraint catches a flow that tries an impossible or forbidden operation, so it fails at pre-flight instead of halfway through a run.

## Basic Usage

`.Constrain(…)` sits on the item's builder chain, next to `.Check(…)` and `.Bind(…)`. It takes the binding's traits and returns the traits the item requires:

```csharp
public partial class Catalog : CatalogAbstract
{
    public IItem<IEnumerable<Company>> Companies =>
        Declare(Item.Of<IEnumerable<Company>>("Companies")
            .Constrain(t => t with { CanWrite = false })
            .Bind(b => b.Csv().AtPath("_01_Raw/companies.csv")));
}
```

This item is a raw input: no step may write it. The order of `.Constrain`, `.Check` and `.Bind` doesn't matter, and the declared item keeps its identity and its checks.

## What a Constraint Does

A constraint is a requirement on the binding, not a wrapper around the storage. It has three effects:

1. **Hermetic pre-flight checks the flows' use of the item.** A step that writes an item constrained to `CanWrite = false`, or reads one constrained to `CanRead = false`, fails pre-flight with `FT3010` (`ConstraintUnsatisfied`).
2. **Hermetic pre-flight checks the binding.** A constraint that raises a trait above what the selected environment's binding provides, such as `CanStream = true` over a CSV file or `IsPersistent = true` over memory, is a requirement that binding can't meet, and fails with `FT3010`.
3. **The item enforces it at run time.** A `CanWrite = false` item refuses `Save` with `RuntimeError.ConstraintViolated` and withholds its bulk-import and streaming-sink write paths; a `CanRead = false` item refuses `Load`. Lowering `WriteCapacity` or `ReadCapacity` lowers the capacity the scheduler sees for the item's backing service, so steps that use it serialize.

Lowering a trait (`CanWrite = false`, `WriteCapacity = 1`) always satisfies the binding. Raising one is a requirement the binding must meet.

## Common Constraint Scenarios

### Read-Only Data Sources

```csharp
// Reference data shared across projects
public IItem<IEnumerable<Country>> Countries =>
    Declare(Item.Of<IEnumerable<Country>>("Countries")
        .Constrain(t => t with { CanWrite = false })
        .Bind(b => b.Csv().AtPath("reference/countries.csv")));

// A production table read for reporting
public IItem<IEnumerable<SalesRecord>> ProductionSales =>
    Declare(Item.Of<IEnumerable<SalesRecord>>("ProductionSales")
        .Constrain(t => t with { CanWrite = false })
        .Bind(b => b.Using<SalesDbContext>().EFCoreTable()));
```

### Serialized Writes

Cap concurrent writers to a store that tolerates only one:

```csharp
public IItem<IEnumerable<AuditLog>> AuditLog =>
    Declare(Item.Of<IEnumerable<AuditLog>>("AuditLog")
        .Constrain(t => t with { WriteCapacity = 1 })
        .Bind(b => b.Using<AuditDbContext>().EFCoreTable()));
```

### Requiring a Capability

Require a trait the binding must provide. If an environment binds the item to storage without it, pre-flight fails in that environment:

```csharp
public IItem<IEnumerable<Event>> Events =>
    Declare(Item.Of<IEnumerable<Event>>("Events")
        .Constrain(t => t with { IsPersistent = true })
        .Bind((env, b) => env switch
        {
            Deployment.Development => b.Json().AtPath("events.json"),
            Deployment.Production => b.Using<EventsDbContext>().EFCoreTable(),
        }));
```

## Multiple Constraints

Set several traits in one call, or chain calls; successive `.Constrain` calls compose in declaration order:

```csharp
public IItem<IEnumerable<Customer>> Customers =>
    Declare(Item.Of<IEnumerable<Customer>>("Customers")
        .Constrain(t => t with { CanWrite = false })
        .Constrain(t => t with { ReadCapacity = 4 })
        .Bind(b => b.Csv().AtPath("data/customers.csv")));
```

## Available Traits

| Property          | Default        | Meaning                                                       |
| ----------------- | -------------- | ------------------------------------------------------------- |
| `CanRead`         | `true`         | Supports Load operations                                      |
| `CanWrite`        | `true`         | Supports Save operations                                      |
| `IsPersistent`    | `true`         | Data survives process restart                                 |
| `CanStream`       | `false`        | Supports lazy streaming (memory-efficient for large datasets) |
| `CanAppend`       | `false`        | Supports appending without overwriting                        |
| `IsTransactional` | `false`        | Supports rollback on error                                    |
| `WriteCapacity`   | `int.MaxValue` | How many steps may write the backing store at once            |
| `ReadCapacity`    | `int.MaxValue` | How many steps may read the backing store at once             |

The defaults are **filesystem-file** semantics, the common case for local data pipelines. Each binding reports the traits of its storage; a constraint maps those to the traits the item requires.

## See Also

- **[Storage Adapter Architecture](/docs/explanation/advanced/storage-composition.md)**: how traits propagate through storage layers (contributor documentation)
- **[Slicing Flows](slicing-pipelines.md)**: execute subsets of your Flow for testing
