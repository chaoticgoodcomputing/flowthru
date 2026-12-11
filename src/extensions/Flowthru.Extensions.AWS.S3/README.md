# Flowthru.Extensions.AWS.S3

Read and write Flowthru Catalog Items against S3 objects. This package adds an S3
medium to every file format, so **any** format extension (Csv, Parquet, Json, Xml, …)
works over S3 with no change — an Item targets S3 by binding its format to an object,
`b.Csv().OnS3(bucket).At(key)`, nothing more.

[![coverage](https://codecov.io/gh/chaoticgoodcomputing/flowthru/branch/main/graph/badge.svg?component=flowthru_extensions_aws_s3)](https://codecov.io/gh/chaoticgoodcomputing/flowthru)

## Mental model

Storage in Flowthru is three independent axes: **format** (how bytes serialize) ×
**medium** (where bytes live) × **container** (the in-memory shape). This package
adds one medium. It does not know about CSV or Parquet, and CSV/Parquet do not know
about S3 — the binding joins them. Adding S3 is purely additive.

## Install

```bash
dotnet add package Flowthru.Extensions.AWS.S3
```

Register the medium, then bind any file format to an object with `.OnS3(bucket).At(key)`:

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

`AtPath` stays local: it rejects an `s3://` path and points you here. The bucket and key are
configurable like a local path, under `Flowthru:Catalog:<Label>` as `Bucket` and `Key`.
An S3 object can be written and can say where its bytes live (`.ByteAddressable()`, which
DuckDB uses to read it natively). A PUT replaces an object at once, so a write has no hidden
stage of its own. To audit an object before publishing it, declare the item `.Staged()`: its
staging item is the object of the same name under `.staging/` beside it, in the same bucket
(`raw/orders.parquet` stages at `raw/.staging/orders.parquet`; configure another key as
`Flowthru:Catalog:<Label>.Staging:Key`). Flowthru publishes it in place with a server-side
copy into the item's object, then deletes the staging object, so the bytes never leave the
store; that needs `s3:GetObject` on the staging key, `s3:PutObject` on the item's key, and
`s3:DeleteObject` on the staging key. An object above 5 GiB is copied in 512 MiB parts. A staging
item reached through another gateway (another endpoint or account) publishes by reading it and
writing it instead. Give the staging item explicitly to stage anywhere else:
`.Staged(b => b.Parquet().OnS3("staging-bucket").At("orders.parquet"))`.

## Credentials

The extension **holds no credentials of its own**. The AWS-backed gateway builds its
client with no explicit credentials, so the AWS SDK resolves them through its standard
chain — environment variables (`AWS_ACCESS_KEY_ID` / `AWS_SECRET_ACCESS_KEY` /
`AWS_SESSION_TOKEN`), the shared profile (`~/.aws/credentials`), or an ECS/EC2 instance
role.

On the ordinary read/write path the SDK client uses those credentials internally and
Flowthru never touches them. The one exception is the limited case where a consumer
reaches the object **natively** — with its own S3 client, to read the bytes without
round-tripping them through Flowthru — and so must be handed credentials to authenticate
itself. There the gateway resolves them from that same chain, per call, into Core's
access handoff. On that path Flowthru *does* resolve and pass the secret, but the handoff
is minted on demand, never persisted to the catalog or DAG, never written to disk, and
scrubbed from any error text. Flowthru never stores a secret.

## Configuration (`Flowthru:S3`)

| Key | Meaning | Default |
|-----|---------|---------|
| `Region` | AWS region system name (e.g. `us-east-1`) | SDK default chain |
| `ServiceUrl` | Override endpoint for an S3-compatible store | AWS S3 |
| `ForcePathStyle` | Path-style addressing (`endpoint/bucket/key`) | `false` |
| `Timeout` | Per-request timeout | 5 minutes |

```csharp
b.UseS3(s3 =>
{
    s3.Region = "us-west-2";
    s3.ServiceUrl = "http://localhost:9000";  // MinIO / LocalStack
    s3.ForcePathStyle = true;
});
```

### S3-compatible stores

Setting `ServiceUrl` + `ForcePathStyle` targets MinIO, LocalStack, Cloudflare R2, or
any S3-API endpoint. Note: AWS SDK v4 sends request checksums by default; some older
S3-compatible servers reject them — upgrade the server or pin a compatible SDK if you
hit checksum errors. (AWS itself is unaffected.)

## Local development without an AWS account

`UseLocalS3` swaps in a shipped file-backed stub — a fully offline stand-in for S3,
no account, credentials, or network. Each object lands at `{root}/{bucket}/{key}`, so
the directory tree is an inspectable record of the "bucket".

```csharp
b.UseLocalS3("/tmp/s3-stub");   // .OnS3("demo").At("out.json") → /tmp/s3-stub/demo/out.json
```

Same provider, same medium, same Flow — only the gateway changes. This is the swap
point that also lets tests run offline. For shared or production storage, use `UseS3()`.

## Behavior notes

- **Atomic writes** — `WriteStream` is a single object PUT, all-or-nothing at the
  object level; a failed write never leaves a partial object.
- **Pre-flight write-probe** — on an Item that declares `.CheckWriteTarget()` (the built-in check "write target should be reachable"; built-ins are opt-in), `ProbeWriteTarget()` PUTs and deletes a zero-byte sentinel
  beside the target key, so a missing bucket or denied `s3:PutObject` fails at
  pre-flight with a `WriteAccessDenied` diagnostic, not at runtime. (It briefly creates
  an object, which can fire bucket notifications — the same trade-off the filesystem
  medium's sentinel probe makes.)
- **Caching** — S3-backed Items are fingerprintable via the object ETag (one HEAD
  request, no body transfer), so they participate in Flowthru's cache plan.
- **State lock** — recorded metadata bound to S3
  (`b.UseRecordedMetadataStorage(m => m.Json().OnS3("ops").At("state/metadata.json"))`)
  keeps its state lock in the object `<key>.lock` beside it. The lock is written with S3
  conditional writes (`If-None-Match: *` to create, `If-Match: "<etag>"` to replace), so
  the credentials need `s3:GetObject` and `s3:PutObject` on that key too. AWS S3 and
  MinIO honor conditional writes atomically. The first time an operation takes the lock,
  Flowthru probes the store: a store that ignores either condition is refused with
  [FT3040](/docs/diagnostics/FT3040.md). The probe can't catch a store that reads the
  condition but doesn't apply it atomically under concurrent writers (the S3Mock test
  server, for one), which can let two operations hold the lock at once. The `UseLocalS3`
  stub applies them atomically within one process only.
