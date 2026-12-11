using Flowthru.Data.Catalog;

namespace Flowthru.Data.Storage.S3;

/// <summary>
/// Builds the live <see cref="S3StorageMedium"/> for an <see cref="S3Medium"/>
/// over the gateway <c>UseS3()</c> registered.
/// </summary>
internal sealed class S3MediumFactory(IS3Gateway gateway, int readCapacity)
  : IStorageMediumFactory<S3Medium>
{
  public IStorageMedium Create(S3Medium medium) =>
    new S3StorageMedium(gateway, medium.Bucket, medium.Key, readCapacity);
}
