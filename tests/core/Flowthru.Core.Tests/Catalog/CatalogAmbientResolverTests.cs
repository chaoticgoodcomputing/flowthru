using Flowthru.Data.Catalog;
using Flowthru.Data.Schema;
using Flowthru.Data.Storage;
using Flowthru.Hosting;
using Flowthru.Prelude;
using Microsoft.Extensions.DependencyInjection;

namespace Flowthru.Core.Tests.Catalog;

[FlowthruSchema]
public partial record AmbientRow
{
  [SerializedLabel("id")]
  public required int Id { get; init; }

  [SerializedLabel("payload")]
  public required string Payload { get; init; }
}

/// <summary>
/// A declared item's binding resolves non-filesystem URIs with the catalog's
/// <see cref="IStorageMediumResolver"/> (the DI-resolved one when the host
/// attaches it), so a binding needs no per-item resolver.
/// </summary>
[TestFixture]
public class CatalogAmbientResolverTests
{
  [Test]
  public void Declare_WithCatalogResolver_ResolvesTheBindingsUriThroughIt()
  {
    // The catalog is constructed with a resolver; a binding whose path is
    // "custom://..." resolves through it.
    var resolver = new StorageMediumResolver(
      new IStorageMediumProvider[] { new FakeMediumProvider("custom") }
    );
    var catalog = new ResolverAwareCatalog(resolver);

    // Outside Declare, no ambient is set.
    Assert.That(StorageMediumResolver.Current, Is.Null);

    var item = catalog.SingletonItem;

    Assert.That(item, Is.Not.Null);
    Assert.That(item.Label, Is.EqualTo("SingletonItem"));

    // After Declare returns, no ambient is left behind.
    Assert.That(
      StorageMediumResolver.Current,
      Is.Null,
      "No ambient scope may leak out of Declare."
    );
  }

  [Test]
  public void Declare_WithoutCatalogResolver_FallsBackToFilesystem()
  {
    // A catalog constructed without a resolver behaves as before — only
    // bare paths and file:// resolve; non-file schemes throw with the
    // standard diagnostic.
    var catalog = new ResolverlessCatalog();

    // Bare-path items still resolve.
    Assert.That(catalog.LocalItem, Is.Not.Null);

    // Non-file items throw with the schema diagnostic.
    Assert.Throws<InvalidOperationException>(() => _ = catalog.RemoteItem);
  }

  [Test]
  public void DICatalog_ResolvedThroughFlowthruService_ReceivesAmbientResolver()
  {
    // End-to-end DI: register a fake-scheme provider, then a catalog that
    // declares an item with a non-file URI. The catalog must transparently
    // pick up the resolver from DI so .AtPath("custom://...") works.
    var services = new ServiceCollection();
    services.AddSingleton<IStorageMediumProvider>(new FakeMediumProvider("custom"));
    services.AddFlowthru(b =>
      b.RegisterCatalog<DIResolverAwareCatalog>(sp => new DIResolverAwareCatalog(
        sp.GetRequiredService<IStorageMediumResolver>()
      ))
    );
    var sp = services.BuildServiceProvider();

    var catalog = sp.GetRequiredService<DIResolverAwareCatalog>();
    var item = catalog.RemoteItem;

    Assert.That(item, Is.Not.Null);
    Assert.That(item.Label, Is.EqualTo("RemoteItem"));
  }

  // ── Test catalogs ─────────────────────────────────────────────────────────

  private sealed class ResolverAwareCatalog : CatalogAbstract
  {
    public ResolverAwareCatalog(IStorageMediumResolver resolver)
      : base(resolver: resolver) { }

    public IItem<AmbientRow> SingletonItem =>
      Declare(
        Item.Of<AmbientRow>("SingletonItem")
          .Bind(b => b.Json().AtPath("custom://endpoint/data.json"))
      );
  }

  private sealed class ResolverlessCatalog : CatalogAbstract
  {
    public IItem<IEnumerable<AmbientRow>> LocalItem =>
      Declare(
        Item.Of<IEnumerable<AmbientRow>>("LocalItem").Bind(b => b.Json().AtPath("/tmp/local.json"))
      );

    public IItem<AmbientRow> RemoteItem =>
      Declare(
        Item.Of<AmbientRow>("RemoteItem")
          .Bind(b => b.Json().AtPath("https://example.com/data.json"))
      );
  }

  private sealed class DIResolverAwareCatalog : CatalogAbstract
  {
    public DIResolverAwareCatalog(IStorageMediumResolver resolver)
      : base(resolver: resolver) { }

    public IItem<AmbientRow> RemoteItem =>
      Declare(
        Item.Of<AmbientRow>("RemoteItem").Bind(b => b.Json().AtPath("custom://endpoint/data.json"))
      );
  }

  // ── Fakes ─────────────────────────────────────────────────────────────────

  private sealed class FakeMediumProvider : IStorageMediumProvider
  {
    private readonly string _scheme;

    public FakeMediumProvider(string scheme) => _scheme = scheme;

    public bool CanHandle(Uri uri) =>
      uri.Scheme.Equals(_scheme, StringComparison.OrdinalIgnoreCase);

    public IStorageMedium Create(Uri uri) => new FakeMedium(uri);
  }

  private sealed class FakeMedium : IStorageMedium
  {
    public Uri Uri { get; }

    public FakeMedium(Uri uri) => Uri = uri;

    public StorageTraits Traits => new();

    public FlowIO<Stream> ReadStream() =>
      FlowIO.LiftAsync<Stream>(_ => throw new NotImplementedException("Test fake."));

    public FlowIO<FlowUnit> WriteStream(Stream stream) =>
      FlowIO.LiftAsync<FlowUnit>(_ => throw new NotImplementedException());

    public FlowIO<bool> Exists() => FlowIO.Pure(true);
  }
}
