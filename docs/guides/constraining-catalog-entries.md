---
title: Constraining Catalog Entries
description: Declare what a catalog item may do — read-only, write-only, a capped number of concurrent readers or writers, persistent storage only — so the build or pre-flight catches a flow that breaks the rule before any data moves.
---

Declare what a catalog item may do on its declaration: `.ReadOnly()`, `.WriteOnly()`, `.MaxWriters(n)` or `.MaxReaders(n)`. A step that breaks a constraint fails the build where the analyzers can see it, and hermetic pre-flight where they can't, so a flow that writes a read-only item fails before any step runs.

To require something of the storage itself, such as that it persists, declare an opt-in like `.Persistent()`. The compiler then checks every binding the item can have.

## When to Use Constraints

Use constraints when:

- **Data is read-only**: raw inputs, external APIs, reference data, or archived datasets that no flow should modify.
- **Data is write-only**: an export or an audit sink that no flow should read back.
- **Access must be serialized**: a store that tolerates one writer, or a few readers, at a time.
- **Storage must persist**: an item whose data has to outlive the run in every environment (an opt-in, not a constraint; see below).
- **Documentation**: make an implicit rule explicit for other developers.

Constraints don't manage permissions outside Flowthru. If a catalog item points at a production database you must never write to, still give Flowthru's connection read-only credentials. A constraint catches a flow that tries a forbidden operation, so it fails before the run instead of halfway through it.

## Basic Usage

A constraint sits on the item's builder chain, next to `.Check(…)` and `.Bind(…)`:

```csharp
public partial class Catalog : CatalogAbstract
{
    public IItem<IEnumerable<Company>> Companies =>
        Declare(Item.Of<IEnumerable<Company>>("Companies")
            .ReadOnly()
            .Bind(b => b.Csv().OnLocal(LocalRoot.Data).At("_01_Raw/companies.csv")));
}
```

This item is a raw input: no step may write it. The order of `.ReadOnly()`, `.Check` and `.Bind` doesn't matter, and the declared item keeps its identity and its checks.

## What a Constraint Does

A constraint is a fact about the item, not about its storage. Any binding satisfies it, so nothing is asked of the binding. It has three effects:

1. **The build checks the flows' use of the item.** A step whose `outputs:` names an item declared `.ReadOnly()` is error [FT1102](/docs/diagnostics/FT1102.md), and a step whose `inputs:` names one declared `.WriteOnly()` is error [FT1415](/docs/diagnostics/FT1415.md). The analyzers read the declaration from source in the same project, or from what Flowthru records on the catalog's assembly when the catalog is in another project.
2. **Hermetic pre-flight checks what the build couldn't see.** A declaration the analyzers can't read (an anchor built by a helper method, say) is checked from the declared item before any I/O. A step that breaks a constraint fails with [FT3010](/docs/diagnostics/FT3010.md).
3. **The item enforces it at run time.** A `.ReadOnly()` item refuses `Save` with `RuntimeError.ConstraintViolated` and withholds its bulk-import and streaming-sink write paths. A `.WriteOnly()` item refuses `Load`. `.MaxWriters(n)` and `.MaxReaders(n)` lower the capacity the scheduler sees for the item's backing service, so steps that use it serialize.

A ceiling only ever lowers: `.MaxWriters(4)` over a store that allows one writer still allows one. Two ceilings of the same kind keep the lower. An item can't be both `.ReadOnly()` and `.WriteOnly()`; declaring both throws when the catalog is built.

## Common Scenarios

### Read-Only Data Sources

```csharp
// Reference data shared across projects
public IItem<IEnumerable<Country>> Countries =>
    Declare(Item.Of<IEnumerable<Country>>("Countries")
        .ReadOnly()
        .Bind(b => b.Csv().OnLocal(LocalRoot.Data).At("reference/countries.csv")));

// A production table read for reporting
public IItem<IEnumerable<SalesRecord>> ProductionSales =>
    Declare(Item.Of<IEnumerable<SalesRecord>>("ProductionSales")
        .ReadOnly()
        .Bind(b => b.Using<SalesDbContext>().EFCoreTable()));
```

A read-only item is never written, so a check on it can't ask for `CheckAt.BeforeWrite` or `CheckAt.AfterWrite` ([FT1403](/docs/diagnostics/FT1403.md)).

### Serialized Access

Cap concurrent writers to a store that tolerates only one, or readers to a source that throttles:

```csharp
public IItem<IEnumerable<AuditLog>> AuditLog =>
    Declare(Item.Of<IEnumerable<AuditLog>>("AuditLog")
        .MaxWriters(1)
        .Bind(b => b.Using<AuditDbContext>().EFCoreTable()));

public IItem<IEnumerable<Customer>> Customers =>
    Declare(Item.Of<IEnumerable<Customer>>("Customers")
        .ReadOnly()
        .MaxReaders(4)
        .Bind(b => b.Csv().OnLocal(LocalRoot.Data).At("data/customers.csv")));
```

### Requiring Persistent Storage

`.Persistent()` is an opt-in, like `.Streamable()`. It goes before `.Bind`, and the compiler checks that every binding persists. An environment that binds the item to memory fails the build on that `Bind` arm:

```csharp
public IItem<IEnumerable<Event>> Events =>
    Declare(Item.Of<IEnumerable<Event>>("Events")
        .Persistent()
        .Bind((env, b) => env switch
        {
            Deployment.Development => b.Json().OnLocal(LocalRoot.Data).At("events.json"),
            Deployment.Production => b.Using<EventsDbContext>().EFCoreTable(),
        }));
```

Files, directories, S3 objects, HTTP resources, EF Core tables and Google Sheets persist. Memory and configuration don't.

## Available Constraints and Opt-ins

| Declaration        | Kind        | Meaning                                                    | Checked                                 |
| ------------------ | ----------- | ---------------------------------------------------------- | --------------------------------------- |
| `.ReadOnly()`      | constraint  | No step may write the item                                 | Build (FT1102), pre-flight (FT3010), run |
| `.WriteOnly()`     | constraint  | No step may read the item                                  | Build (FT1415), pre-flight (FT3010), run |
| `.MaxWriters(n)`   | constraint  | At most `n` steps write the item's store at once           | The scheduler                           |
| `.MaxReaders(n)`   | constraint  | At most `n` steps read the item's store at once            | The scheduler                           |
| `.Persistent()`    | opt-in      | Every binding persists its data past the run               | Build (every `Bind` arm)                |
| `.Streamable()`    | opt-in      | Every binding can stream the item's rows                   | Build (every `Bind` arm)                |

The other opt-ins (`.StreamingSink()`, `.Staged()`, `.ByteAddressable()`, `.BulkExportable()`, `.BulkImportable()`) work the same way as `.Streamable()`: see [FT1414](/docs/diagnostics/FT1414.md).

## See Also

- **[Storage Adapter Architecture](/docs/explanation/advanced/storage-composition.md)**: how traits propagate through storage layers (contributor documentation)
- **[Slicing Flows](slicing-pipelines.md)**: execute subsets of your Flow for testing
