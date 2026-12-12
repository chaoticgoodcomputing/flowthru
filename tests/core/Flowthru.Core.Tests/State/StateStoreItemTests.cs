using System.Reflection;
using Flowthru.Caching;
using Flowthru.Data.Catalog;
using Flowthru.Data.Schema;
using Flowthru.Data.Storage;
using Flowthru.Flow;
using Flowthru.Hosting;
using Flowthru.Prelude;
using Flowthru.State;
using Flowthru.Tests.Kits.Catalog;
using Flowthru.Validation.PreFlight;
using Microsoft.Extensions.DependencyInjection;
using static Flowthru.Core.Tests.State.Where;

namespace Flowthru.Core.Tests.State;

/// <summary>The environments a state catalog binds its stores for.</summary>
public abstract record Where : IClosedEnvironment
{
  private Where() { }

  public sealed record Laptop : Where;

  public sealed record Server : Where;
}

/// <summary>
/// A state store that differs per environment is a catalog item: declared in
/// a small catalog with <c>.Bind((env, b) =&gt; env switch { … })</c> and handed
/// to <c>UseCacheStorage</c> / <c>UseRecordedMetadataStorage</c>.
/// </summary>
[TestFixture]
[Category("State")]
[NonParallelizable]
public class StateStoreItemTests
{
  public sealed record Row(int Id) : IStructuredSerializable;

  /// <summary>The host's state, a local file per environment, under LocalRoot.Data.</summary>
  public sealed class StateCatalog : CatalogAbstract<Where>
  {
    public IItem<CacheManifest> Cache =>
      Declare(
        Item.Of<CacheManifest>("State.Cache")
          .Bind(
            (env, b) =>
              env switch
              {
                Laptop => b.Json().OnLocal(LocalRoot.Data).At("laptop/cache.json"),
                Server => b.Json().OnLocal(LocalRoot.Data).At("server/cache.json"),
              }
          )
      );

    public IItem<RecordedMetadata> Metadata =>
      Declare(
        Item.Of<RecordedMetadata>("State.Metadata")
          .Persistent()
          .Bind(
            (env, b) =>
              env switch
              {
                Laptop => b.Json().OnLocal(LocalRoot.Data).At("laptop/metadata.json"),
                Server => b.Json().OnLocal(LocalRoot.Data).At("server/metadata.json"),
              }
          )
      );
  }

  public sealed class DataCatalog : CatalogAbstract
  {
    public IItem<IEnumerable<Row>> Input =>
      Declare(
        Item.Of<IEnumerable<Row>>("Input")
          .Bind(b => b.Json().OnLocal(LocalRoot.Data).At("input.json"))
      );

    public IItem<IEnumerable<Row>> Output =>
      Declare(
        Item.Of<IEnumerable<Row>>("Output")
          .Bind(b => b.Json().OnLocal(LocalRoot.Data).At("output.json"))
      );
  }

  private string _dir = null!;

