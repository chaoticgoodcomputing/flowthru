using Flowthru.Data.Catalog;
using Flowthru.Data.Storage;
using Flowthru.Data.Storage.S3;
using Flowthru.Data.Storage.S3.Local;
using Flowthru.Hosting;
using Flowthru.Tests.Kits;
using Flowthru.Tests.Kits.Catalog;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Flowthru.Extensions.AWS.S3.Tests.Laws;

/// <summary>
/// Runs <see cref="IStorageMediumFactoryLaws{TMedium}"/> against the S3 medium
/// factory a host registers with <c>UseS3</c>, over a file-backed gateway
/// that counts the operations it serves.
/// </summary>
[LawsSubject(typeof(S3MediumFactory))]
[TestFixture]
[Category("AwsS3")]
public class S3MediumFactoryLaws : IStorageMediumFactoryLaws<S3Medium>
{
  private string _root = null!;
  private CountingGateway _gateway = null!;
  private ServiceProvider _services = null!;

  [SetUp]
  public void SetUp()
  {
    _root = Path.Combine(Path.GetTempPath(), $"flowthru-s3-factory-laws-{Guid.NewGuid():N}");
    Directory.CreateDirectory(_root);
    _gateway = new CountingGateway(new LocalFileS3Gateway(_root));
    var services = new ServiceCollection();
    services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
    services.AddFlowthru(b => b.UseS3(_gateway));
    _services = services.BuildServiceProvider();
  }

  [TearDown]
  public void TearDown()
  {
    _services.Dispose();
    if (Directory.Exists(_root))
      Directory.Delete(_root, recursive: true);
  }

  protected override IStorageMediumFactory<S3Medium> CreateFactory() =>
    _services.GetRequiredService<IStorageMediumFactory<S3Medium>>();

  protected override S3Medium CreateDescription(string name) => new("laws", $"data/{name}.bin");

  protected override Task Seed(S3Medium description, byte[] bytes) =>
    new LocalFileS3Gateway(_root).PutObject(
      description.Bucket,
      description.Key,
      new MemoryStream(bytes),
      CancellationToken.None
    );

  protected override int BackendOperations() => _gateway.Operations;

  private sealed class CountingGateway(IS3Gateway inner) : IS3Gateway
  {
    public int Operations { get; private set; }

    private T Count<T>(T result)
    {
      Operations++;
      return result;
    }

    public Task<Stream> GetObject(string bucket, string key, CancellationToken ct) =>
      Count(inner.GetObject(bucket, key, ct));

    public Task PutObject(string bucket, string key, Stream content, CancellationToken ct) =>
      Count(inner.PutObject(bucket, key, content, ct));

    public Task<bool> ObjectExists(string bucket, string key, CancellationToken ct) =>
      Count(inner.ObjectExists(bucket, key, ct));

    public Task DeleteObject(string bucket, string key, CancellationToken ct) =>
      Count(inner.DeleteObject(bucket, key, ct));

    public Task CopyObject(
      string sourceBucket,
      string sourceKey,
      string destinationBucket,
      string destinationKey,
      CancellationToken ct
    ) => Count(inner.CopyObject(sourceBucket, sourceKey, destinationBucket, destinationKey, ct));

    public Task<string?> GetETag(string bucket, string key, CancellationToken ct) =>
      Count(inner.GetETag(bucket, key, ct));

    public Task<ByteLocation> LocateObject(string bucket, string key, CancellationToken ct) =>
      Count(inner.LocateObject(bucket, key, ct));

    public Task<S3ObjectVersion?> ReadObjectVersion(
      string bucket,
      string key,
      CancellationToken ct
    ) => Count(inner.ReadObjectVersion(bucket, key, ct));

    public Task<bool> PutObjectIfVersion(
      string bucket,
      string key,
      Stream content,
      string? expectedETag,
      CancellationToken ct
    ) => Count(inner.PutObjectIfVersion(bucket, key, content, expectedETag, ct));
  }
}
