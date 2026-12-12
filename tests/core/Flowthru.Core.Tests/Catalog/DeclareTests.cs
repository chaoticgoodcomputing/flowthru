using Flowthru.Data.Catalog;
using Flowthru.Data.Storage;
using Flowthru.Flow;
using Flowthru.Hosting;
using Flowthru.Prelude;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Flowthru.Core.Tests.Catalog;

/// <summary>
/// Single environment: <c>Declare(…)</c> turns a finished item
/// anchor into a catalog item, building the live adapter from the binding
/// description resolved against the host's configuration and roots.
/// </summary>
[TestFixture]
[Category("Catalog")]
public class DeclareTests
{
  public sealed class PipelineCatalog : CatalogAbstract
  {
    public IItem<int> Seed => Declare(Item.Of<int>("Seed").Bind(b => b.Memory()));

    // No .Bind: an intermediate, implicitly in memory.
    public IItem<int> Doubled => Declare(Item.Of<int>("Doubled"));

    public IItem<int> Result => Declare(Item.Of<int>("Result").Bind(b => b.Memory()));
  }

  [Test]
  public async Task UnboundIntermediate_RunsInMemoryEndToEnd()
  {
    PipelineCatalog? captured = null;
    var services = new ServiceCollection();
    services.AddFlowthru(b =>
    {
      b.RegisterCatalog(_ => new PipelineCatalog());
      b.RegisterFlow<PipelineCatalog>(
        "main",
        catalog =>
        {
          captured = catalog;
          catalog.Seed.Save(21).Run().GetAwaiter().GetResult();
          return FlowBuilder.CreateFlow(
            "main",
            p =>
            {
              p.AddStep<int, int>("double", x => x * 2, catalog.Seed, catalog.Doubled);
              p.AddStep<int, int>("increment", x => x + 1, catalog.Doubled, catalog.Result);
            }
          );
        }
      );
    });

    await using var sp = services.BuildServiceProvider();
    var result = await sp.GetRequiredService<IFlowthruService>().RunAsync("main");

    Assert.That(result.IsSuccess, Is.True);
    var loaded = await captured!.Result.Load().Run();
    Assert.That(((EffResult<int>.Success)loaded).Value, Is.EqualTo(43));
  }

  [Test]
  public void Declare_CachesOneItemPerProperty()
  {
    var catalog = new PipelineCatalog();

    Assert.That(catalog.Doubled, Is.SameAs(catalog.Doubled));
    Assert.That(catalog.Doubled.Label, Is.EqualTo("Doubled"));
  }

  [Test]
  public void StrictCatalog_RejectsAnItemWithNoBind()
  {
    var catalog = new StrictCatalog();

    var error = Assert.Throws<InvalidOperationException>(() => _ = catalog.Unbound);
    Assert.That(error!.Message, Does.Contain("Unbound").And.Contain(".Bind"));
  }

  public sealed class StrictCatalog : CatalogAbstract
  {
    protected override bool RequireExplicitBindings => true;

    // FT1410 reports this at build time; the runtime check stays as the
    // backstop for anchors the analyzer can't see (built outside Declare).
#pragma warning disable FT1410
    public IItem<int> Unbound => Declare(Item.Of<int>("Unbound"));
#pragma warning restore FT1410
  }

  // ── Hosting: bound roots and configuration reach the binding ──────────

  public sealed class PathCatalog : CatalogAbstract
  {
    public IItem<string> Companies =>
      Declare(
        Item.Of<string>("Companies").Bind(_ => new RecordingBinding("_01_Raw/companies.dat"))
      );

    public IItem<string> Overridden =>
      Declare(Item.Of<string>("Overridden").Bind(_ => new RecordingBinding("_01_Raw/old.dat")));
  }

  [Test]
  public void RegisteredCatalog_ResolvesBindingsAgainstBoundRootsAndConfiguration()
  {
    var configuration = new ConfigurationBuilder()
      .AddInMemoryCollection(
        new Dictionary<string, string?> { ["Flowthru:Catalog:Overridden:Path"] = "/srv/new.dat" }
      )
      .Build();
    var services = new ServiceCollection();
    services.AddFlowthru(b =>
    {
      b.UseConfiguration(configuration);
      b.BindRoot(LocalRoot.Data, "/data-root");
      b.RegisterCatalog(_ => new PathCatalog());
    });

    using var sp = services.BuildServiceProvider();
    var catalog = sp.GetRequiredService<PathCatalog>();

    Assert.That(
      AdapterPath(catalog.Companies),
      Is.EqualTo(Path.Combine("/data-root", "_01_Raw/companies.dat"))
    );
    Assert.That(AdapterPath(catalog.Overridden), Is.EqualTo("/srv/new.dat"));
  }

