using Flowthru.Data.Catalog;
using Flowthru.Tests.Kits;
using Flowthru.Tests.Kits.Prelude;

namespace Flowthru.Extensions.Http.Tests.Laws;

/// <summary>Runs <see cref="IAndLaws"/> against <see cref="HttpMedium"/>.</summary>
[LawsSubject(typeof(HttpMedium))]
[TestFixture]
[Category("Http")]
public class HttpMediumAndLaws : IAndLaws
{
  protected override object CreateSubject() =>
    MediumHalf(
      Item.Of<IEnumerable<HttpBackedRow>>("Rows")
        .Bind(b => b.Json().OnHttp("https://example.com/data/").At("rows.json"))
        .Binding!
    );
}