  [SetUp]
  public void SetUp()
  {
    _dir = Path.Combine(Path.GetTempPath(), $"flowthru-state-items-{Guid.NewGuid():N}");
    Directory.CreateDirectory(_dir);
    File.WriteAllText(Path.Combine(_dir, "input.json"), "[{\"Id\":1}]");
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

  private ServiceProvider Host(string environment, Action<IFlowthruBuilder>? state = null)
  {
    var services = new ServiceCollection();
    services.AddFlowthru(b =>
    {
      b.BindRoot(LocalRoot.Data, _dir);
      b.RegisterCatalog<StateCatalog>().SelectEnvironment(environment);
      b.RegisterCatalog(_ => new DataCatalog());
      b.RegisterFlow<DataCatalog>(
        "main",
        c =>
          FlowBuilder.CreateFlow(
            "main",
            p =>
              p.AddStep(
                "copy",
                (IEnumerable<Row> rows) => rows,
                c.Input,
                c.Output,
                codeVersion: "1"
              )
          )
      );
      if (state is null)
      {
        b.UseCacheStorage(sp => sp.GetRequiredService<StateCatalog>().Cache);
        b.UseRecordedMetadataStorage(sp => sp.GetRequiredService<StateCatalog>().Metadata);
      }
      else
        state(b);
    });
    return services.BuildServiceProvider();
  }

  [TestCase("Laptop", "laptop", "server")]
  [TestCase("Server", "server", "laptop")]
  public async Task StateItemsBoundPerEnvironment_StoreTheSelectedEnvironmentsState(
    string environment,
    string used,
    string unused
  )
  {
    using var host = Host(environment);

    var result = await host.GetRequiredService<IFlowthruService>().RunAsync("main");

    Assert.That(result.IsSuccess, Is.True, () => result.ToString());
    Assert.That(File.Exists(Path.Combine(_dir, used, "cache.json")), Is.True, "cache manifest");
    // The run locks the recorded metadata where the selected environment
    // binds it; the document itself is written once there is state to record.
    Assert.That(
      File.Exists(Path.Combine(_dir, used, "metadata.json.lock")),
      Is.True,
      "recorded metadata's lock"
    );
    Assert.That(Directory.Exists(Path.Combine(_dir, unused)), Is.False);
  }

  [Test]
  public async Task ARunLocksTheRecordedMetadataItemsStore_BesideTheDocument()
  {
    using var host = Host("Server");

    var result = await host.GetRequiredService<IFlowthruService>().RunAsync("main");

    Assert.That(result.IsSuccess, Is.True, () => result.ToString());
    Assert.That(File.Exists(Path.Combine(_dir, "server", "metadata.json.lock")), Is.True);
  }

  [Test]
  public async Task ACachedRunReadsTheStateItemsManifest()
  {
    using (var first = Host("Laptop"))
      Assert.That(
        (await first.GetRequiredService<IFlowthruService>().RunAsync("main")).IsSuccess,
        Is.True
      );

    using var second = Host("Laptop");
    var manifest = await second.GetRequiredService<IItem<CacheManifest>>().Load().Run();

    Assert.That(manifest, Is.InstanceOf<EffResult<CacheManifest>.Success>());
    Assert.That(
      ((EffResult<CacheManifest>.Success)manifest).Value.Steps.Keys,
      Does.Contain("copy")
    );
  }

  [Test]
  public async Task AMetadataItemWhoseStoreCantLock_IsRefusedAtPreFlight()
  {
    var unlockable = FakeStateStores.Document(new UnlockableStore(), "State.Metadata");
    using var host = Host(
      "Laptop",
      b =>
        b.UseCacheStorage(sp => sp.GetRequiredService<StateCatalog>().Cache)
          .UseRecordedMetadataStorage(_ => unlockable)
    );

    var result = await host.GetRequiredService<IFlowthruService>().RunAsync("main");

    Assert.That(result.IsSuccess, Is.False);
    Assert.That(result.ToString(), Does.Contain(nameof(PreFlightError.StateStoreCannotLock)));
  }

  [TestCase(false)]
  [TestCase(true)]
  public async Task AMetadataItemNotDeclaredPersistent_IsRefusedAtPreFlight(bool dryRun)
  {
    var inMemory = TestItems.Bind(Item.Of<RecordedMetadata>("State.Metadata"));
    using var host = Host(
      "Laptop",
      b =>
        b.UseCacheStorage(sp => sp.GetRequiredService<StateCatalog>().Cache)
          .UseRecordedMetadataStorage(_ => inMemory)
    );

    var service = host.GetRequiredService<IFlowthruService>();
    var result = dryRun
      ? await service.RunAsync("main", new ExecutionOptions { DryRun = DryRunOption.On })
      : await service.RunAsync("main");

    Assert.That(result.IsSuccess, Is.False);
    Assert.That(
      result.ToString(),
      Does.Contain(nameof(PreFlightError.RecordedMetadataNotPersistent))
    );
    Assert.That(File.Exists(Path.Combine(_dir, "output.json")), Is.False);
  }

  [Test]
  public async Task AMetadataStoreThatRefusesItself_IsRefusedAtPreFlight_WithoutBeingRead()
  {
    var store = new RefusingStore("The model doesn't map the state table.");
    var refusing = FakeStateStores.Document(store, "State.Metadata");
    using var host = Host(
      "Laptop",
      b =>
        b.UseCacheStorage(sp => sp.GetRequiredService<StateCatalog>().Cache)
          .UseRecordedMetadataStorage(_ => refusing)
    );

    var result = await host.GetRequiredService<IFlowthruService>().RunAsync("main");

    Assert.That(result.IsSuccess, Is.False);
    Assert.That(result.ToString(), Does.Contain(nameof(PreFlightError.StateStoreUnusable)));
    Assert.That(result.ToString(), Does.Contain("doesn't map the state table"));
    Assert.That(store.Reads, Is.Zero);
  }

  [Test]
  public async Task ACacheManifestStoreThatRefusesItself_IsRefusedAtPreFlight()
  {
    var refusing = TestItems.Bind(
      Item.Of<CacheManifest>("State.Cache")
        .Bind(b => b.Json().On(new FakeStateMedium(new RefusingStore("No state table."))))
    );
    using var host = Host(
      "Laptop",
      b =>
        b.UseCacheStorage(_ => refusing)
          .UseRecordedMetadataStorage(sp => sp.GetRequiredService<StateCatalog>().Metadata)
    );

    var result = await host.GetRequiredService<IFlowthruService>().RunAsync("main");

    Assert.That(result.IsSuccess, Is.False);
    Assert.That(result.ToString(), Does.Contain(nameof(PreFlightError.StateStoreUnusable)));
  }

  [Test]
  public void BothStateStores_HaveTheSameOverloads_AsBuilderExtensions()
  {
    static string[] Shapes(string name) =>
      typeof(FlowthruBuilderExtensions)
        .GetMethods(BindingFlags.Public | BindingFlags.Static)
        .Where(m => m.Name == name)
        .Select(m => m.GetParameters()[1].ParameterType.GetGenericTypeDefinition().Name)
        .Order()
        .ToArray();

    Assert.That(typeof(IFlowthruBuilder).GetMethod("UseCacheStorage"), Is.Null);
    Assert.That(Shapes("UseCacheStorage"), Is.EqualTo(new[] { "Func`2", "Func`2" }));
    Assert.That(Shapes("UseRecordedMetadataStorage"), Is.EqualTo(Shapes("UseCacheStorage")));
  }
}
