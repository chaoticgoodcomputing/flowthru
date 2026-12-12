---
name: flowthru-s3
description: Deep skill for the Flowthru AWS S3 medium extension — reading and writing Catalog Items against S3 objects (`.OnS3(bucket).At(key)`) in a Flowthru (.NET) pipeline. Use when an Item's source or destination is an S3 (or S3-compatible — MinIO, R2, LocalStack) object. Pairs with the umbrella `flowthru` skill.
metadata:
  flowthru:
    extension: Flowthru.Extensions.AWS.S3
    surface: medium
    capability: Read/write any-format Item against an S3 object (`.OnS3(bucket).At(key)`) — a remote object medium with atomic writes and a pre-flight write-probe; format is untouched.
    register: b.UseS3(…) / b.UseLocalS3(…)
---

# flowthru-s3

Adds the **S3 medium** to every file format. Medium is one axis of a Catalog Item (format × medium × container — see the `flowthru` umbrella skill's `catalog-developers.md`): it decides *where bytes live*, not how they serialize. This package adds one new place — an S3 object store — so **any** format extension (Csv, Parquet, Json, Xml, …) reads and writes over S3 with no change to the Item's format declaration. Adding S3 is purely additive.

**Mental model:** an S3-backed Item is a remote object you read from and write to. The format code never learns it's talking to S3, and S3 never learns the bytes are Parquet; the binding joins them.

**Target it by binding the format to an object.** Nothing else changes: `.Bind(b => b.Parquet().OnS3("my-bucket").At("raw/orders.parquet"))` round-trips to your `[FlowthruSchema]` exactly as a local file would. `AtPath` stays local and rejects an `s3://` path. The bucket and key are configurable under `Flowthru:Catalog:<Label>` as `Bucket` and `Key`. An object can be written and is byte-addressable (`.ByteAddressable()`). For write-audit-publish declare `.Staged()`: the staging item is the same name under `.staging/` beside the object (`raw/.staging/orders.parquet`), published in place by a server-side copy that then deletes the staging object. Give the staging item explicitly (`.Staged(b => b.Parquet().OnS3("staging").At(…))`) to stage anywhere else.

## Register

```bash
dotnet add package Flowthru.Extensions.AWS.S3
```

Enable the medium inside `AddFlowthru`; an Item bound to S3 without it fails pre-flight naming `UseS3()`:

```csharp
services.AddFlowthru(b =>
{
    b.UseS3();                       // credentials via the standard AWS chain
    b.RegisterCatalog<Catalog>();
});

// In the Catalog — any file format, on an object in a bucket:
public IItem<IEnumerable<Order>> Orders =>
    Declare(Item.Of<IEnumerable<Order>>("Orders")
        .Bind(b => b.Csv().OnS3("my-bucket").At("raw/orders.csv")));
```
_(source: [Flowthru.Extensions.AWS.S3 README](https://github.com/chaoticgoodcomputing/flowthru/blob/main/src/extensions/Flowthru.Extensions.AWS.S3/README.md))_

Configure a region or an S3-compatible endpoint code-first via `UseS3(s3 => …)`, or the `Flowthru:S3` config section (`Region`, `ServiceUrl`, `ForcePathStyle`, `Timeout`):

```csharp
b.UseS3(s3 =>
{
    s3.Region = "us-west-2";
    s3.ServiceUrl = "http://localhost:9000";  // MinIO / LocalStack
    s3.ForcePathStyle = true;
});
```
_(source: [Flowthru.Extensions.AWS.S3 README](https://github.com/chaoticgoodcomputing/flowthru/blob/main/src/extensions/Flowthru.Extensions.AWS.S3/README.md))_

## Local development — no AWS account

`UseLocalS3` swaps in a shipped file-backed stub: a fully offline stand-in for S3, no account, credentials, or network. Same medium, same Flow — only the gateway changes, so it's also the swap point that lets tests run offline. Each object lands at `{root}/{bucket}/{key}`, an inspectable directory tree.

```csharp
b.UseLocalS3("/tmp/s3-stub");   // .OnS3("demo").At("out.json") → /tmp/s3-stub/demo/out.json
```

## Notes

- **Credentials — the extension holds none of its own.** `UseS3()` builds its client with no explicit credentials, so the AWS SDK resolves them through its standard chain — env vars (`AWS_ACCESS_KEY_ID`/`AWS_SECRET_ACCESS_KEY`/`AWS_SESSION_TOKEN`), the shared profile (`~/.aws/credentials`), or an ECS/EC2 instance role. On the ordinary read/write path the SDK client uses them internally and Flowthru never touches them. The one exception is the limited case where a consumer reaches the object *natively* — with its own S3 client, to read the bytes without round-tripping them through Flowthru — and so must be handed credentials to authenticate itself. There the gateway resolves them from the same chain, per call, into Core's access handoff; the material is minted on demand, never persisted to the catalog or DAG, never written to disk, and scrubbed from error text.
- **Pre-flight write-probe.** On an Item that declares `.CheckWriteTarget()` (the built-in check "write target should be reachable"; built-ins are opt-in), `ProbeWriteTarget()` PUTs and deletes a zero-byte sentinel beside the target key, so a missing bucket or denied `s3:PutObject` fails at **pre-flight** with a `WriteAccessDenied` diagnostic, not mid-run. (It briefly creates an object, which can fire bucket notifications — same trade-off the filesystem sentinel probe makes.)
- **Atomic writes.** `WriteStream` is a single object PUT, all-or-nothing at the object level; a failed write never leaves a partial object.
- **Caching.** S3-backed Items are fingerprintable via the object ETag (one HEAD request, no body transfer), so they participate in Flowthru's cache plan.
- **S3-compatible stores.** `ServiceUrl` + `ForcePathStyle` targets MinIO, LocalStack, Cloudflare R2, or any S3-API endpoint. AWS SDK v4 sends request checksums by default; some older S3-compatible servers reject them — upgrade the server or pin a compatible SDK if you hit checksum errors (AWS itself is unaffected).
- **Format is orthogonal.** `.Csv()`, `.Parquet()`, `.Json()`, `.Xml()` all work over S3 with the identical declaration — swap the format axis freely without touching the medium.
