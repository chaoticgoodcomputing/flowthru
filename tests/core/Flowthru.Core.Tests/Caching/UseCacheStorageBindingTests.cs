using Flowthru.Caching;
using Flowthru.Data.Catalog;
using Flowthru.Hosting;
using Flowthru.Prelude;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Flowthru.Core.Tests.Caching;

/// <summary>
/// The cache manifest item is declared with a binding description, like any
/// catalog item: <c>UseCacheStorage(b =&gt; b.Json().AtPath(…))</c>.
/// </summary>
[TestFixture]
[Category("Caching")]
public class UseCacheStorageBindingTests
{
  private string _tempDir = null!;

  [SetUp]
  public void SetUp()
  {
    _tempDir = Path.Combine(Path.GetTempPath(), $"flowthru-cache-binding-{Guid.NewGuid():N}");
    Directory.CreateDirectory(_tempDir);
  }

  [TearDown]
  public void TearDown()
  {
    if (Directory.Exists(_tempDir))
      Directory.Delete(_tempDir, recursive: true);
  }

  private static ServiceProvider Host(Action<IFlowthruBuilder> configure)
  {
    var services = new ServiceCollection();
    services.AddFlowthru(configure);
    return services.BuildServiceProvider();
  }

  private static async Task SaveEmptyManifest(IItem<CacheManifest> item)
  {
    var saved = await item.Save(CacheManifest.Empty).Run();
    Assert.That(saved, Is.InstanceOf<EffResult<FlowUnit>.Success>());
  }

  [Test]
  public async Task UseCacheStorage_WithABinding_WritesTheManifestWhereTheBindingSays()
  {
    var path = Path.Combine(_tempDir, "manifest.json");
    using var sp = Host(b => b.UseCacheStorage(c => c.Json().AtPath(path)));

    var item = sp.GetRequiredService<IItem<CacheManifest>>();
    await SaveEmptyManifest(item);

    Assert.That(item.Label, Is.EqualTo("flowthru.cache"));
    Assert.That(File.Exists(path), Is.True);
  }

  [Test]
  public async Task UseCacheStorage_WithABinding_TakesAPathOverrideFromConfiguration()
  {
    var overridden = Path.Combine(_tempDir, "overridden.json");
    var configuration = new ConfigurationBuilder()
      .AddInMemoryCollection(
        new Dictionary<string, string?> { ["Flowthru:Catalog:flowthru.cache:Path"] = overridden }
      )
      .Build();
    using var sp = Host(b =>
      b.UseConfiguration(configuration)
        .UseCacheStorage(c => c.Json().AtPath(Path.Combine(_tempDir, "declared.json")))
    );

    await SaveEmptyManifest(sp.GetRequiredService<IItem<CacheManifest>>());

    Assert.That(File.Exists(overridden), Is.True);
  }

  [Test]
  public async Task UseCacheStorage_OnARoot_ResolvesUnderTheRootTheHostBinds()
  {
    var state = LocalRoot.Named("State");
    var stateDirectory = Path.Combine(_tempDir, "state");
    using var sp = Host(b =>
      b.BindRoot(LocalRoot.Data, Path.Combine(_tempDir, "data"))
        .BindRoot(state, stateDirectory)
        .UseCacheStorage(c => c.Json().OnLocal(state).At("cache/manifest.json"))
    );

    await SaveEmptyManifest(sp.GetRequiredService<IItem<CacheManifest>>());

    Assert.That(File.Exists(Path.Combine(stateDirectory, "cache", "manifest.json")), Is.True);
  }
}
