using System.Text;
using Flowthru.Data.Storage.S3;
using Flowthru.Data.Storage.S3.Local;
using Flowthru.Extensions.AWS.S3.Tests.Backends;
using Flowthru.Extensions.AWS.S3.Tests.Support;
using Flowthru.Tests.Kits;

namespace Flowthru.Extensions.AWS.S3.Tests.Contract;

/// <summary>
/// The <see cref="Flowthru.Data.Storage.S3.IS3Gateway"/> contract as
/// backend-agnostic laws, run identically over every <see cref="IS3GatewayBackend"/>
/// via <c>[TestFixture(typeof(...))]</c> — the S3 analogue of the Sheets gateway
/// laws. The offline tier (<see cref="LocalFileS3Backend"/>) always runs; the live
/// tier (<see cref="LiveS3Backend"/>) gates on <see cref="Flowthru.Tests.Kits.Prelude.TestCapabilities.AwsS3"/>
/// and reports Inconclusive when no test bucket is configured, so the default flow
/// stays green on CI.
/// </summary>
/// <remarks>
/// These laws are what make the shipped <see cref="Flowthru.Data.Storage.S3.Local.LocalFileS3Gateway"/>
/// a <em>verified</em> S3 stand-in: the same behaviour suite passes against the
/// stub and (when configured) against real S3.
/// </remarks>
[LawsSubject(typeof(LocalFileS3Gateway))]
[LawsSubject(typeof(AmazonS3Gateway))]
[LawsFor(typeof(Flowthru.Data.Storage.S3.IS3Gateway))]
[TestFixture(typeof(LocalFileS3Backend))]
[TestFixture(typeof(LiveS3Backend))]
[TestFixture(typeof(S3MockContainerBackend))]
[Category("AwsS3")]
[Category("Laws")]
public sealed class S3GatewayLaws<TBackend>
  where TBackend : IS3GatewayBackend, new()
{
  private TBackend _backend = default!;

  [OneTimeSetUp]
  public async Task GateAndInitialiseBackend()
  {
    _backend = new TBackend();
    foreach (var capability in _backend.RequiredCapabilities)
    {
      Assume.That(capability.IsAvailable(), $"[{capability.Name}] {capability.MissingMessage}");
    }
    await _backend.InitializeAsync();
  }

  [OneTimeTearDown]
  public async Task ReleaseBackendResources()
  {
    if (_backend is not null)
    {
      await _backend.Cleanup();
    }
  }

  private S3GatewayContext Fresh() => _backend.CreateResource();

  // ── Round-trip ──────────────────────────────────────────────────────────────

  [Test]
  public async Task PutThenGet_RoundTripsBytes()
  {
    var ctx = Fresh();
    var key = ctx.Key("round-trip.bin");
    var payload = Bytes("Flowthru over S3");

    await ctx.Gateway.PutObject(ctx.Bucket, key, new MemoryStream(payload), default);
    var read = await ReadAll(ctx, key);

    Assert.That(read, Is.EqualTo(payload), "Bytes read should equal bytes written.");
  }

  // ── Existence ───────────────────────────────────────────────────────────────

  [Test]
  public async Task ObjectExists_FalseBeforePut_TrueAfter()
  {
    var ctx = Fresh();
    var key = ctx.Key("exists.bin");

    Assert.That(
      await ctx.Gateway.ObjectExists(ctx.Bucket, key, default),
      Is.False,
      "A key with no object should not exist."
    );

    await ctx.Gateway.PutObject(ctx.Bucket, key, new MemoryStream(Bytes("x")), default);

    Assert.That(
      await ctx.Gateway.ObjectExists(ctx.Bucket, key, default),
      Is.True,
      "After a PUT the object should exist."
    );
  }

  // ── Overwrite ───────────────────────────────────────────────────────────────

  [Test]
  public async Task Put_OverwritesExistingObject()
  {
    var ctx = Fresh();
    var key = ctx.Key("overwrite.bin");

    await ctx.Gateway.PutObject(ctx.Bucket, key, new MemoryStream(Bytes("first")), default);
    await ctx.Gateway.PutObject(ctx.Bucket, key, new MemoryStream(Bytes("second")), default);

    Assert.That(
      await ReadAll(ctx, key),
      Is.EqualTo(Bytes("second")),
      "A second PUT to the same key should replace the object."
    );
  }

  // ── Copy ────────────────────────────────────────────────────────────────────

  [Test]
  public async Task CopyObject_GivesTheDestinationTheSourcesBytes_AndKeepsTheSource()
  {
    var ctx = Fresh();
    var source = ctx.Key("copy/.staging/orders.bin");
    var destination = ctx.Key("copy/orders.bin");
    await ctx.Gateway.PutObject(ctx.Bucket, source, new MemoryStream(Bytes("staged")), default);

    await ctx.Gateway.CopyObject(ctx.Bucket, source, ctx.Bucket, destination, default);

    Assert.That(await ReadAll(ctx, destination), Is.EqualTo(Bytes("staged")));
    Assert.That(await ReadAll(ctx, source), Is.EqualTo(Bytes("staged")));
  }

  [Test]
  public async Task CopyObject_ReplacesTheDestination()
  {
    var ctx = Fresh();
    var source = ctx.Key("replace/source.bin");
    var destination = ctx.Key("replace/destination.bin");
    await ctx.Gateway.PutObject(ctx.Bucket, destination, new MemoryStream(Bytes("old")), default);
    await ctx.Gateway.PutObject(ctx.Bucket, source, new MemoryStream(Bytes("new")), default);

    await ctx.Gateway.CopyObject(ctx.Bucket, source, ctx.Bucket, destination, default);

    Assert.That(await ReadAll(ctx, destination), Is.EqualTo(Bytes("new")));
  }

  [Test]
  public void CopyObject_FromNoObject_ThrowsFileNotFound()
  {
    var ctx = Fresh();

    Assert.That(
      async () =>
        await ctx.Gateway.CopyObject(
          ctx.Bucket,
          ctx.Key("missing.bin"),
          ctx.Bucket,
          ctx.Key("anywhere.bin"),
          default
        ),
      Throws.InstanceOf<FileNotFoundException>()
    );
  }

  // ── Delete ──────────────────────────────────────────────────────────────────

  [Test]
  public async Task DeleteObject_RemovesObject_AndIsIdempotent()
  {
    var ctx = Fresh();
    var key = ctx.Key("delete.bin");
    await ctx.Gateway.PutObject(ctx.Bucket, key, new MemoryStream(Bytes("bye")), default);

    await ctx.Gateway.DeleteObject(ctx.Bucket, key, default);
    Assert.That(
      await ctx.Gateway.ObjectExists(ctx.Bucket, key, default),
      Is.False,
      "After delete the object should be gone."
    );

    Assert.That(
      async () => await ctx.Gateway.DeleteObject(ctx.Bucket, key, default),
      Throws.Nothing,
      "Deleting an absent object should be a no-op, not a throw."
    );
  }

  // ── Not-found read ──────────────────────────────────────────────────────────

  [Test]
  public void GetObject_AbsentKey_Throws()
  {
    var ctx = Fresh();
    Assert.That(
      async () => await ctx.Gateway.GetObject(ctx.Bucket, ctx.Key("nope.bin"), default),
      Throws.Exception,
      "Reading an absent object should throw (the medium lifts this into a FlowIO failure)."
    );
  }

  // ── ETag fingerprint source ───────────────────────────────────────────────────

  [Test]
  public async Task GetETag_NullForAbsent_StableForPresent_SensitiveToChange()
  {
    var ctx = Fresh();
    var key = ctx.Key("etag.bin");

    Assert.That(
      await ctx.Gateway.GetETag(ctx.Bucket, key, default),
      Is.Null,
      "An absent object has no ETag."
    );

    await ctx.Gateway.PutObject(ctx.Bucket, key, new MemoryStream(Bytes("alpha")), default);
    var first = await ctx.Gateway.GetETag(ctx.Bucket, key, default);
    var second = await ctx.Gateway.GetETag(ctx.Bucket, key, default);

    Assert.That(first, Is.Not.Null.And.Not.Empty, "A present object should have an ETag.");
    Assert.That(second, Is.EqualTo(first), "Repeat ETag reads without a change should be stable.");

    await ctx.Gateway.PutObject(
      ctx.Bucket,
      key,
      new MemoryStream(Bytes("beta-different")),
      default
    );
    var afterChange = await ctx.Gateway.GetETag(ctx.Bucket, key, default);

    Assert.That(
      afterChange,
      Is.Not.EqualTo(first),
      "Changing the object content should change the ETag."
    );
  }

  // ── Conditional writes (the state lock's compare-and-set) ───────────────────

  [Test]
  public async Task ReadObjectVersion_IsNullForAMissingObject()
  {
    var ctx = Fresh();

    Assert.That(
      await ctx.Gateway.ReadObjectVersion(ctx.Bucket, ctx.Key("absent.lock"), default),
      Is.Null
    );
  }

  [Test]
  public async Task PutObjectIfVersion_WithNoTag_CreatesOnlyWhenAbsent()
  {
    var ctx = Fresh();
    var key = ctx.Key("create.lock");

    var created = await ctx.Gateway.PutObjectIfVersion(
      ctx.Bucket,
      key,
      new MemoryStream(Bytes("first")),
      null,
      default
    );
    var again = await ctx.Gateway.PutObjectIfVersion(
      ctx.Bucket,
      key,
      new MemoryStream(Bytes("second")),
      null,
      default
    );

    Assert.That(created, Is.True);
    Assert.That(again, Is.False, "an object exists, so a create is refused");
    var read = await ctx.Gateway.ReadObjectVersion(ctx.Bucket, key, default);
    Assert.That(read!.Content, Is.EqualTo(Bytes("first")));
    Assert.That(read.ETag, Is.Not.Empty);
  }

  [Test]
  public async Task PutObjectIfVersion_ReplacesOnlyAtTheExpectedTag()
  {
    var ctx = Fresh();
    var key = ctx.Key("replace.lock");
    await ctx.Gateway.PutObjectIfVersion(
      ctx.Bucket,
      key,
      new MemoryStream(Bytes("v1")),
      null,
      default
    );
    var v1 = (await ctx.Gateway.ReadObjectVersion(ctx.Bucket, key, default))!.ETag;

    var replaced = await ctx.Gateway.PutObjectIfVersion(
      ctx.Bucket,
      key,
      new MemoryStream(Bytes("v2")),
      v1,
      default
    );
    var stale = await ctx.Gateway.PutObjectIfVersion(
      ctx.Bucket,
      key,
      new MemoryStream(Bytes("v3")),
      v1,
      default
    );

    Assert.That(replaced, Is.True);
    Assert.That(stale, Is.False, "the object moved on from v1");
    var read = (await ctx.Gateway.ReadObjectVersion(ctx.Bucket, key, default))!;
    Assert.That(read.Content, Is.EqualTo(Bytes("v2")));
    Assert.That(read.ETag, Is.Not.EqualTo(v1));
    Assert.That(read.ETag, Is.EqualTo(await ctx.Gateway.GetETag(ctx.Bucket, key, default)));
  }

  [Test]
  public async Task PutObjectIfVersion_WithATag_IsRefusedWhenTheObjectIsGone()
  {
    var ctx = Fresh();
    var key = ctx.Key("gone.lock");
    await ctx.Gateway.PutObjectIfVersion(
      ctx.Bucket,
      key,
      new MemoryStream(Bytes("v1")),
      null,
      default
    );
    var v1 = (await ctx.Gateway.ReadObjectVersion(ctx.Bucket, key, default))!.ETag;
    await ctx.Gateway.DeleteObject(ctx.Bucket, key, default);

    Assert.That(
      await ctx.Gateway.PutObjectIfVersion(
        ctx.Bucket,
        key,
        new MemoryStream(Bytes("v2")),
        v1,
        default
      ),
      Is.False
    );
  }

  // ── Helpers ─────────────────────────────────────────────────────────────────

  private static byte[] Bytes(string s) => Encoding.UTF8.GetBytes(s);

  private static async Task<byte[]> ReadAll(S3GatewayContext ctx, string key)
  {
    await using var stream = await ctx.Gateway.GetObject(ctx.Bucket, key, default);
    using var ms = new MemoryStream();
    await stream.CopyToAsync(ms);
    return ms.ToArray();
  }
}
