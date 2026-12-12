using System.Reflection;
using Amazon.S3;
using Amazon.S3.Model;
using Flowthru.Data.Storage.S3;

namespace Flowthru.Extensions.AWS.S3.Tests;

/// <summary>
/// A copy too large for one <c>CopyObject</c> goes as a multipart upload,
/// which starts with nothing of the source: the gateway carries its content
/// headers, user metadata and server-side encryption onto the upload, and
/// pins every part to the source's ETag. Offline, against a client that
/// records the requests (S3Mock has no 5 GiB object to copy).
/// </summary>
[TestFixture]
public class S3MultipartCopyTests
{
  private const string SourceETag = "\"source-etag\"";

  private static GetObjectMetadataResponse Source()
  {
    var source = new GetObjectMetadataResponse
    {
      ContentLength = AmazonS3Gateway.MaxSingleCopyBytes + AmazonS3Gateway.CopyPartBytes + 1,
      ETag = SourceETag,
      ServerSideEncryptionMethod = ServerSideEncryptionMethod.AWSKMS,
      ServerSideEncryptionKeyManagementServiceKeyId = "kms-key",
    };
    source.Headers.ContentType = "text/csv";
    source.Headers.CacheControl = "no-cache";
    source.Metadata.Add("x-amz-meta-owner", "ingest");
    return source;
  }

  [Test]
  public async Task AMultipartCopy_PinsEveryPartToTheSourceETag_AndKeepsItsHeaders()
  {
    var client = RecordingS3.Create(Source());

    await new AmazonS3Gateway(client).CopyObject("lake", "big.csv", "lake", "copy.csv", default);

    var recorder = (RecordingS3)(object)client;
    var upload = recorder.Initiated.Single();
    Assert.Multiple(() =>
    {
      Assert.That(upload.ContentType, Is.EqualTo("text/csv"));
      Assert.That(upload.Headers.CacheControl, Is.EqualTo("no-cache"));
      Assert.That(upload.Metadata["owner"], Is.EqualTo("ingest"));
      Assert.That(upload.ServerSideEncryptionMethod, Is.EqualTo(ServerSideEncryptionMethod.AWSKMS));
      Assert.That(upload.ServerSideEncryptionKeyManagementServiceKeyId, Is.EqualTo("kms-key"));
      Assert.That(recorder.Parts, Has.Count.EqualTo(12));
      Assert.That(
        recorder.Parts.Select(p => p.ETagToMatch.Single()),
        Is.All.EqualTo(SourceETag),
        "a part copied after the source was replaced would mix two versions"
      );
      Assert.That(recorder.Completed, Is.True);
    });
  }

  [Test]
  public void ASourceReplacedPartWay_FailsTheCopy_AndAbortsTheUpload()
  {
    var client = RecordingS3.Create(Source(), failPart: 3);
    var recorder = (RecordingS3)(object)client;

    Assert.ThrowsAsync<AmazonS3Exception>(
      () => new AmazonS3Gateway(client).CopyObject("lake", "big.csv", "lake", "copy.csv", default)
    );
    Assert.That(recorder.Completed, Is.False);
    Assert.That(recorder.Aborted, Is.True);
  }

  /// <summary>An <see cref="IAmazonS3"/> answering the calls a multipart copy makes.</summary>
  public class RecordingS3 : DispatchProxy
  {
    private GetObjectMetadataResponse _source = null!;
    private int? _failPart;

    public List<InitiateMultipartUploadRequest> Initiated { get; } = [];
    public List<CopyPartRequest> Parts { get; } = [];
    public bool Completed { get; private set; }
    public bool Aborted { get; private set; }

    public static IAmazonS3 Create(GetObjectMetadataResponse source, int? failPart = null)
    {
      var client = Create<IAmazonS3, RecordingS3>();
      var recorder = (RecordingS3)(object)client;
      recorder._source = source;
      recorder._failPart = failPart;
      return client;
    }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
      switch (targetMethod!.Name)
      {
        case nameof(IAmazonS3.GetObjectMetadataAsync):
          return Task.FromResult(_source);
        case nameof(IAmazonS3.InitiateMultipartUploadAsync):
          Initiated.Add((InitiateMultipartUploadRequest)args![0]!);
          return Task.FromResult(new InitiateMultipartUploadResponse { UploadId = "upload" });
        case nameof(IAmazonS3.CopyPartAsync):
          var part = (CopyPartRequest)args![0]!;
          Parts.Add(part);
          if (part.PartNumber == _failPart)
            return Task.FromException<CopyPartResponse>(
              new AmazonS3Exception("At least one of the pre-conditions you specified did not hold")
              {
                StatusCode = System.Net.HttpStatusCode.PreconditionFailed,
              }
            );
          return Task.FromResult(new CopyPartResponse { ETag = $"\"part-{part.PartNumber}\"" });
        case nameof(IAmazonS3.CompleteMultipartUploadAsync):
          Completed = true;
          return Task.FromResult(new CompleteMultipartUploadResponse());
        case nameof(IAmazonS3.AbortMultipartUploadAsync):
          Aborted = true;
          return Task.FromResult(new AbortMultipartUploadResponse());
        default:
          throw new NotSupportedException(targetMethod.Name);
      }
    }
  }
}
