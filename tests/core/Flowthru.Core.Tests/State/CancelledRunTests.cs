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
/// A run cancelled (Ctrl-C) while a step's outputs are audited still cleans
/// up and records what it found: a staged write is discarded, not left beside
/// its item, and a write that stays in place is marked invalid in the
/// recorded metadata.
/// </summary>
[TestFixture]
[Category("State")]
[NonParallelizable]
public class CancelledRunTests
{
  public sealed record Summary(decimal Rating) : IStructuredSerializable;

  /// <summary>
  /// Staged (its JSON file stages) and InPlace (never staged) each fail an
  /// AfterWrite check that cancels the run as it judges them.
  /// </summary>
  public sealed class Catalog(string dir, CancellationTokenSource cancel) : CatalogAbstract
  {
    private bool CancelAndFail(Summary _)
    {
      cancel.Cancel();
      return false;
    }

    public IItem<Summary> Staged =>
      Declare(
        Item.Of<Summary>("Staged")
          .Check(condition: CancelAndFail, label: "should pass", at: CheckAt.AfterWrite)
          .Bind(b => b.Json().AtPath(Path.Combine(dir, "staged.json")))
      );

    public IItem<Summary> InPlace =>
      Declare(
        Item.Of<Summary>("InPlace")
          .Check(condition: CancelAndFail, label: "should pass", at: CheckAt.AfterWrite)
          .Bind(_ => new UnstagedJson<Summary>(Path.Combine(dir, "in-place.json")))
      );
  }

  /// <summary>A JSON document written straight to its file, never staged.</summary>
  private sealed record UnstagedJson<T>(string Path) : IBinding<T>
    where T : notnull, IStructuredSerializable
  {
    public IReadOnlyList<ResourceCheck> ResourceChecks => [];

    public IReadOnlyList<Flowthru.Validation.Runtime.ServiceDependency> ServiceDependencies => [];

    public StructuralChecks<T> StructuralChecks => StructuralChecks<T>.Standard;

    public BindingTraits Traits => BindingTraits.Default;

    public string Format => "unstaged-json";

    public IReadOnlyDictionary<string, string> Values { get; } = new Dictionary<string, string>();

    public IReadOnlyList<string> AcceptedKeys => [];

    public IBinding<T> WithValues(IReadOnlyDictionary<string, string> values) => this;

    public IStorageAdapter<T> CreateAdapter(BindingContext context) =>
      new SingletonJsonAdapter<T>(Path);
  }

  private string _dir = null!;

  [SetUp]
  public void SetUp()
  {
    _dir = Path.Combine(Path.GetTempPath(), $"flowthru-cancelled-{Guid.NewGuid():N}");
    Directory.CreateDirectory(_dir);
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

  /// <summary>
  /// Run a step writing <paramref name="output"/>, whose audit cancels the
  /// run; the cancellation reaches the caller, as Ctrl-C's does.
  /// </summary>
  private async Task RunCancelledAsync(Func<Catalog, IItem<Summary>> output)
  {
    using var cancel = new CancellationTokenSource();
    await using var sp = new ServiceCollection()
      .AddFlowthru(b =>
      {
        b.RegisterCatalog(_ => new Catalog(_dir, cancel));
        b.RegisterFlow<Catalog>(
          "main",
          c =>
            FlowBuilder.CreateFlow(
              "main",
              p => p.AddStep("write", () => new Summary(-1m), output(c))
            )
        );
        b.UseCacheStorage(c => c.Json().AtPath(PathOf("cache.json")));
        b.UseRecordedMetadataStorage(m => m.Json().AtPath(PathOf("metadata.json")));
      })
      .BuildServiceProvider();
    var service = sp.GetRequiredService<IFlowthruService>();

    Assert.ThrowsAsync(
      Is.InstanceOf<OperationCanceledException>(),
      () => service.RunAsync(flowLabel: null, cancellationToken: cancel.Token)
    );
    Assert.That(cancel.IsCancellationRequested, Is.True, "the audit cancelled the run");
  }

  [Test]
  public async Task CancelledWhileAuditing_DiscardsTheStagedWrite()
  {
    await RunCancelledAsync(c => c.Staged);

    Assert.That(
      Directory.GetFiles(_dir, StagedNames.FilePattern(PathOf("staged.json"))),
      Is.Empty,
      "the staged write was left beside its item"
    );
    Assert.That(File.Exists(PathOf("staged.json")), Is.False, "the failed write was published");
  }

  [Test]
  public async Task CancelledWhileAuditing_StillRecordsTheMark()
  {
    await RunCancelledAsync(c => c.InPlace);

    Assert.That(File.Exists(PathOf("in-place.json")), Is.True);
    var load = await RecordedMetadataStore.LoadAsync(
      Flowthru.Tests.Kits.Catalog.TestItems.Bind(
        Item.Of<RecordedMetadata>("flowthru.metadata")
          .Persistent()
          .Bind(b => b.Json().AtPath(PathOf("metadata.json")))
      )
    );
    Assert.That(load.TryGetMetadata(out var metadata), Is.True, $"{load}");
    Assert.That(metadata!.InvalidItems.Keys, Does.Contain("InPlace"));
  }
}
