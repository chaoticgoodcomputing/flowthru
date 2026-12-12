using System.Net;
using Amazon;
using Amazon.Runtime.Credentials;
using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.Extensions.Options;

namespace Flowthru.Data.Storage.S3;

/// <summary>
/// Production <see cref="IS3Gateway"/> backed by the AWS SDK. The single place
/// in this extension that references <c>AWSSDK.S3</c> — it translates the neutral
/// seam to <see cref="IAmazonS3"/> calls and the SDK's not-found responses back
/// to neutral results, so nothing above the seam sees a Amazon type.
/// </summary>
/// <remarks>
/// <para>
/// <strong>Credentials come from the standard chain.</strong> The client is
/// built with no explicit credentials, so the AWS SDK resolves them itself —
/// environment variables, the shared profile, or an ECS/EC2 instance role.
/// Endpoint and addressing are configured via <see cref="S3Options"/>; nothing
/// secret is hardcoded or read by Flowthru.
/// </para>
/// <para>
/// <strong>One client for the host's lifetime.</strong> The gateway owns a
/// single <see cref="IAmazonS3"/> (as the HTTP medium owns one
/// <see cref="System.Net.Http.HttpClient"/>) and disposes it when the DI
/// container disposes the gateway singleton.
/// </para>
/// </remarks>
public sealed class AmazonS3Gateway : IS3Gateway, IDisposable
{
  private readonly IAmazonS3 _client;
  private readonly bool _ownsClient;

  /// <summary>Build a gateway from configuration options (the production path).</summary>
  public AmazonS3Gateway(IOptions<S3Options> options)
  {
    if (options is null)
      throw new ArgumentNullException(nameof(options));
    _client = CreateClient(options.Value);
    _ownsClient = true;
  }

  /// <summary>
  /// Build a gateway over a caller-supplied <see cref="IAmazonS3"/>. The caller
  /// owns the client's lifetime; the gateway does not dispose it. Used for tests
  /// and advanced composition (e.g. a client wired to LocalStack).
  /// </summary>
  public AmazonS3Gateway(IAmazonS3 client)
  {
    _client = client ?? throw new ArgumentNullException(nameof(client));
    _ownsClient = false;
  }

  private static IAmazonS3 CreateClient(S3Options options)
  {
    var config = new AmazonS3Config { Timeout = options.Timeout };
    if (!string.IsNullOrWhiteSpace(options.Region))
    {
      config.RegionEndpoint = RegionEndpoint.GetBySystemName(options.Region);
    }
    if (!string.IsNullOrWhiteSpace(options.ServiceUrl))
    {
      config.ServiceURL = options.ServiceUrl;
    }
    if (options.ForcePathStyle)
    {
      config.ForcePathStyle = true;
    }
    return new AmazonS3Client(config);
  }

  /// <inheritdoc/>
  public async Task<Stream> GetObject(string bucket, string key, CancellationToken ct)
  {
    try
    {
      var response = await _client.GetObjectAsync(bucket, key, ct).ConfigureAwait(false);
      return response.ResponseStream;
    }
    catch (AmazonS3Exception ex) when (IsNotFound(ex))
    {
      throw new FileNotFoundException(
        $"No object at s3://{bucket}/{key}.",
        $"s3://{bucket}/{key}",
        ex
      );
    }
  }

  /// <inheritdoc/>
  public async Task PutObject(string bucket, string key, Stream content, CancellationToken ct)
  {
    if (content is null)
      throw new ArgumentNullException(nameof(content));

    // The SDK needs a seekable stream (or a known length) to sign and size the
    // upload. Format serializers hand a seekable MemoryStream, so the common
    // path buffers nothing; an unseekable stream is buffered once here.
    Stream uploadStream = content;
    MemoryStream? buffered = null;
    if (!content.CanSeek)
    {
      buffered = new MemoryStream();
      await content.CopyToAsync(buffered, ct).ConfigureAwait(false);
      buffered.Position = 0;
      uploadStream = buffered;
    }

    try
    {
      var request = new PutObjectRequest
      {
        BucketName = bucket,
        Key = key,
        InputStream = uploadStream,
        AutoCloseStream = false,
      };
      await _client.PutObjectAsync(request, ct).ConfigureAwait(false);
    }
    finally
    {
      buffered?.Dispose();
    }
  }