  [Test]
  public void BindRoot_RejectsAnEmptyDirectory()
  {
    var services = new ServiceCollection();
    Assert.Throws<ArgumentException>(
      () => services.AddFlowthru(b => b.BindRoot(LocalRoot.Data, " "))
    );
  }

  private static string AdapterPath(IItem<string> item) =>
    ((RecordingAdapter)((Item<string>)item).Storage).Path;

  /// <summary>Records the resolved path it was asked to build an adapter for.</summary>
  private sealed record RecordingBinding(string Path) : IBinding<string>
  {
    public IReadOnlyList<global::Flowthru.Data.Quality.ResourceCheck> ResourceChecks => [];
    public IReadOnlyList<global::Flowthru.Validation.Runtime.ServiceDependency> ServiceDependencies =>
      [];
    public global::Flowthru.Data.Quality.StructuralChecks<string> StructuralChecks =>
      global::Flowthru.Data.Quality.StructuralChecks<string>.Standard;
    public global::Flowthru.Data.Catalog.BindingTraits Traits =>
      global::Flowthru.Data.Catalog.BindingTraits.Default;

    public string Format => "recording";

    public IReadOnlyDictionary<string, string> Values =>
      new Dictionary<string, string> { [BindingKeys.Path] = Path };

    public IReadOnlyList<string> AcceptedKeys => [BindingKeys.Path];

    public IBinding<string> WithValues(IReadOnlyDictionary<string, string> values) =>
      this with
      {
        Path = values.GetValueOrDefault(BindingKeys.Path, Path),
      };

    // A relative path is on LocalRoot.Data, resolved from the context.
    public IStorageAdapter<string> CreateAdapter(BindingContext context) =>
      new RecordingAdapter(
        System.IO.Path.IsPathRooted(Path) ? Path : context.ResolvePath(LocalRoot.Data, Path)
      );
  }

  private sealed class RecordingAdapter(string path) : IStorageAdapter<string>
  {
    private readonly MemoryStorageAdapter<string> _inner = new();

    public string Path { get; } = path;

    public StorageTraits Traits => _inner.Traits;

    public FlowIO<string> Load() => _inner.Load();

    public FlowIO<FlowUnit> Save(string data) => _inner.Save(data);

    public FlowIO<bool> Exists() => _inner.Exists();

    public FlowIO<ValidationResult> ProbeSample(int sampleSize) => _inner.ProbeSample(sampleSize);

    public FlowIO<ValidationResult> ProbeAllRows() => _inner.ProbeAllRows();

    public FlowIO<ValidationResult> ProbeWriteTarget() => _inner.ProbeWriteTarget();
  }

  public sealed class LabelCatalog : CatalogAbstract
  {
    public IItem<int> Answer =>
      Declare(Item.Of<int>("Answer").Bind(_ => new LabelCapturingBinding()));
  }

  [Test]
  public void Declare_GivesTheAdapterBuilderTheItemLabel()
  {
    var catalog = new LabelCatalog();

    _ = catalog.Answer;

    Assert.That(LabelCapturingBinding.LastLabel, Is.EqualTo("Answer"));
  }

  [Test]
  public void ForItem_KeepsEverythingElseAndSetsTheLabel()
  {
    var context = new BindingContext().WithRoot(LocalRoot.Data, "/data-root");

    var forItem = context.ForItem("Companies");

    Assert.That(forItem.ItemLabel, Is.EqualTo("Companies"));
    Assert.That(forItem.DirectoryOf(LocalRoot.Data), Is.EqualTo("/data-root"));
    Assert.That(context.ItemLabel, Is.Null);
  }

  /// <summary>Records the item label it was asked to build an adapter for.</summary>
  private sealed record LabelCapturingBinding : IBinding<int>
  {
    public IReadOnlyList<global::Flowthru.Data.Quality.ResourceCheck> ResourceChecks => [];
    public IReadOnlyList<global::Flowthru.Validation.Runtime.ServiceDependency> ServiceDependencies =>
      [];
    public global::Flowthru.Data.Quality.StructuralChecks<int> StructuralChecks =>
      global::Flowthru.Data.Quality.StructuralChecks<int>.Standard;
    public global::Flowthru.Data.Catalog.BindingTraits Traits =>
      global::Flowthru.Data.Catalog.BindingTraits.Default;

    public static string? LastLabel { get; private set; }

    public string Format => "label-capturing";

    public IReadOnlyDictionary<string, string> Values { get; } = new Dictionary<string, string>();

    public IReadOnlyList<string> AcceptedKeys => [];

    public IBinding<int> WithValues(IReadOnlyDictionary<string, string> values) => this;

    public IStorageAdapter<int> CreateAdapter(BindingContext context)
    {
      LastLabel = context.ItemLabel;
      return new MemoryStorageAdapter<int>();
    }
  }
}
