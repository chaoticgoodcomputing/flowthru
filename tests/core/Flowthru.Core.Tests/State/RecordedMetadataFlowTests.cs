using Flowthru.Caching;
using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;
using Flowthru.Data.Schema;
using Flowthru.Data.Storage;
using Flowthru.Flow;
using Flowthru.Hosting;
using Flowthru.State;
using Microsoft.Extensions.DependencyInjection;

namespace Flowthru.Core.Tests.State;

/// <summary>
/// The recorded-metadata item through the host: each catalog's invalid marks
/// land in the document its Catalog Developer bound, and a document this
/// Flowthru can't use fails the run before any step and is left as it is.
/// </summary>
[TestFixture]
[Category("State")]
[NonParallelizable]
public class RecordedMetadataFlowTests
{
  public sealed record Row(string Id, decimal Rating) : IStructuredSerializable;

  public sealed record Summary(decimal Rating) : IStructuredSerializable;

  /// <summary>Marks Out invalid on a negative rating: its binding doesn't stage writes.</summary>
  public sealed class RatedCatalog(string dir, string? metadataPath) : CatalogAbstract
  {
    public IItem<IEnumerable<Row>> In =>
      Declare(
        Item.Of<IEnumerable<Row>>("In").Bind(b => b.Json().AtPath(Path.Combine(dir, "in.json")))
      );

    public IItem<Summary> Out =>
      Declare(
        Item.Of<Summary>("Out")
          .Check(
            condition: s => s.Rating >= 0m,
            label: "rating should not be negative",
            at: CheckAt.AfterWrite
          )
          .Bind(_ => new UnstagedJson<Summary>(Path.Combine(dir, "out.json")))
      );

    protected override IBinding<RecordedMetadata>? BindRecordedMetadata(
      BindingBuilder<RecordedMetadata> b
    ) => metadataPath is null ? null : b.Json().AtPath(metadataPath);
  }

  /// <summary>A JSON document written straight to its file, never staged.</summary>
  private sealed record UnstagedJson<T>(string Path) : IBinding<T>
    where T : notnull, IStructuredSerializable
  {
    public IReadOnlyList<Flowthru.Data.Quality.ResourceCheck> ResourceChecks => [];

    public IReadOnlyList<Flowthru.Validation.Runtime.ServiceDependency> ServiceDependencies => [];

    public Flowthru.Data.Quality.StructuralChecks<T> StructuralChecks =>
      Flowthru.Data.Quality.StructuralChecks<T>.Standard;

    public BindingTraits Traits => BindingTraits.Default;

    public string Format => "unstaged-json";

    public IReadOnlyDictionary<string, string> Values { get; } = new Dictionary<string, string>();

    public IBinding<T> WithValues(IReadOnlyDictionary<string, string> values) => this;

    public IStorageAdapter<T> CreateAdapter(BindingContext context) =>
      new SingletonJsonAdapter<T>(Path);
  }

  private string _dir = null!;

  [SetUp]
  public void SetUp()
  {
    _dir = Path.Combine(Path.GetTempPath(), $"flowthru-metadata-flow-{Guid.NewGuid():N}");
    Directory.CreateDirectory(_dir);
    File.WriteAllText(PathOf("in.json"), """[{"Id":"A","Rating":-1}]""");
  }

  [TearDown]
  public void TearDown()
  {
    try
    {
      Directory.Delete(_dir, recursive: true);
    }
    catch (IOException) { }
  }

  private string PathOf(string name) => Path.Combine(_dir, name);

  private async Task<FlowResult> RunAsync(string? catalogMetadataPath)
  {
    using var sp = new ServiceCollection()
      .AddFlowthru(b =>
      {
        b.RegisterCatalog(_ => new RatedCatalog(_dir, catalogMetadataPath));
        b.RegisterFlow<RatedCatalog>(
          "main",
          c =>
            FlowBuilder.CreateFlow(
              "main",
              p =>
                p.AddStep(
                  "summarize",
                  (IEnumerable<Row> r) => new Summary(r.Sum(x => x.Rating)),
                  c.In,
                  c.Out,
                  codeVersion: null
                )
            )
        );
        b.UseCacheStorage(_ =>
          ItemFactory.Singleton.Json<CacheManifest>("flowthru.cache", PathOf("cache.json"))
        );
        b.UseRecordedMetadataStorage(_ =>
          ItemFactory.Singleton.Json<RecordedMetadata>("flowthru.metadata", PathOf("metadata.json"))
        );
      })
      .BuildServiceProvider();
    return await sp.GetRequiredService<IFlowthruService>().RunAsync();
  }

  [Test]
  public async Task AMark_LandsInTheHostsRecordedMetadata_WhenTheCatalogDoesntRebindIt()
  {
    var result = await RunAsync(catalogMetadataPath: null);

    Assert.That(result.IsSuccess, Is.False);
    Assert.That(File.ReadAllText(PathOf("metadata.json")), Does.Contain("\"Out\""));
  }

  [Test]
  public async Task AMark_LandsWhereTheCatalogDeveloperBoundTheRecordedMetadata()
  {
    var result = await RunAsync(catalogMetadataPath: PathOf("state/rated.json"));

    Assert.That(result.IsSuccess, Is.False);
    Assert.That(File.ReadAllText(PathOf("state/rated.json")), Does.Contain("\"Out\""));
    Assert.That(File.Exists(PathOf("metadata.json")), Is.False);
  }

  [TestCase("""{ "SchemaVersion": 99, "InvalidItems": {} }""", "newer Flowthru")]
  [TestCase("""{ "SchemaVersion": 1, "InvalidItems": { "Out": { "Che""", "Reading it failed")]
  public async Task ARecordedMetadataDocumentItCantUse_FailsPreFlight_AndIsLeftAsItIs(
    string content,
    string expected
  )
  {
    File.WriteAllText(PathOf("metadata.json"), content);

    var result = await RunAsync(catalogMetadataPath: null);

    Assert.That(result.PreFlightFailed, Is.True);
    Assert.That(result.FirstFailure?.Error.Message, Does.Contain(expected));
    Assert.That(File.Exists(PathOf("out.json")), Is.False, "no step ran");
    Assert.That(File.ReadAllText(PathOf("metadata.json")), Is.EqualTo(content));
  }
}
