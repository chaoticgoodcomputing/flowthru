using Flowthru.Data.Catalog;
using Flowthru.Data.Storage.S3;
using Flowthru.Data.Storage.S3.Local;

namespace Flowthru.Extensions.AWS.S3.Tests;

/// <summary>
/// Where an object stages, and which staging objects it publishes in place.
/// </summary>
[TestFixture]
[Category("AwsS3")]
public class S3StagingMediumTests
{
  [TestCase("raw/orders.csv", "raw/.staging/orders.csv")]
  [TestCase("orders.csv", ".staging/orders.csv")]
  [TestCase("a/b/c/orders.parquet", "a/b/c/.staging/orders.parquet")]
  public void AnObject_StagesUnderStagingBesideIt(string key, string staged)
  {
    var staging = new S3Medium("lake", key).StagingMedium();

    Assert.That(staging.Bucket, Is.EqualTo("lake"));
    Assert.That(staging.Key, Is.EqualTo(staged));
  }

  [Test]
  public void TheStagingBinding_IsTheItemsFormatOnTheStagingObject()
  {
    var binding = Item.Of<IEnumerable<S3Order>>("Orders")
      .Bind(b => b.Json().OnS3("lake").At("raw/orders.json"))
      .Binding!;
    var medium = (S3Medium)((IBinding<IEnumerable<S3Order>, object, object>)binding).MediumPart;

    var staging = medium.DeriveStaging(
      new StagingRequest<IEnumerable<S3Order>>("Orders", binding)
    );

    Assert.That(staging.Values[S3Medium.BucketKey], Is.EqualTo("lake"));
    Assert.That(staging.Values[S3Medium.KeyKey], Is.EqualTo("raw/.staging/orders.json"));
    Assert.That(staging.Format, Is.EqualTo(binding.Format));
  }

  [Test]
  public void ObjectsPairInPlace_OnlyThroughOneGateway()
  {
    var root = Path.Combine(Path.GetTempPath(), $"flowthru-s3-pair-{Guid.NewGuid():N}");
    var gateway = new LocalFileS3Gateway(root);
    var other = new LocalFileS3Gateway(root);
    var item = new S3StorageMedium(gateway, "lake", "raw/orders.json");

    Assert.That(
      item.CanPublishInPlaceFrom(new S3StorageMedium(gateway, "lake", "raw/.staging/orders.json")),
      Is.True
    );
    Assert.That(
      item.CanPublishInPlaceFrom(new S3StorageMedium(gateway, "archive", "orders.json")),
      Is.True,
      "a server-side copy crosses buckets on one endpoint"
    );
    Assert.That(
      item.CanPublishInPlaceFrom(new S3StorageMedium(other, "lake", "raw/.staging/orders.json")),
      Is.False,
      "another gateway may be another endpoint or account"
    );
    Assert.That(Directory.Exists(root), Is.False, "pairing does no I/O");
  }
}
