using Amazon.Runtime;
using Amazon.S3;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using Flowthru.Data.Storage.S3;
using Flowthru.Extensions.AWS.S3.Tests.Support;
using Flowthru.Tests.Kits.Prelude;

namespace Flowthru.Extensions.AWS.S3.Tests.Backends;

/// <summary>
/// Backend for <see cref="Contract.S3GatewayLaws{TBackend}"/> targeting a
/// <c>Testcontainers</c>-managed Adobe S3Mock container — a real S3 HTTP API
/// server (filesystem-backed), closer to production than the offline
/// <see cref="LocalFileS3Backend"/> stub and requiring no external bucket like
/// <see cref="LiveS3Backend"/>. The container starts in <see cref="InitializeAsync"/>
/// (after the capability gate clears) and is disposed at fixture teardown; each
/// <see cref="CreateResource"/> hands out a unique key prefix on the shared bucket
/// so tests never observe each other.
/// </summary>
/// <remarks>
/// <para>
/// S3Mock replaced MinIO here once MinIO stopped publishing Docker images
/// (Oct 2025). Provisioning lives in <see cref="S3MockContainer"/>.
/// </para>
/// <para>
/// Declares <see cref="TestCapabilities.Docker"/> as required — when no container
/// runtime is available the laws kit's <c>OneTimeSetUp</c> yields Inconclusive
/// and the container is never started. Tagged <c>[Category("RequiresDocker")]</c>
/// so a container-equipped CI tier can target it explicitly; the capability gate
/// is the load-bearing check. Mirrors <c>PostgresContainerBackend</c>.
/// </para>
/// </remarks>
[Category("RequiresDocker")]
public sealed class S3MockContainerBackend : IS3GatewayBackend
{
  private const string Bucket = "flowthru-laws";

  private IContainer? _container;
  private IAmazonS3? _client;
  private int _counter;

  public IReadOnlyList<TestCapability> RequiredCapabilities { get; } = [TestCapabilities.Docker];

  public async Task InitializeAsync()
  {
    (_container, _client) = await S3MockContainer.StartAsync(Bucket);
  }

  public S3GatewayContext CreateResource()
  {
    if (_client is null)
    {
      throw new InvalidOperationException(
        "S3MockContainerBackend.CreateResource() called before InitializeAsync(). "
          + "The laws kit's OneTimeSetUp wires this automatically."
      );
    }

    var n = Interlocked.Increment(ref _counter);
    return new S3GatewayContext(
      Gateway: new AmazonS3Gateway(_client),
      Bucket: Bucket,
      KeyPrefix: $"laws/{n}/{Guid.NewGuid():N}/"
    );
  }

  public async Task Cleanup()
  {
    _client?.Dispose();
    _client = null;
    if (_container is not null)
    {
      await _container.DisposeAsync();
      _container = null;
    }
  }
}

/// <summary>
/// Shared provisioning for the S3Mock container tier, used by
/// <see cref="S3MockContainerBackend"/> and <c>StreamingParquetOverS3Tests</c>.
/// </summary>
/// <remarks>
/// <para>
/// The image tag is pinned (<see cref="Image"/>); bump it deliberately. The bucket
/// is created at container startup through S3Mock's
/// <c>COM_ADOBE_TESTING_S3MOCK_STORE_INITIAL_BUCKETS</c>, and readiness is an HTTP
/// wait on that bucket's listing, which succeeds only once the server is up
/// <em>and</em> the bucket exists. Exec-based probes are avoided on purpose: they
/// fail under podman's Docker-compatible socket.
/// </para>
/// <para>
/// S3Mock does not validate request signatures, so the static credentials are
/// arbitrary; the client still signs requests as it would against real S3.
/// </para>
/// </remarks>
internal static class S3MockContainer
{
  /// <summary>Pinned S3Mock image. Bump deliberately; never float on <c>latest</c>.</summary>
  public const string Image = "adobe/s3mock:5.2.3";

  private const ushort HttpPort = 9090;

  /// <summary>
  /// Starts the container with <paramref name="bucket"/> pre-created, waits until
  /// the bucket is listable over HTTP, and returns the container plus a client
  /// pointed at it. The caller owns both.
  /// </summary>
  public static async Task<(IContainer Container, AmazonS3Client Client)> StartAsync(string bucket)
  {
    var container = new ContainerBuilder()
      .WithImage(Image)
      .WithEnvironment("COM_ADOBE_TESTING_S3MOCK_STORE_INITIAL_BUCKETS", bucket)
      .WithPortBinding(HttpPort, assignRandomHostPort: true)
      .WithWaitStrategy(
        Wait.ForUnixContainer()
          .UntilHttpRequestIsSucceeded(r => r.ForPath($"/{bucket}").ForPort(HttpPort))
      )
      .Build();
    await container.StartAsync();
    return (container, CreateClient(container));
  }

  /// <summary>A fresh path-style client against the container's mapped HTTP port.</summary>
  public static AmazonS3Client CreateClient(IContainer container) =>
    new(
      new BasicAWSCredentials("s3mock", "s3mock"),
      new AmazonS3Config
      {
        ServiceURL = $"http://{container.Hostname}:{container.GetMappedPublicPort(HttpPort)}",
        ForcePathStyle = true,
        AuthenticationRegion = "us-east-1",
      }
    );
}
