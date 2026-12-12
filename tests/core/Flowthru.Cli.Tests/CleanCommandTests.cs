using Flowthru.Caching;
using Flowthru.Data.Catalog;
using Flowthru.Data.Schema;
using Flowthru.Data.Storage;
using Flowthru.Flow;
using Flowthru.Hosting;
using Flowthru.Prelude;
using Flowthru.State;
using Microsoft.Extensions.DependencyInjection;

namespace Flowthru.Cli.Tests;

/// <summary>
/// <c>flowthru clean</c>: shows which owned namespaces it would drop, drops
/// them with <c>--apply</c>, never drops one Flowthru doesn't own, and
/// <c>clean adopt</c> records ownership without dropping anything.
/// </summary>
[TestFixture]
[NonParallelizable]
public class CleanCommandTests
{
  public sealed record Row(string Id) : IStructuredSerializable;

  /// <summary>The namespaces a fake server holds, each with an object ID.</summary>
  public sealed class FakeServer
  {
    private long _nextId = 100;

    public Dictionary<string, long> Namespaces { get; } = new(StringComparer.Ordinal);

    public long Create(string name) => Namespaces[name] = ++_nextId;
  }

  private sealed class Store<T>(FakeServer server, string name)
    : IStorageAdapter<T>,
      ISupportsProvisioning
  {
    private readonly MemoryStorageAdapter<T> _data = new();

    public StorageTraits Traits => _data.Traits;

    public StorageNamespace? Namespace => new($"fake|{name}", $"schema \"{name}\"");

    public FlowIO<T> Load() => _data.Load();

    public FlowIO<FlowUnit> Save(T data) => _data.Save(data);

    public FlowIO<bool> Exists() => _data.Exists();

    public FlowIO<ValidationResult> ProbeSample(int sampleSize) =>
      FlowIO.Pure(ValidationResult.Success());

    public FlowIO<ValidationResult> ProbeAllRows() => FlowIO.Pure(ValidationResult.Success());

    public FlowIO<ValidationResult> ProbeWriteTarget() => FlowIO.Pure(ValidationResult.Success());

    public FlowIO<ProvisionResult> Provision() =>
      FlowIO.Lift(
        () =>
          server.Namespaces.ContainsKey(name)
            ? ProvisionResult.NothingCreated
            : ProvisionResult.CreatedNamespace(server.Create(name).ToString())
      );

    public FlowIO<string?> IdentifyNamespace() =>
      FlowIO.Lift(() => server.Namespaces.TryGetValue(name, out var id) ? id.ToString() : null);

    public FlowIO<FlowUnit> DropNamespace(string expectedObjectId) =>
      FlowIO.Lift(() =>
      {
        if (server.Namespaces[name].ToString() != expectedObjectId)
          throw new InvalidOperationException("object ID changed");
        server.Namespaces.Remove(name);
        return FlowUnit.Default;
      });
  }

  private sealed record FakeBinding<T>(FakeServer Server, string Name) : IBinding<T>
    where T : notnull
  {
    public IReadOnlyList<Flowthru.Data.Quality.ResourceCheck> ResourceChecks => [];

    public IReadOnlyList<Flowthru.Validation.Runtime.ServiceDependency> ServiceDependencies => [];

    public Flowthru.Data.Quality.StructuralChecks<T> StructuralChecks =>
      Flowthru.Data.Quality.StructuralChecks<T>.Standard;

    public BindingTraits Traits => BindingTraits.Default;

    public string Format => "fake";

    public IReadOnlyDictionary<string, string> Values { get; } = new Dictionary<string, string>();

    public IReadOnlyList<string> AcceptedKeys => [];

    public IBinding<T> WithValues(IReadOnlyDictionary<string, string> values) => this;

    public IStorageAdapter<T> CreateAdapter(BindingContext context) => new Store<T>(Server, Name);
  }

  public sealed class WarehouseCatalog(string dir, FakeServer server) : CatalogAbstract("Warehouse")
  {
    public IItem<IEnumerable<Row>> In =>
      Declare(
        Item.Of<IEnumerable<Row>>("In").Bind(b => b.Json().AtPath(Path.Combine(dir, "in.json")))
      );

    public IItem<IEnumerable<Row>> Out =>
      Declare(
        Item.Of<IEnumerable<Row>>("Out")
          .Bind(_ => new FakeBinding<IEnumerable<Row>>(server, "analytics"))
      );

    public IItem<IEnumerable<Row>> Shared =>
      Declare(
        Item.Of<IEnumerable<Row>>("Shared")
          .Bind(_ => new FakeBinding<IEnumerable<Row>>(server, "public"))
      );
  }

  private string _dir = null!;
  private FakeServer _server = null!;
  private StringWriter _out = null!;
  private StringWriter _err = null!;

  [SetUp]
  public void SetUp()
  {
    _dir = Path.Combine(Path.GetTempPath(), $"flowthru-clean-cli-{Guid.NewGuid():N}");
    Directory.CreateDirectory(_dir);
    File.WriteAllText(Path.Combine(_dir, "in.json"), """[{"Id":"A"}]""");
    _server = new FakeServer();
    _server.Create("public");
    _out = new StringWriter();
    _err = new StringWriter();
    Console.SetOut(_out);
    Console.SetError(_err);
  }

  [TearDown]
  public void TearDown()
  {
    _out.Dispose();
    _err.Dispose();
    try
    {
      Directory.Delete(_dir, recursive: true);
    }
    catch (IOException) { }
  }

