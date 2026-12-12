using Flowthru.Data.Catalog;
using Flowthru.Tests.Kits;
using Flowthru.Tests.Kits.Prelude;

namespace Flowthru.Extensions.AWS.S3.Tests.Laws;

/// <summary>Runs <see cref="IAndLaws"/> against <see cref="S3Medium"/>.</summary>
[LawsSubject(typeof(S3Medium))]
[TestFixture]
[Category("AwsS3")]
public class S3MediumAndLaws : IAndLaws
{
  protected override object CreateSubject() =>
    MediumHalf(
      Item.Of<IEnumerable<S3Order>>("Orders")
        .Bind(b => b.Json().OnS3("demo").At("orders.json"))
        .Binding!
    );
}
