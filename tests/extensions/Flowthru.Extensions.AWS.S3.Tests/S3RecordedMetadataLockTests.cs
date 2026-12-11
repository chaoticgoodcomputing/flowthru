using Flowthru.Data.Catalog;
using Flowthru.Data.Schema;
using Flowthru.Data.Storage;
using Flowthru.Data.Storage.S3;
using Flowthru.Data.Storage.S3.Local;
using Flowthru.Flow;
using Flowthru.Hosting;
using Flowthru.State;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Flowthru.Extensions.AWS.S3.Tests;

/// <summary>
/// Recorded metadata kept on S3 holds its state lock in the object
/// <c>&lt;key&gt;.lock</c> beside it: a run takes and releases it, and
/// <c>flowthru unlock</c> sees it.
/// </summary>
[TestFixture]
[Category("AwsS3")]
public class S3RecordedMetadataLockTests
{
  private string _root = null!;

  [SetUp]
  public void SetUp()
  {
    _root = Path.Combine(Path.GetTempPath(), $"flowthru-s3-lock-{Guid.NewGuid():N}");
    Directory.CreateDirectory(Path.Combine(_root, "demo"));
    File.WriteAllText(Path.Combine(_root, "demo", "seed.json"), """[{"id":1,"sku":"ABC"}]""");
  }

  [TearDown]
  public void TearDown()
  {
    try
    {
      Directory.Delete(_root, recursive: true);
    }
    catch (IOException) { }
  }

  private sealed class Catalog : CatalogAbstract
  {
    public IItem<IEnumerable<S3Order>> Seed =>
      Declare(
        Item.Of<IEnumerable<S3Order>>("Seed").Bind(b => b.Json().OnS3("demo").At("seed.json"))
      );

    public IItem<IEnumerable<S3Order>> Copy =>
      Declare(
        Item.Of<IEnumerable<S3Order>>("Copy").Bind(b => b.Json().OnS3("demo").At("copy.json"))
      );
  }

  private ServiceProvider Host(Func<IS3Gateway, IS3Gateway>? wrap = null)
  {
    var services = new ServiceCollection();
    services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
    services.AddFlowthru(b =>
    {
      IS3Gateway gateway = new LocalFileS3Gateway(_root);
      b.UseS3(wrap?.Invoke(gateway) ?? gateway);
      b.RegisterCatalog(_ => new Catalog());
      b.RegisterFlow<Catalog>(
        "main",
        c =>
          FlowBuilder.CreateFlow(
            "main",
            p => p.AddStep("copy", (IEnumerable<S3Order> r) => r, c.Seed, c.Copy)
          )
      );
      b.UseRecordedMetadataStorage(m => m.Json().OnS3("demo").At("state/metadata.json"));
    });
    return services.BuildServiceProvider();
  }

  [Test]
  public async Task ARun_TakesAndReleasesTheLockObjectBesideTheMetadata()
  {
    using var host = Host();

    var result = await host.GetRequiredService<IFlowthruService>().RunAsync();

    Assert.That(result.IsSuccess, Is.True, result.FirstFailure?.Error.Message);
    Assert.That(File.Exists(Path.Combine(_root, "demo", "state", "metadata.json.lock")), Is.True);
    var status = (await host.GetRequiredService<StateLocks>().ListAsync()).Single();
    Assert.That(status.Location, Is.EqualTo("s3://demo/state/metadata.json.lock"));
    Assert.That(status.CanLock, Is.True);
    Assert.That(status.Holders, Is.Empty, "the run released it");
  }

  [Test]
  public async Task ARun_OverAStoreThatIgnoresConditionalWrites_FailsPreFlightWithFT3040()
  {
    using var host = Host(inner => new PreconditionIgnoringGateway(inner));

    var result = await host.GetRequiredService<IFlowthruService>().RunAsync();

    Assert.That(result.PreFlightFailed, Is.True);
    var failure = result.StepResults.OfType<StepResult.Failed>().Single();
    Assert.That(
      Flowthru.Diagnostics.RuntimeErrorClassifier.Classify(failure.Error).DiagnosticCode,
      Is.EqualTo("FT3040")
    );
    Assert.That(failure.Error.Message, Does.Contain("If-Match"));
    Assert.That(File.Exists(Path.Combine(_root, "demo", "copy.json")), Is.False, "no step ran");
  }

  /// <summary>
  /// An S3-compatible store that ignores <c>If-Match</c> and
  /// <c>If-None-Match</c>: every conditional write lands.
  /// </summary>
  private sealed class PreconditionIgnoringGateway(IS3Gateway inner) : IS3Gateway
  {
    public Task<Stream> GetObject(string bucket, string key, CancellationToken ct) =>
      inner.GetObject(bucket, key, ct);

    public Task PutObject(string bucket, string key, Stream content, CancellationToken ct) =>
      inner.PutObject(bucket, key, content, ct);

    public Task<bool> ObjectExists(string bucket, string key, CancellationToken ct) =>
      inner.ObjectExists(bucket, key, ct);

    public Task DeleteObject(string bucket, string key, CancellationToken ct) =>
      inner.DeleteObject(bucket, key, ct);

    public Task CopyObject(
      string sourceBucket,
      string sourceKey,
      string destinationBucket,
      string destinationKey,
      CancellationToken ct
    ) => inner.CopyObject(sourceBucket, sourceKey, destinationBucket, destinationKey, ct);

    public Task<string?> GetETag(string bucket, string key, CancellationToken ct) =>
      inner.GetETag(bucket, key, ct);

    public Task<ByteLocation> LocateObject(string bucket, string key, CancellationToken ct) =>
      inner.LocateObject(bucket, key, ct);

    public Task<S3ObjectVersion?> ReadObjectVersion(
      string bucket,
      string key,
      CancellationToken ct
    ) => inner.ReadObjectVersion(bucket, key, ct);

    public async Task<bool> PutObjectIfVersion(
      string bucket,
      string key,
      Stream content,
      string? expectedETag,
      CancellationToken ct
    )
    {
      await inner.PutObject(bucket, key, content, ct);
      return true;
    }
  }
}
