using Flowthru.Data.Catalog;
using Flowthru.Tests.Kits.Catalog;

namespace Flowthru.Extensions.AWS.S3.Tests.Laws;

/// <summary>
/// Runs <see cref="IBindingLaws{T}"/> against a file binding on
/// <see cref="S3Medium"/>: the bucket and key are the binding's values, so
/// configuration can move the object.
/// </summary>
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
}
