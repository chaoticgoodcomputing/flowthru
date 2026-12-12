using Flowthru.Data.Catalog;
using Flowthru.Data.Storage.Http;
using Flowthru.Tests.Kits;
using Flowthru.Tests.Kits.Catalog;
using Microsoft.Extensions.DependencyInjection;

namespace Flowthru.Extensions.Http.Tests.Laws;

/// <summary>
/// Runs <see cref="IBindingLaws{T}"/> against a file binding on
/// <see cref="HttpMedium"/>: the medium's base URI and path are the binding's
/// values, so configuration can move the resource.
/// </summary>
[LawsSubject(typeof(HttpMedium))]
[TestFixture]
[Category("Http")]
public class HttpFileBindingLaws : IBindingLaws<IEnumerable<HttpBackedRow>>
{
  protected override IBinding<IEnumerable<HttpBackedRow>> CreateBinding() =>
    Item.Of<IEnumerable<HttpBackedRow>>("Rows")
      .Bind(b => b.Json().OnHttp("https://example.com/data/").At("rows.json"))
      .Binding!;

  protected override IReadOnlyDictionary<string, string> ChangedValues() =>
    new Dictionary<string, string>
    {
      [HttpMedium.BaseUriKey] = "https://example.org/elsewhere/",
      [BindingKeys.Path] = "other/rows.json",
    };

  /// <summary>A host that registered the HTTP medium factory, as <c>UseHttp()</c> does.</summary>
  protected override BindingContext Context =>
    new BindingContext(
      services: new ServiceCollection()
        .AddSingleton<IStorageMediumFactory<HttpMedium>>(
          new HttpMediumFactory(new HttpClient(), cache: null, maxConcurrentRequestsPerHost: 4)
        )
        .BuildServiceProvider()
    ).ForItem("Rows");
}
