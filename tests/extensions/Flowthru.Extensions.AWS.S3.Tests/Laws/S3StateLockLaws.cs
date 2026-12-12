using Flowthru.Data.Storage;
using Flowthru.Data.Storage.S3;
using Flowthru.Extensions.AWS.S3.Tests.Backends;
using Flowthru.Extensions.AWS.S3.Tests.Support;
using Flowthru.Tests.Kits;
using Flowthru.Tests.Kits.Storage;

namespace Flowthru.Extensions.AWS.S3.Tests.Laws;

/// <summary>
/// Runs <see cref="ISupportsStateLockLaws"/> against <see cref="S3StorageMedium"/>
/// over the offline gateway always, and over a live bucket (S3, or MinIO) when
/// one is configured.
/// </summary>
/// <remarks>
/// Not over the S3Mock container: S3Mock honors <c>If-Match</c> one request
/// at a time but not atomically, so several concurrent replacers all win
/// (the concurrency law fails there). AWS S3 and MinIO pass it.
/// </remarks>
[LawsSubject(typeof(S3StorageMedium))]
[TestFixture(typeof(LocalFileS3Backend))]
[TestFixture(typeof(LiveS3Backend))]
[Category("AwsS3")]
[Category("Laws")]
public sealed class S3StateLockLaws<TBackend> : ISupportsStateLockLaws
  where TBackend : IS3GatewayBackend, new()
{
  private TBackend _backend = default!;

  [OneTimeSetUp]
  public async Task GateAndInitialiseBackend()
  {
    _backend = new TBackend();
    foreach (var capability in _backend.RequiredCapabilities)
      Assume.That(capability.IsAvailable(), $"[{capability.Name}] {capability.MissingMessage}");
    await _backend.InitializeAsync();
  }

  [OneTimeTearDown]
  public async Task ReleaseBackendResources()
  {
    if (_backend is not null)
      await _backend.Cleanup();
  }

  protected override Func<ISupportsStateLock> NewStore()
  {
    var ctx = _backend.CreateResource();
    var key = ctx.Key("state/metadata.json");
    return () => new S3StorageMedium(ctx.Gateway, ctx.Bucket, key);
  }
}