  private Task<int> Cli(params string[] args) =>
    FlowthruCli.RunStandaloneAsync(
      args,
      services =>
        services.AddFlowthru(b =>
        {
          b.RegisterCatalog(_ => new WarehouseCatalog(_dir, _server));
          b.RegisterFlow<WarehouseCatalog>(
            "main",
            c =>
              FlowBuilder.CreateFlow(
                "main",
                p =>
                {
                  p.AddStep("copy", (IEnumerable<Row> r) => r, c.In, c.Out, codeVersion: null);
                  p.AddStep("share", (IEnumerable<Row> r) => r, c.In, c.Shared, codeVersion: null);
                }
              )
          );
          b.UseCacheStorage(c => c.Json().AtPath(Path.Combine(_dir, "cache.json")));
          b.UseRecordedMetadataStorage(m => m.Json().AtPath(Path.Combine(_dir, "metadata.json")));
        })
    );

  [Test]
  public void Clean_ParsesAsItsOwnCommand()
  {
    var parsed = ArgumentParser.Parse(new[] { "clean", "--apply", "--catalog", "A,B" });

    Assert.That(parsed.Clean, Is.True);
    Assert.That(parsed.ApplyClean, Is.True);
    Assert.That(parsed.CleanCatalogs, Is.EqualTo(new[] { "A", "B" }));
    Assert.That(parsed.Adopt, Is.False);
  }

  [Test]
  public void CleanAdopt_TakesItemLabels()
  {
    var parsed = ArgumentParser.Parse(new[] { "clean", "adopt", "Orders.Staging", "X,Y" });

    Assert.That(parsed.Clean, Is.True);
    Assert.That(parsed.Adopt, Is.True);
    Assert.That(parsed.AdoptItems, Is.EqualTo(new[] { "Orders.Staging", "X", "Y" }));
  }

  [TestCase("clean", "adopt")]
  [TestCase("clean", "adopt", "X", "--apply")]
  [TestCase("--apply")]
  public void Clean_RejectsMalformedArguments(params string[] args)
  {
    Assert.Throws<ArgumentException>(() => ArgumentParser.Parse(args));
  }

  [Test]
  public async Task Clean_ShowsThePlan_AndDropsNothing()
  {
    Assert.That(await Cli(), Is.Zero, _err.ToString());
    _out.GetStringBuilder().Clear();

    var exit = await Cli("clean");

    var output = _out.ToString();
    Assert.That(exit, Is.Zero, _err.ToString());
    Assert.That(output, Does.Contain("⌫ drop schema \"analytics\" (Out)"));
    Assert.That(output, Does.Contain("• keep schema \"public\" (Shared)"));
    Assert.That(output, Does.Contain("Run with --apply"));
    Assert.That(_server.Namespaces.Keys, Is.EquivalentTo(new[] { "public", "analytics" }));
  }

  [Test]
  public async Task CleanApply_WithARunOnlyFlag_IsAUsageError_AndDropsNothing()
  {
    await Cli();
    _out.GetStringBuilder().Clear();

    var exit = await Cli("clean", "--apply", "--dry-run");

    Assert.That(exit, Is.EqualTo(2));
    Assert.That(_err.ToString(), Does.Contain("--dry-run doesn't apply to `clean`"));
    Assert.That(_server.Namespaces.Keys, Is.EquivalentTo(new[] { "public", "analytics" }));
  }

  [Test]
  public async Task CleanApply_DropsOnlyWhatFlowthruOwns()
  {
    await Cli();
    _out.GetStringBuilder().Clear();

    var exit = await Cli("clean", "--apply");

    Assert.That(exit, Is.Zero, _err.ToString());
    Assert.That(_out.ToString(), Does.Contain("⌫ dropped schema \"analytics\""));
    Assert.That(_server.Namespaces.Keys, Is.EquivalentTo(new[] { "public" }));
  }

  [Test]
  public async Task ADryRun_CreatesNothing_SoCleanHasNothingToDrop()
  {
    await Cli("--dry-run");
    _out.GetStringBuilder().Clear();

    await Cli("clean", "--apply");

    Assert.That(_server.Namespaces.Keys, Is.EquivalentTo(new[] { "public" }));
    Assert.That(_out.ToString(), Does.Not.Contain("⌫"));
  }

  [Test]
  public async Task CleanAdopt_RecordsOwnership_AndDropsNothing()
  {
    var exit = await Cli("clean", "adopt", "Shared");

    Assert.That(exit, Is.Zero, _err.ToString());
    Assert.That(_out.ToString(), Does.Contain("✓ Shared (schema \"public\")"));
    Assert.That(_server.Namespaces.Keys, Does.Contain("public"));
    _out.GetStringBuilder().Clear();
    await Cli("clean");
    Assert.That(_out.ToString(), Does.Contain("⌫ drop schema \"public\" (Shared)"));
  }

  [Test]
  public async Task CleanAdopt_OfAnUnknownItem_ExitsTwo()
  {
    Assert.That(await Cli("clean", "adopt", "Nope"), Is.EqualTo(2));
  }

  [Test]
  public async Task Clean_OfAnUnknownCatalog_ExitsTwo()
  {
    Assert.That(await Cli("clean", "--catalog", "Nope"), Is.EqualTo(2));
    Assert.That(_err.ToString(), Does.Contain("Warehouse"));
  }
}
