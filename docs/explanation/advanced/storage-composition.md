---
title: Storage Adapter Architecture
description: Flowthru's storage layer factors *where* data lives, *how* it's serialized, and *what* container holds it into three composable layers, with capabilities and constraints unified through a trait system.
---

Flowthru's storage layer uses a three-layer composition pattern that separates *where* data lives, *how* it's serialized, and *what* container holds it. Storage capabilities and constraints propagate through this composition via a unified trait system.

## The Problem with Monolithic Adapters

Traditional data frameworks often have dedicated adapters for each combination:

- `CsvFileEnumerableReader`
- `CsvFileDataViewReader`
- `ParquetFileEnumerableReader`
- `ParquetFileDataViewReader`
- `JsonMemoryEnumerableReader`
- ...

With 3 storage locations, 4 formats, and 3 container types, you need 36 separate implementations. Each new format or container multiplies the work. Worse, capabilities like "read-only" or "streaming" must be duplicated across all implementations.

## The Composition Solution

Flowthru factors these concerns into three independent layers:

```
Medium (WHERE)    →    Format (HOW)       →    Container (WHAT)
File/Memory/Net        CSV/JSON/Parquet        IEnumerable/T
```

Each layer has a small interface:

- **`IStorageMedium`**: Provides read/write streams. Declares capabilities like persistence and network requirements.
- **`IFormatSerializer<TRow>`**: Converts between streams and row sequences. Declares capabilities like streaming support and write support.
- **`IStorageAdapter<T>`**: Combines medium and format (container is implicit in the type parameter). Merges capability traits from both layers.

The `ComposedStorageAdapter` combines medium and format:

```csharp
var adapter = new ComposedStorageAdapter<IEnumerable<Company>, Company>(
    medium: new FileStorageMedium("data.csv"),
    format: new CsvFormatSerializer<Company>()
);
```

## Storage Traits: Can It Be Read, Can It Be Written

Each live layer says two things about itself through a `StorageTraits` property:

```csharp
public record StorageTraits
{
    public bool CanRead { get; init; } = true;
    public bool CanWrite { get; init; } = true;
}
```

Both default to `true`, so most layers set nothing. A layer narrows them: an HTTP medium can't be written, and Excel's format has no writer.

```csharp
public class ExcelFormatSerializer<TRow> : IFormatRowReader<TRow>
{
    public StorageTraits Traits => new() { CanWrite = false };
    // … DeserializeRows
}
```

`ComposedStorageAdapter` combines them: it can be read when its medium can, and written when its medium can and its format has a writer that writes.

Everything else a store can do is not a trait. Persistence, streaming, bulk transfer, staging, deletion: each is a [capability interface](#item-level-constraints-and-opt-ins) a binding's format or medium half implements, which a Catalog Developer asks for with an opt-in and the compiler checks on every environment's binding. A format that genuinely reads row by row implements `IFormatStreamReader<TRow>`; `FT1201` reports one that buffers its whole input anyway.

## Item-Level Constraints and Opt-ins

Traits describe whether an adapter can be read and written. They don't decide what an item may do: an item's constraints and opt-ins are declared on its builder chain, alongside `.Check(…)` and `.Bind(…)`, and checked against the declaration, not against the adapter the selected environment built.

```csharp
public IItem<IEnumerable<Company>> Companies =>
  Declare(
    Item.Of<IEnumerable<Company>>("Companies")
      .ReadOnly()
      .Bind(b => b.Csv().OnLocal(LocalRoot.Data).At("data/companies.csv"))
  );
```

There are two kinds:

- **Constraints** (`.ReadOnly()`, `.WriteOnly()`, `.MaxWriters(n)`, `.MaxReaders(n)`) say how flows may use the item. Any binding satisfies them. The analyzers report a step that writes a read-only item (`FT1102`) or reads a write-only one (`FT1415`), and hermetic pre-flight reports what the analyzers can't see (`FT3010`). At run time a read-only item refuses `Save` and withholds its bulk-import and streaming-sink write paths, a write-only item refuses `Load`, and a ceiling lowers the capacity the scheduler sees for the item's backing service.
- **Opt-ins** (`.Persistent()`, `.Streamable()` and the other capability opt-ins) say what every binding must provide. They are types, not traits: a binding's medium half implements `IPersistentMedium`, say, and the compiler rejects a `Bind` arm whose binding doesn't. An item has a capability only through its opt-in: a bulk transfer's streaming rung uses the source's `.Streamable()` and the target's `.StreamingSink()`, its native rung the source's `.BulkExportable()` and the target's `.BulkImportable()`, and `.Transient()` deletes through the delete its binding builds, never through what the live adapter happens to implement.

## Multiplicative Flexibility

With M mediums and F formats, you get M × F combinations from only M + F implementations:

| Mediums | Formats | Monolithic | Composed |
| ------- | ------- | ---------- | -------- |
| 2       | 3       | 6          | 5        |
| 3       | 4       | 12         | 7        |
| 4       | 5       | 20         | 9        |

Adding a new format (e.g., Avro) requires one implementation that immediately works with all existing mediums. The trait system propagates capabilities automatically.

## Design Philosophy

This architecture reflects three core principles:

### 1. Composition Over Inheritance

Rather than a deep class hierarchy of storage adapters, Flowthru uses composition to combine orthogonal concerns. Each layer is independently testable and reusable.

### 2. Fail-Fast Validation

An item's constraints surface at build time where the analyzers can see them, and at hermetic pre-flight otherwise, not at step execution. If a flow tries to write to a read-only item, it fails *before* processing any data.

### 3. Explicit Over Implicit

Capabilities are declared explicitly via traits, not inferred from interface implementations or discovered at runtime. The available operations are visible at the type level.

## Migration from Marker Interfaces

Previous versions used marker interfaces (`ISeedable`, `IReadOnly`, `IStreamable<T>`). These had several problems:

- **Not composable**: Couldn't express "read-only + network-dependent"
- **Not queryable**: Couldn't check capabilities before attempting operations
- **Not fail-fast**: Wrote to read-only adapter failed at save time, not at construction

The trait system solves all three:

- **Composable**: Eight independent boolean flags
- **Queryable**: `adapter.Traits.CanWrite` checked before operation
- **Fail-fast**: an item's constraints (`.ReadOnly()`, …) are checked at build time and hermetic pre-flight

The old interfaces remain as `[Obsolete]` for backward compatibility but have no effect on pipeline behavior.

## Where This Lives in Code

The storage architecture is implemented in:

- `src/core/Flowthru/Data/Capabilities/StorageTraits.cs` — the trait record
- `src/core/Flowthru/Data/Storage/ComposedStorageAdapter.cs` — trait merging logic
- `src/core/Flowthru/Data/Item.cs` — `Constrain()` with ratchet validation
- `src/core/Flowthru/Data/Storage/Medium/` — medium implementations with traits
- `src/core/Flowthru/Data/Storage/Format/` — format serializers with traits

Format bindings (`.Bind(b => b.Csv())`) construct composed adapters with sensible defaults. Extension authors creating custom adapters should declare traits that accurately reflect their capabilities.