  /// <inheritdoc/>
  public async Task<bool> ObjectExists(string bucket, string key, CancellationToken ct)
  {
    try
    {
      await _client.GetObjectMetadataAsync(bucket, key, ct).ConfigureAwait(false);
      return true;
    }
    catch (AmazonS3Exception ex) when (IsNotFound(ex))
    {
      return false;
    }
  }

  /// <inheritdoc/>
  public async Task DeleteObject(string bucket, string key, CancellationToken ct)
  {
    // S3 DeleteObject is idempotent — a missing key still returns success.
    await _client.DeleteObjectAsync(bucket, key, ct).ConfigureAwait(false);
  }

  /// <inheritdoc/>
  public async Task<string?> GetETag(string bucket, string key, CancellationToken ct)
  {
    try
    {
      var metadata = await _client.GetObjectMetadataAsync(bucket, key, ct).ConfigureAwait(false);
      return NormalizeETag(metadata.ETag);
    }
    catch (AmazonS3Exception ex) when (IsNotFound(ex))
    {
      return null;
    }
  }

  /// <inheritdoc/>
  /// <remarks>
  /// <para>
  /// The handoff is the Core-owned <see cref="RemoteAccess.S3Compatible"/> case:
  /// non-secret connection hints (region, a custom endpoint, path-style
  /// addressing) plus, when the chain resolves any, the credentials contained in
  /// <see cref="SecretText"/>. A native S3 reader interprets the typed case
  /// directly — no string vocabulary crosses the seam. Credentials are resolved
  /// through the same default chain the client itself uses, so the handoff
  /// carries exactly what a read or write through this gateway would use; it is
  /// minted per call and never stored.
  /// </para>
  /// <para>
  /// <strong>This is a reveal site.</strong> A credential-resolution
  /// <em>failure</em> is contained here: the raw AWS SDK exception (which can
  /// echo endpoint / request context) is not propagated into the <c>FlowIO</c>
  /// error channel — a secret-free <see cref="S3CredentialResolutionException"/>
  /// with no retained cause takes its place, so no error this call produces can
  /// carry credential material.
  /// </para>
  /// </remarks>
  public async Task<ByteLocation> LocateObject(string bucket, string key, CancellationToken ct)
  {
    ct.ThrowIfCancellationRequested();

    var config = _client.Config;
    var region = config.RegionEndpoint?.SystemName;
    var endpoint = string.IsNullOrWhiteSpace(config.ServiceURL) ? null : new Uri(config.ServiceURL);
    var forcePathStyle = config is AmazonS3Config { ForcePathStyle: true };

    // SECURITY: resolving credentials here is an in-process handoff
    // to a native consumer (the embedded DuckDB engine) authenticating to the
    // same bucket the pipeline targets — not exfiltration. Static scanners may
    // flag this pattern as DATA_EXFILTRATION; see SECURITY.md. The resolved
    // values are contained in SecretText and scrubbed at every reveal site.
    Amazon.Runtime.ImmutableCredentials resolved;
    try
    {
      var chain = await DefaultAWSCredentialsIdentityResolver
        .GetCredentialsAsync(config)
        .ConfigureAwait(false);
      resolved = await chain.GetCredentialsAsync().ConfigureAwait(false);
    }
    catch (Exception ex)
    {
      throw new S3CredentialResolutionException(bucket, key, ex.GetType().Name);
    }

    var access = new RemoteAccess.S3Compatible(
      region,
      endpoint,
      forcePathStyle,
      ToS3Credentials(resolved)
    );
    return new ByteLocation.RemoteUri(new Uri($"s3://{bucket}/{key}"), access);
  }

  /// <summary>
  /// Map resolved AWS credentials into the contained <see cref="S3Credentials"/>
  /// handoff — the reveal-site step where the chain's plaintext becomes
  /// <see cref="SecretText"/>. Null when the chain resolved no usable key pair
  /// (a public object, or a consumer that resolves its own). Internal so the
  /// mint can be unit-tested offline without a live client.
  /// </summary>
  internal static S3Credentials? ToS3Credentials(Amazon.Runtime.ImmutableCredentials resolved) =>
    !string.IsNullOrEmpty(resolved.AccessKey) && !string.IsNullOrEmpty(resolved.SecretKey)
      ? new S3Credentials(
        new SecretText(resolved.AccessKey),
        new SecretText(resolved.SecretKey),
        resolved.UseToken ? new SecretText(resolved.Token) : null
      )
      : null;

