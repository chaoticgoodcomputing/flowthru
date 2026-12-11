# Flowthru.Extensions.Http

Read Flowthru Catalog Items from `http://` and `https://` URLs. This package adds an HTTP
medium to every file format, so **any** format extension (Csv, Parquet, Json, Xml, …) can read
from a remote endpoint with no change — an Item targets HTTP by binding its format to a resource,
`b.Csv().OnHttp(baseUri).At(path)`, and the typed mapping to your schema happens exactly as it
would for a local file.

[![coverage](https://codecov.io/gh/chaoticgoodcomputing/flowthru/branch/main/graph/badge.svg?component=flowthru_extensions_http)](https://codecov.io/gh/chaoticgoodcomputing/flowthru)

## Mental model

Storage in Flowthru is three independent axes: **format** (how bytes serialize) × **medium**
(where bytes live) × **container** (the in-memory shape). This package adds one medium — an HTTP
endpoint. It does not know about CSV or Parquet, and they do not know about HTTP; the binding
joins them. Bring your mental model of fetching a file over the web: a GET
returns bytes, an optional `User-Agent`, a timeout, and conditional-GET caching so a large file
isn't re-downloaded on every run. An HTTP-backed Item is a remote read source.

## Install

```bash
dotnet add package Flowthru.Extensions.Http
```

Register the medium, then bind any file format to a resource with `.OnHttp(baseUri).At(path)`:

```csharp
services.AddFlowthru(b =>
{
    b.UseHttp();                     // bound from the Flowthru:Http config section
    b.RegisterCatalog<Catalog>();
});

// In the Catalog — the resource's path under a base URI:
public IItem<IEnumerable<RetailTransactionSchema>> RetailTransactionsRaw =>
    Declare(Item.Of<IEnumerable<RetailTransactionSchema>>("RetailTransactionsRaw")
        .Bind(b => b.Csv().OnHttp("https://example.com/data/").At("online-retail-dataset.csv")));
```

`AtPath` stays local: it rejects an `https://` path and points you here. The resource is never
joined to the data root, and configuration can repoint it per item under
`Flowthru:Catalog:<Label>` as `BaseUri` (a mirror, a staging server) and `Path`. A resource is
read-only: an item bound to it can be read and streamed, but not written or staged.

To supply your own `HttpClient` (a test handler, a configured client), register a
`HttpMediumFactory` as the `IStorageMediumFactory<HttpMedium>` before `UseHttp()`.

## Configuration

Bound from the `Flowthru:Http` section, or overridden code-first via `UseHttp(http => …)`.
On-disk conditional-GET caching avoids re-downloading an unchanged file on every run:

```csharp
b.UseHttp(http =>
{
    http.Timeout = TimeSpan.FromMinutes(15);
    http.UserAgent = "MyOrg-Pipeline/2.0";
    http.Cache = new HttpCacheOptions
    {
        Directory = "/var/cache/flowthru",
        MaxAge = TimeSpan.FromHours(24),
    };
});
```

`MaxConcurrentRequestsPerHost` is the opt-in cap for throttling a rate-limited endpoint; HTTP
reads are parallel-safe and unbounded by default.
