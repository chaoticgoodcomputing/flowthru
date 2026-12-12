using Flowthru.Data.Catalog;
using Flowthru.Data.Storage.S3.Local;
using Flowthru.Hosting;
using Flowthru.Tests.Kits;
using Flowthru.Tests.Kits.Catalog;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Flowthru.Extensions.AWS.S3.Tests.Laws;

/// <summary>
/// Runs <see cref="IBindingLaws{T}"/> against a file binding on
/// <see cref="S3Medium"/>: the bucket and key are the binding's values, so
/// configuration can move the object.
/// </summary>
[LawsSubject(typeof(S3Medium))]
[TestFixture]
[Category("AwsS3")]
public class S3FileBindingLaws : IBindingLaws<IEnumerable<S3Order>>
{
  protected override IBinding<IEnumerable<S3Order>> CreateBinding() =>
    Item.Of<IEnumerable<S3Order>>("Orders")
      .Bind(b => b.Json().OnS3("demo").At("orders.json"))
      .Binding!;

  protected override IReadOnlyDictionary<string, string> ChangedValues() =>
    new Dictionary<string, string>
    {
      [S3Medium.BucketKey] = "elsewhere",
      [S3Medium.KeyKey] = "archive/orders.json",
    };

  /// <summary>A host on the local S3 stub, rooted beside the scratch directory the no-I/O law watches.</summary>
  protected override BindingContext Context
  {
    get
    {
      var services = new ServiceCollection();
      services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
      services.AddFlowthru(b => b.UseS3(new LocalFileS3Gateway(Scratch + "-s3")));
      return new BindingContext(services: services.BuildServiceProvider()).ForItem("Orders");
    }
  }

  [TearDown]
  public void DeleteBucketRoot()
  {
    if (Directory.Exists(Scratch + "-s3"))
      Directory.Delete(Scratch + "-s3", recursive: true);
  }

  protected override IEnumerable<IEnumerable<S3Order>> SampleValues() =>
    [
      [new S3Order { Id = 1, Sku = "A-1" }, new S3Order { Id = 2, Sku = "B-2" }],
      [],
    ];
}