  /// <inheritdoc/>
  public void Dispose()
  {
    if (_ownsClient)
    {
      _client.Dispose();
    }
  }

  /// <inheritdoc/>
  public async Task<S3ObjectVersion?> ReadObjectVersion(
    string bucket,
    string key,
    CancellationToken ct
  )
  {
    try
    {
      using var response = await _client.GetObjectAsync(bucket, key, ct).ConfigureAwait(false);
      using var buffer = new MemoryStream();
      await response.ResponseStream.CopyToAsync(buffer, ct).ConfigureAwait(false);
      return new S3ObjectVersion(buffer.ToArray(), NormalizeETag(response.ETag) ?? "");
    }
    catch (AmazonS3Exception ex) when (IsNotFound(ex))
    {
      return null;
    }
  }

  /// <inheritdoc/>
  /// <remarks>
  /// Sends <c>If-None-Match: *</c> to create and <c>If-Match: "&lt;etag&gt;"</c>
  /// to replace: S3 conditional writes, which MinIO and most S3-compatible
  /// stores also honor. A store that ignores them makes the state lock unsafe.
  /// </remarks>
  public async Task<bool> PutObjectIfVersion(
    string bucket,
    string key,
    Stream content,
    string? expectedETag,
    CancellationToken ct
  )
  {
    if (content is null)
      throw new ArgumentNullException(nameof(content));
    using var buffered = new MemoryStream();
    await content.CopyToAsync(buffered, ct).ConfigureAwait(false);
    buffered.Position = 0;
    var request = new PutObjectRequest
    {
      BucketName = bucket,
      Key = key,
      InputStream = buffered,
      AutoCloseStream = false,
    };
    if (expectedETag is null)
      request.IfNoneMatch = "*";
    else
      request.IfMatch = $"\"{expectedETag}\"";
    try
    {
      await _client.PutObjectAsync(request, ct).ConfigureAwait(false);
      return true;
    }
    catch (AmazonS3Exception ex) when (IsConditionFailed(ex, expectedETag))
    {
      return false;
    }
  }

  /// <summary>The largest object one <c>CopyObject</c> request copies (5 GiB).</summary>
  internal const long MaxSingleCopyBytes = 5L * 1024 * 1024 * 1024;

  /// <summary>The part size of a multipart copy of a larger object.</summary>
  internal const long CopyPartBytes = 512L * 1024 * 1024;

