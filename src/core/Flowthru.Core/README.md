# Flowthru.Core

The Flowthru engine: Flow building, Step execution, Catalog adapter contracts, pre-flight
validation, smart caching, and hosting. Everything Flowthru does at runtime lives here, and
every format or stack extension (`Flowthru.Extensions.*`) builds on the contracts this
package exposes. Install it directly when you want the engine and intend to choose your own
Catalog adapters; install the `Flowthru` umbrella for a batteries-included setup.

[![coverage](https://codecov.io/gh/chaoticgoodcomputing/flowthru/branch/main/graph/badge.svg?component=flowthru_core)](https://codecov.io/gh/chaoticgoodcomputing/flowthru)

## Install

```bash
dotnet add package Flowthru.Core
```

Register the engine, a Catalog, and your Flows on any `IServiceCollection`:

```csharp
services.AddFlowthru(flowthru =>
{
    flowthru.RegisterCatalog(sp => new Catalog(basePath));
    flowthru
        .RegisterFlow<Catalog>("DataProcessing", DataProcessingFlow.Create)
        .WithDescription("Preprocesses raw inputs into model-ready tables");
});
```

A Catalog declares typed Items; a Flow wires Steps between them. The engine validates the
merged DAG before any Step runs, so a missing producer, a duplicate writer, or a broken type
contract fails at pre-flight rather than mid-run.

## Where Flowthru keeps its own state

Flowthru keeps a cache manifest (which Steps' outputs are current) and recorded metadata
(invalid-item marks and other state no run can regenerate), in `.flowthru/` by default. Each of
`UseCacheStorage` and `UseRecordedMetadataStorage` takes a binding or a catalog item:

```csharp
// The same place in every environment: a binding. A local file names its root,
// which the host binds like any other.
var state = LocalRoot.Named("State");
flowthru.BindRoot(state, "/var/lib/my-flows/state");
flowthru.UseCacheStorage(b => b.Json().OnLocal(state).At("cache.json"));
flowthru.UseRecordedMetadataStorage(b => b.Json().OnLocal(state).At("metadata.json"));

// A different place per environment: items of a small catalog whose Bind switches
// over the environment. A local path sits under the root its binding names.
flowthru.RegisterCatalog<StateCatalog>().SelectEnvironment(environment);
flowthru.UseCacheStorage(sp => sp.GetRequiredService<StateCatalog>().Cache);
flowthru.UseRecordedMetadataStorage(sp => sp.GetRequiredService<StateCatalog>().Metadata);
```

Use the item form when each environment writes its own data, so that one environment's cache
never says another's outputs are current.

Recorded metadata must outlive the run: no run can regenerate it. So its binding overload only
takes a store that persists (a local file, an S3 object, an EF Core document,
`b.Json().Using<MyDb>().EFCoreDocument("metadata")`), and `b.Memory()` is a compile error there.
An item handed to the item overload must be declared `.Persistent()` (FT1419 at build time, FT3033
at pre-flight). The store must also hold a state lock; pre-flight refuses one that can't (FT3031).
The cache manifest can be rebuilt by running again, so it may live in memory.
[SpaceflightsHybridCatalog](https://github.com/chaoticgoodcomputing/flowthru/blob/main/examples/advanced/SpaceflightsHybridCatalog/src/SpaceflightsHybridCatalog/Catalogs/StateCatalog.cs) keeps its
state per environment this way.
