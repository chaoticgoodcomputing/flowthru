using Flowthru.Data.Catalog;
using Flowthru.Data.Storage;
using Flowthru.Data.Storage.Http;
using Flowthru.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Flowthru.Extensions.Http.Tests;

/// <summary>
/// <c>b.Format().OnHttp(baseUri).At(path)</c>: an inspectable, read-only
/// location whose live medium comes from what <c>UseHttp()</c> registered.
/// </summary>
[TestFixture]
[Category("Http")]
public class HttpMediumTests
{
  private static FileBinding<
    IEnumerable<HttpBackedRow>,
    JsonArrayFormat<HttpBackedRow>,
    HttpMedium
  > Rows(string baseUri = "https://example.com/data/", string path = "rows.json") =>
    (FileBinding<IEnumerable<HttpBackedRow>, JsonArrayFormat<HttpBackedRow>, HttpMedium>)
      Item.Of<IEnumerable<HttpBackedRow>>("Rows")
        .Bind(b => b.Json().OnHttp(baseUri).At(path))
        .Binding!;

  private static ServiceProvider Host(Action<IFlowthruBuilder> configure)
  {
    var services = new ServiceCollection();
    services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
    services.AddFlowthru(configure);
    return services.BuildServiceProvider();
  }

  // ── description ───────────────────────────────────────────────────────────

  [TestCase("https://example.com/data/", "rows.json")]
  [TestCase("https://example.com/data", "rows.json")]
  [TestCase("https://example.com/data/", "/rows.json")]
  public void TheAddress_JoinsThePathUnderTheBase(string baseUri, string path)
  {
    Assert.That(
      Rows(baseUri, path).MediumPart.Location,
      Is.EqualTo("https://example.com/data/rows.json")
    );
  }

  [Test]
  public void Description_NamesTheBaseAndPath()
  {
    Assert.That(
      Rows().Values,
      Is.EquivalentTo(
        new Dictionary<string, string>
        {
          ["BaseUri"] = "https://example.com/data/",
          ["Path"] = "rows.json",
        }
      )
    );
  }

  [Test]
  public void Configuration_RepointsTheBase_AndThePathIsntResolvedAgainstTheDataRoot()
  {
    var configuration = new ConfigurationBuilder()
      .AddInMemoryCollection(
        new Dictionary<string, string?>
        {
          ["Flowthru:Catalog:Rows:BaseUri"] = "http://mirror.example/",
        }
      )
      .Build();

    var resolved =
      (FileBinding<IEnumerable<HttpBackedRow>, JsonArrayFormat<HttpBackedRow>, HttpMedium>)
        new BindingContext(configuration: configuration).WithRoot(LocalRoot.Data, "/data-root").Resolve(
          "Rows",
          Rows()
        );

    Assert.That(resolved.MediumPart.Location, Is.EqualTo("http://mirror.example/rows.json"));
  }

  [TestCase("ftp://example.com/")]
  [TestCase("data/")]
  public void ABaseThatIsntAnHttpUri_Throws(string baseUri)
  {
    Assert.That(() => Rows(baseUri), Throws.ArgumentException.With.Message.Contain("http"));
  }

  [TestCase(" ")]
  [TestCase("https://other.example/rows.json")]
  public void APathThatIsBlankOrAUri_Throws(string path)
  {
    Assert.That(() => Rows(path: path), Throws.ArgumentException);
  }

  [Test]
  public void AConfiguredBaseThatIsntAnHttpUri_NamesTheKey()
  {
    Assert.That(
      () =>
        Rows().MediumPart.WithValues(new Dictionary<string, string> { ["BaseUri"] = "s3://x/" }),
      Throws.InvalidOperationException.With.Message.Contain("'BaseUri'")
    );
  }

  // ── capabilities ──────────────────────────────────────────────────────────

  [Test]
  public void AWebResource_IsReadOnly()
  {
    Assert.That(typeof(IWritableMedium).IsAssignableFrom(typeof(HttpMedium)), Is.False);
    Assert.That(typeof(IByteAddressableBinding).IsAssignableFrom(typeof(HttpMedium)), Is.False);
  }

  // ── the live medium ───────────────────────────────────────────────────────

  [Test]
  public void UseHttp_BuildsAPlainMedium()
  {
    using var sp = Host(b => b.UseHttp());

    var medium = Rows().MediumPart.CreateMedium(new BindingContext(services: sp));

    Assert.That(medium, Is.InstanceOf<HttpStorageMedium>());
  }

  [Test]
  public void UseHttp_WithACache_BuildsACachedMedium()
  {
    var cacheDir = Path.Combine(Path.GetTempPath(), $"flowthru-http-cache-cfg-{Guid.NewGuid():N}");
    try
    {
      using var sp = Host(b =>
        b.UseHttp(http => http.Cache = new HttpCacheOptions { Directory = cacheDir })
      );

      var medium = Rows().MediumPart.CreateMedium(new BindingContext(services: sp));

      Assert.That(medium, Is.InstanceOf<CachedHttpStorageMedium>());
    }
    finally
    {
      if (Directory.Exists(cacheDir))
        Directory.Delete(cacheDir, recursive: true);
    }
  }

  [Test]
  public void WithoutUseHttp_TheItemFails_NamingTheRegistration()
  {
    using var sp = Host(_ => { });

    Assert.That(
      () => Rows().CreateAdapter(new BindingContext(services: sp).ForItem("Rows")),
      Throws
        .InvalidOperationException.With.Message.Contain("UseHttp()")
        .And.Message.Contain("'Rows'")
    );
  }

  [Test]
  public void TheHttpMedium_OnlyReads() =>
    // Steps can't write it: FT1425 at build time, FT3013 at pre-flight.
    Assert.That(typeof(IWritableMedium).IsAssignableFrom(typeof(HttpMedium)), Is.False);
}