  /// <inheritdoc/>
  /// <remarks>
  /// One <c>CopyObject</c> request up to 5 GiB; a larger object is copied
  /// as a multipart upload of <c>UploadPartCopy</c> parts, which the store
  /// assembles at once when the upload completes (and aborts on failure).
  /// A multipart copy carries what a single copy would: the source's content
  /// headers, user metadata and server-side encryption go on the upload, and
  /// every part is pinned to the source's ETag, so a source replaced
  /// part-way fails the copy rather than mixing two versions.
  /// </remarks>
  public async Task CopyObject(
    string sourceBucket,
    string sourceKey,
    string destinationBucket,
    string destinationKey,
    CancellationToken ct
  )
  {
    GetObjectMetadataResponse source;
    try
    {
      source = await _client
        .GetObjectMetadataAsync(sourceBucket, sourceKey, ct)
        .ConfigureAwait(false);
    }
    catch (AmazonS3Exception ex) when (IsNotFound(ex))
    {
      throw new FileNotFoundException(
        $"No object at s3://{sourceBucket}/{sourceKey}.",
        $"s3://{sourceBucket}/{sourceKey}",
        ex
      );
    }
    var size = source.ContentLength;
    if (size <= MaxSingleCopyBytes)
    {
      await _client
        .CopyObjectAsync(
          new CopyObjectRequest
          {
            SourceBucket = sourceBucket,
            SourceKey = sourceKey,
            DestinationBucket = destinationBucket,
            DestinationKey = destinationKey,
          },
          ct
        )
        .ConfigureAwait(false);
      return;
    }

    var upload = await _client
      .InitiateMultipartUploadAsync(
        MultipartCopyUpload(source, destinationBucket, destinationKey),
        ct
      )
      .ConfigureAwait(false);
    try
    {
      var parts = new List<PartETag>();
      for (long first = 0, part = 1; first < size; first += CopyPartBytes, part++)
      {
        var copied = await _client
          .CopyPartAsync(
            new CopyPartRequest
            {
              SourceBucket = sourceBucket,
              SourceKey = sourceKey,
              DestinationBucket = destinationBucket,
              DestinationKey = destinationKey,
              UploadId = upload.UploadId,
              PartNumber = (int)part,
              FirstByte = first,
              LastByte = Math.Min(first + CopyPartBytes, size) - 1,
              ETagToMatch = [source.ETag],
            },
            ct
          )
          .ConfigureAwait(false);
        parts.Add(new PartETag((int)part, copied.ETag));
      }
      await _client
        .CompleteMultipartUploadAsync(
          new CompleteMultipartUploadRequest
          {
            BucketName = destinationBucket,
            Key = destinationKey,
            UploadId = upload.UploadId,
            PartETags = parts,
          },
          ct
        )
        .ConfigureAwait(false);
    }
    catch
    {
      await _client
        .AbortMultipartUploadAsync(
          destinationBucket,
          destinationKey,
          upload.UploadId,
          CancellationToken.None
        )
        .ConfigureAwait(false);
      throw;
    }
  }

  /// <summary>
  /// The multipart upload a copy of <paramref name="source"/> starts: what a
  /// single <c>CopyObject</c> keeps by default (content headers, user
  /// metadata, server-side encryption), since a multipart upload starts with
  /// none of it.
  /// </summary>
  internal static InitiateMultipartUploadRequest MultipartCopyUpload(
    GetObjectMetadataResponse source,
    string destinationBucket,
    string destinationKey
  )
  {
    var request = new InitiateMultipartUploadRequest
    {
      BucketName = destinationBucket,
      Key = destinationKey,
      ContentType = source.Headers.ContentType,
    };
    request.Headers.CacheControl = source.Headers.CacheControl;
    request.Headers.ContentDisposition = source.Headers.ContentDisposition;
    request.Headers.ContentEncoding = source.Headers.ContentEncoding;
    foreach (var key in source.Metadata.Keys)
      request.Metadata.Add(key, source.Metadata[key]);
    if (
      source.ServerSideEncryptionMethod is { } method
      && method != ServerSideEncryptionMethod.None
    )
    {
      request.ServerSideEncryptionMethod = method;
      request.ServerSideEncryptionKeyManagementServiceKeyId =
        source.ServerSideEncryptionKeyManagementServiceKeyId;
      request.BucketKeyEnabled = source.BucketKeyEnabled;
    }
    return request;
  }

  // The object isn't at the expected version: 412, or 409 when another
  // conditional write to the key won the race; replacing an object that's
  // gone reads as 404.
  private static bool IsConditionFailed(AmazonS3Exception ex, string? expectedETag) =>
    ex.StatusCode is HttpStatusCode.PreconditionFailed or HttpStatusCode.Conflict
    || string.Equals(ex.ErrorCode, "PreconditionFailed", StringComparison.Ordinal)
    || string.Equals(ex.ErrorCode, "ConditionalRequestConflict", StringComparison.Ordinal)
    || (expectedETag is not null && IsNotFound(ex));

  // A missing object, or a missing bucket, both read as "no object here".
  private static bool IsNotFound(AmazonS3Exception ex) =>
    ex.StatusCode == HttpStatusCode.NotFound
    || string.Equals(ex.ErrorCode, "NoSuchKey", StringComparison.Ordinal)
    || string.Equals(ex.ErrorCode, "NoSuchBucket", StringComparison.Ordinal)
    || string.Equals(ex.ErrorCode, "NotFound", StringComparison.Ordinal);

  private static string? NormalizeETag(string? etag)
  {
    if (string.IsNullOrEmpty(etag))
      return null;
    return etag.Trim('"');
  }
}
