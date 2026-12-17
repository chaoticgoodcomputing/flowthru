---
name: flowthru-http
description: Deep skill for the Flowthru HTTP medium extension — reading Catalog Items from `http://`/`https://` URLs in a Flowthru (.NET) pipeline. Use when an Item's source is a remote web URL, or when a raw dataset lives at a URL instead of on disk. Pairs with the umbrella `flowthru` skill.
metadata:
  flowthru:
    extension: Flowthru.Extensions.Http
    surface: medium
    capability: Read any-format Item from a web server (`.OnHttp(baseUri).At(path)`) — a remote read medium with conditional-GET caching; format is untouched.
    register: b.UseHttp(…)
---

# flowthru-http

Adds the **HTTP(S) medium** to every file format. Medium is one axis of a Catalog Item (format × medium × container — see the `flowthru` umbrella skill's `catalog-developers.md`): it decides *where bytes live*, not how they serialize. This package adds one new place — a web endpoint — so **any** format extension (Csv, Parquet, Json, Xml, …) can read from a remote URL with no change to the Item's format declaration.

**Mental model:** an HTTP-backed Item is a remote *read* source. Bring the mental model of fetching a file over the web — a GET returns bytes, with an optional `User-Agent`, a timeout, and conditional-GET caching so a large file isn't re-downloaded every run. The format code never learns it's talking to HTTP, and this medium never learns the bytes are CSV; the binding joins them.

**Target it by binding the format to a resource.** Nothing else changes: `.Bind(b => b.Csv().OnHttp("https://…/").At("data.csv"))` reads and maps to your `[FlowthruSchema]` exactly as a local file would. `AtPath` stays local and rejects an `https://` path. The base URI and path are configurable under `Flowthru:Catalog:<Label>` as `BaseUri` and `Path`, and are never under a local root.

## Register

```bash
dotnet add package Flowthru.Extensions.Http
```

Enable the medium inside `AddFlowthru`. It binds from the `Flowthru:Http` config section; override code-first via the `UseHttp(http => …)` overload (below, tuning the on-disk conditional-GET cache):

<!-- flowthru:snippet:docs:register-http:start -->
```csharp
flowthru.UseHttp(http =>
{
  http.Cache = new Flowthru.Data.Storage.Http.HttpCacheOptions
  {
    Directory = Path.Combine(dataPath, ".http-cache"),
    MaxAge = TimeSpan.FromHours(24),
  };
});
```
_(source: [`RetailDataSplitFlow/Program.cs`](https://github.com/chaoticgoodcomputing/flowthru/blob/main/examples/advanced/RetailDataSplitFlow/src/RetailDataSplitFlow/Program.cs))_
<!-- flowthru:snippet:docs:register-http:end -->

An Item bound to HTTP without `UseHttp()` fails pre-flight naming it.

## Use it

Bind the Item's format as usual and name the resource under its base URI:

<!-- flowthru:snippet:docs:item-http:start -->
```csharp
/// <summary>
/// Full online-retail dataset fetched over HTTP. The host connects with
/// <c>UseHttp</c> in <c>Program.cs</c>, which also caches the download.
/// </summary>
public IItem<IEnumerable<RetailTransactionSchema>> RetailTransactionsRaw =>
  Declare(
    Item.Of<IEnumerable<RetailTransactionSchema>>("RetailTransactionsRaw")
      .CheckConformsToSchema()
      .CheckEach(
        condition: t => int.TryParse(t.Quantity, CultureInfo.InvariantCulture, out _),
        label: "quantity should be a whole number"
      )
      .CheckEach(
        condition: t => DateTime.TryParse(t.InvoiceDate, CultureInfo.InvariantCulture, out _),
        label: "invoice date should be a date"
      )
      .CheckEach(
        condition: t => decimal.TryParse(t.UnitPrice, CultureInfo.InvariantCulture, out _),
        label: "unit price should be a number"
      )
      // A quarter of the rows are guest sales, which have no customer.
      .CheckEach(
        condition: t =>
          string.IsNullOrWhiteSpace(t.CustomerID)
          || double.TryParse(t.CustomerID, CultureInfo.InvariantCulture, out _),
        label: "customer id should be a number or blank"
      )
      .Bind(b =>
        b.Csv()
          .OnHttp(
            "https://raw.githubusercontent.com/databricks/Spark-The-Definitive-Guide/refs/heads/master/data/retail-data/all/"
          )
          .At("online-retail-dataset.csv")
      )
  );
```
_(source: [`RetailDataSplitFlow/CoreCatalog.Raw.cs`](https://github.com/chaoticgoodcomputing/flowthru/blob/main/examples/advanced/RetailDataSplitFlow/src/RetailDataSplitFlow/Catalogs/_01_Raw/CoreCatalog.Raw.cs))_
<!-- flowthru:snippet:docs:item-http:end -->

## Notes

- **Read-only medium.** HTTP is a fetch source; it has no write path, so an Item that opts into `.Staged()` (a derived staging item) or `.StreamingSink()` can't bind it (a compile error at the declaration). It streams when its format does (`.Streamable()`). Use it for the raw/ingest edge — a URL an external producer publishes — and write outputs to a local or S3 medium (see `flowthru-s3`).
- **Conditional-GET caching.** Set `http.Cache` (`Directory` + `MaxAge`) so an unchanged file isn't re-downloaded every run — essential for a large dataset. Without a cache, every run re-fetches.
- **Config knobs:** `Timeout` and `UserAgent` on the `UseHttp(http => …)` overload, or the `Flowthru:Http` config section. `MaxConcurrentRequestsPerHost` is the opt-in throttle for a rate-limited endpoint; HTTP reads are parallel-safe and unbounded by default.
- **Format is orthogonal.** `.Csv()`, `.Parquet()`, `.Json()`, `.Xml()` all work over HTTP with the identical declaration — swap the format axis freely without touching the medium.
