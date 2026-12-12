---
status: accepted
contexts:
  - /src/core
  - /src/extensions
exemplars:
  - /src/core/Flowthru.Core/Data/Catalog/IStorageMediumFactory.cs
  - /src/extensions/Flowthru.Extensions.AWS.S3/Data/Catalog/S3Medium.cs
  - /src/extensions/Flowthru.Extensions.Http/Data/Catalog/HttpMedium.cs
---

# A remote location is a typed medium, built by a factory keyed by its type

*(2026-12-11: moved here from Core's ADR directory, where it was number 0021, because Core and the extensions decide it together. Core leaves that number unused.)*

[core 0020](/src/core/docs/adr/0020-binding-capabilities.md) split a file binding into a format half and a medium half, and made `AtPath` local only. It left remote files on a stopgap: `AtUri("s3://…")`, a `UriMedium` whose scheme the host's storage-medium resolver dispatched to whichever `IStorageMediumProvider` claimed it. That medium could promise no capability, because its type didn't say what store it reached.

## Decided

- **Each remote store is its own medium record, typed in the builder.** The medium package adds an entry method on every file format, and the location's parts are named: `b.Csv().OnS3(bucket).At(key)`, `b.Csv().OnHttp(baseUri).At(path)`. `FileFormat.On(medium)` is the join the entry methods call. The record carries its capabilities as interfaces: an S3 object is writable and byte-addressable but can't stage; an HTTP resource is read-only.
- **Each medium binds its own configuration keys.** S3 binds `Bucket` and `Key`, Http binds `BaseUri` and `Path`, under `Flowthru:Catalog:<Label>`. Only a medium that opts in (Core's `LocalMedium`) has its path resolved against the data root.
- **The live medium comes from a factory keyed by the medium's type.** `IStorageMediumFactory<TMedium>` builds the `IStorageMedium` for one description. The package registers it in its `UseX()`; the medium's `CreateMedium` requires it from the host's services and, when it's missing, fails naming the item and the registration to add. The factory holds what the description mustn't: clients, gateways, caches, concurrency caps.
- **The scheme resolver is gone.** `IStorageMediumProvider`, `IStorageMediumResolver`, `StorageMediumResolver` (and its ambient scope), `BindingContext.Resolver`, the catalog's resolver constructors, `UriMedium` and `AtUri` are deleted. The direct item factories (`ItemFactory.Enumerable.Csv(…)`, `.Json(…)`) open local paths and `file://` URIs only, and reject any other scheme with the medium method to use instead. This replaces 0020's "direct item factories keep parsing schemes".
- **Variants of one store stay one medium.** Http's on-disk download cache is host configuration (`HttpOptions.Cache`): the factory builds the cached medium when it's set. The description doesn't change, so neither do its capabilities.

## Considered options

- **Keep the resolver and add typed media beside it.** Rejected: two ways to name the same location, and the untyped one promises nothing, so every capability check has a hole.
- **A factory keyed by URI scheme.** Rejected: it is the resolver again; the scheme is a string, so the compiler can't connect a location to what it can do.
- **The medium record builds its live medium itself, from services it looks up.** That is what it does, through the factory. The factory is the seam a host replaces (a test `HttpClient`, the offline S3 gateway) without a different description.
- **A cached-HTTP medium record.** Rejected: caching changes how bytes are fetched, not what the item can do, so it doesn't earn a type.

## Consequences

- **Catalog developer:** a remote file is `.OnS3(…).At(…)` or `.OnHttp(…).At(…)`. Its bucket, key, base URI and path are configurable like a local path. The host must call `UseS3()` or `UseHttp()`, and a missing call fails naming the item.
- **Extension developer:** a new remote medium is a `Medium<TSelf>` record with its capability interfaces, an entry method on `FileFormat<T, TFormat>`, and a factory registered by its `UseX()`.
- **Core developer:** Core knows no remote scheme. A document Core reads raw (the cache manifest, recorded metadata) is read through its item's own medium.

## Amendment (2026-12-11)

The direct item factories this record kept for local paths (`ItemFactory.Enumerable.Csv(…)`, `.Json(…)` and the rest) are retired. Every item is declared in a catalog and binds its file with `AtPath(…)` or a medium's own method, so `AtPath`'s refusal of a scheme is now the only local-path rule.
