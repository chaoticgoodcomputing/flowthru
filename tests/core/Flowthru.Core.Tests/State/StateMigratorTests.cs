using System.Text.Json.Nodes;
using Flowthru.Caching;
using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;
using Flowthru.Data.Schema;
using Flowthru.Flow;
using Flowthru.Hosting;
using Flowthru.State;
using Flowthru.Tests.Kits.Catalog;
using Flowthru.Validation.PreFlight;
using Microsoft.Extensions.DependencyInjection;

namespace Flowthru.Core.Tests.State;

/// <summary>
/// <c>flowthru migrate</c>'s engine: the plan it shows, what <c>--apply</c>
/// writes, and the first migration, which moves invalid-item marks out of a
/// version 3 cache manifest into each catalog's recorded metadata.
/// </summary>
[TestFixture]
[Category("State")]
[NonParallelizable]
public class StateMigratorTests
{
  public sealed record Row(string Id) : IStructuredSerializable;

  public sealed class AlphaCatalog(string dir) : CatalogAbstract
  {
    public IItem<IEnumerable<Row>> Mid =>
      Declare(
        Item.Of<IEnumerable<Row>>("Mid").Bind(b => b.Json().AtPath(Path.Combine(dir, "mid.json")))
      );
  }

  /// <summary>Binds its recorded metadata somewhere of its own.</summary>
  public sealed class BetaCatalog(string dir) : CatalogAbstract
  {
    public IItem<IEnumerable<Row>> Other =>
      Declare(
        Item.Of<IEnumerable<Row>>("Other")
          .Bind(b => b.Json().AtPath(Path.Combine(dir, "other.json")))
      );

    protected override IBinding<RecordedMetadata, object, IPersistentMedium>? BindRecordedMetadata(
      BindingBuilder<RecordedMetadata> b
    ) => b.Json().AtPath(Path.Combine(dir, "beta-metadata.json"));
  }

  // A version 3 manifest: cached fingerprints, plus invalid marks on an item
  // of each catalog and on one no catalog declares any more.
  private const string V3Manifest = """
    {
      "SchemaVersion": 3,
      "Steps": { "copy": { "Value": "S1", "RecordedAt": "2026-12-01T00:00:00+00:00" } },
      "Items": {
        "Mid": {
          "Value": "F1",
          "RecordedAt": "2026-12-01T00:00:00+00:00",
          "Checks": {
            "rating": {
              "DefinitionHash": "H",
              "ItemFingerprint": "F1",
              "Outcome": "failed",
              "RecordedAt": "2026-12-01T00:00:00+00:00"
            }
          },
          "Invalid": {
            "CheckId": "rating",
            "CheckLabel": "rating should not be negative",
            "Detail": "1 row failed",
            "RecordedAt": "2026-12-01T00:00:00+00:00"
          }
        },
        "Other": {
          "Value": "F2",
          "RecordedAt": "2026-12-01T00:00:00+00:00",
          "Invalid": {
            "CheckId": "id",
            "CheckLabel": "id should not be blank",
            "Detail": "2 rows failed",
            "RecordedAt": "2026-12-01T00:00:00+00:00"
          }
        },
        "Gone": {
          "Value": "F3",
          "RecordedAt": "2026-12-01T00:00:00+00:00",
          "Invalid": {
            "CheckId": "x",
            "CheckLabel": "x should hold",
            "Detail": "1 row failed",
            "RecordedAt": "2026-12-01T00:00:00+00:00"
          }
        }
      }
    }
    """;

  private string _dir = null!;

  [SetUp]
  public void SetUp()
  {
    _dir = Path.Combine(Path.GetTempPath(), $"flowthru-migrate-{Guid.NewGuid():N}");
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

  private ServiceProvider Host(Action<IFlowthruBuilder>? extra = null) =>
    new ServiceCollection()
      .AddFlowthru(b =>
      {
        b.RegisterCatalog(_ => new AlphaCatalog(_dir));
        b.RegisterCatalog(_ => new BetaCatalog(_dir));
        b.UseCacheStorage(c => c.Json().AtPath(PathOf("cache.json")));
        b.UseRecordedMetadataStorage(m => m.Json().AtPath(PathOf("metadata.json")));
        extra?.Invoke(b);
      })
      .BuildServiceProvider();

  private static JsonObject ReadJson(string path) =>
    JsonNode.Parse(File.ReadAllText(path))!.AsObject();

  [Test]
  public async Task ThePlan_ShowsEachDocumentItsVersionsAndSteps_AndWritesNothing()
  {
    File.WriteAllText(PathOf("cache.json"), V3Manifest);
    using var sp = Host();

    var plan = await sp.GetRequiredService<StateMigrator>().PlanAsync(MigrationScope.All);

    Assert.That(plan.Blocked, Is.Empty);
    var metadata = plan.Documents.Single(d => d.Location == PathOf("metadata.json"));
    Assert.That(metadata.Document, Is.EqualTo(RecordedMetadataSchema.Document));
    Assert.That(metadata.FromVersion, Is.Null, "the document doesn't exist yet");
    Assert.That(metadata.ToVersion, Is.EqualTo(RecordedMetadataSchema.CurrentVersion));
    Assert.That(string.Join("\n", metadata.Steps), Does.Contain("Mid").And.Contain("Gone"));
    var beta = plan.Documents.Single(d => d.Location == PathOf("beta-metadata.json"));
    Assert.That(string.Join("\n", beta.Steps), Does.Contain("Other").And.Not.Contain("Mid"));
    var manifest = plan.Documents.Single(d => d.Location == PathOf("cache.json"));
    Assert.That(manifest.FromVersion, Is.EqualTo(3));
    Assert.That(manifest.ToVersion, Is.EqualTo(CacheManifestSchema.CurrentVersion));
    Assert.That(
      plan.Documents.Select(d => d.Location).Last(),
      Is.EqualTo(PathOf("cache.json")),
      "the marks are written to their new home before they leave the manifest"
    );

    Assert.That(File.Exists(PathOf("metadata.json")), Is.False);
    Assert.That(File.ReadAllText(PathOf("cache.json")), Is.EqualTo(V3Manifest));
  }

  [Test]
  public async Task Apply_MovesEachMarkToItsCatalogsRecordedMetadata_AndBumpsTheManifest()
  {
    File.WriteAllText(PathOf("cache.json"), V3Manifest);
    using var sp = Host();

    await sp.GetRequiredService<StateMigrator>().ApplyAsync(MigrationScope.All);

    var alpha = await LoadMetadata(PathOf("metadata.json"));
    Assert.That(alpha.InvalidItems.Keys, Is.EquivalentTo(new[] { "Mid", "Gone" }));
    var moved = alpha.InvalidItems["Mid"];
    Assert.That(moved.Failures.Keys, Is.EqualTo(new[] { "rating" }));
    Assert.That(moved.Failures["rating"].CheckLabel, Is.EqualTo("rating should not be negative"));
    Assert.That(
      moved.RecordedAt,
      Is.EqualTo(new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero))
    );
    var beta = await LoadMetadata(PathOf("beta-metadata.json"));
    Assert.That(beta.InvalidItems.Keys, Is.EquivalentTo(new[] { "Other" }));

    var manifest = ReadJson(PathOf("cache.json"));
    Assert.That((int)manifest["SchemaVersion"]!, Is.EqualTo(CacheManifestSchema.CurrentVersion));
    Assert.That(manifest.ToJsonString(), Does.Not.Contain("\"Invalid\""));
    var load = await CacheManifestStore.LoadAsync(
      TestItems.Bind(
        Item.Of<CacheManifest>("flowthru.cache").Bind(b => b.Json().AtPath(PathOf("cache.json")))
      )
    );
    Assert.That(load.TryGetManifest(out var kept), Is.True, $"{load}");
    Assert.That(kept!.Steps["copy"].Value, Is.EqualTo("S1"), "the cache stays warm");
    Assert.That(kept.Items["Mid"].Checks["rating"].DefinitionHash, Is.EqualTo("H"));
  }

  [Test]
  public async Task Migrate_IsIdempotent()
  {
    File.WriteAllText(PathOf("cache.json"), V3Manifest);
    using var sp = Host();
    var migrator = sp.GetRequiredService<StateMigrator>();
    await migrator.ApplyAsync(MigrationScope.All);
    var metadataAfterFirst = File.ReadAllBytes(PathOf("metadata.json"));
    var manifestAfterFirst = File.ReadAllBytes(PathOf("cache.json"));

    var plan = await migrator.PlanAsync(MigrationScope.All);
    await migrator.ApplyAsync(MigrationScope.All);

    Assert.That(plan.IsEmpty, Is.True, string.Join("\n", plan.Documents));
    Assert.That(File.ReadAllBytes(PathOf("metadata.json")), Is.EqualTo(metadataAfterFirst));
    Assert.That(File.ReadAllBytes(PathOf("cache.json")), Is.EqualTo(manifestAfterFirst));
  }

  [Test]
  public async Task OneCatalog_MovesOnlyItsOwnMarks_AndLeavesTheManifestUntilNoneRemain()
  {
    File.WriteAllText(PathOf("cache.json"), V3Manifest);
    using var sp = Host();
    var migrator = sp.GetRequiredService<StateMigrator>();

    var plan = await migrator.ApplyAsync(MigrationScope.Of("BetaCatalog"));

    Assert.That(
      plan.Documents.Select(d => d.Location),
      Is.EqualTo(new[] { PathOf("beta-metadata.json"), PathOf("cache.json") })
    );
    Assert.That(string.Join("\n", plan.Notes), Does.Contain("cache manifest"));
    Assert.That(File.Exists(PathOf("metadata.json")), Is.False);
    var manifest = ReadJson(PathOf("cache.json"));
    Assert.That((int)manifest["SchemaVersion"]!, Is.EqualTo(3));
    Assert.That(manifest["Items"]!["Other"]!["Invalid"], Is.Null, "moved out");
    Assert.That(manifest["Items"]!["Mid"]!["Invalid"], Is.Not.Null, "Alpha's mark waits");

    // The rest of the project afterwards finishes the job.
    await migrator.ApplyAsync(MigrationScope.All);
    Assert.That(
      (int)ReadJson(PathOf("cache.json"))["SchemaVersion"]!,
      Is.EqualTo(CacheManifestSchema.CurrentVersion)
    );
    Assert.That(
      (await LoadMetadata(PathOf("beta-metadata.json"))).InvalidItems,
      Has.Count.EqualTo(1)
    );
  }

  [Test]
  public void AnUnknownCatalog_IsAUsageError()
  {
    using var sp = Host();

    Assert.ThrowsAsync<ArgumentException>(
      () => sp.GetRequiredService<StateMigrator>().PlanAsync(MigrationScope.Of("Nope"))
    );
  }

  [Test]
  public async Task AMarkAlreadyInRecordedMetadata_KeepsTheLaterOfTheTwo()
  {
    File.WriteAllText(PathOf("cache.json"), V3Manifest);
    var at = new DateTimeOffset(2026, 12, 5, 0, 0, 0, TimeSpan.Zero);
    var later = new InvalidItemMark(
      new Dictionary<string, MarkedFailure>
      {
        ["later"] = new("later should hold", "H", "F2", CheckAt.AfterWrite, "recorded since", at),
      },
      at
    );
    await TestItems
      .Bind(
        Item.Of<RecordedMetadata>("m")
          .Persistent()
          .Bind(b => b.Json().AtPath(PathOf("metadata.json")))
      )
      .Save(
        RecordedMetadata.Empty with
        {
          InvalidItems = new Dictionary<string, InvalidItemMark> { ["Mid"] = later },
        }
      )
      .Run();
    using var sp = Host();

    await sp.GetRequiredService<StateMigrator>().ApplyAsync(MigrationScope.All);

    var kept = (await LoadMetadata(PathOf("metadata.json"))).InvalidItems["Mid"];
    Assert.That(kept.RecordedAt, Is.EqualTo(later.RecordedAt));
    Assert.That(kept.Failures, Is.EquivalentTo(later.Failures));
  }

  [Test]
  public async Task Migrate_UpgradesVersion2_ByKeyingEachMarkByTheCheckItFailed()
  {
    File.WriteAllText(
      PathOf("metadata.json"),
      """
      { "SchemaVersion": 2, "OwnedNamespaces": {}, "InvalidItems": { "Mid": {
        "CheckId": "rating", "CheckLabel": "rating should not be negative",
        "Detail": "1 row failed", "RecordedAt": "2026-12-01T00:00:00+00:00" } } }
      """
    );
    using var sp = Host();

    var plan = await sp.GetRequiredService<StateMigrator>().ApplyAsync(MigrationScope.All);

    var document = plan.Documents.Single(d => d.Location == PathOf("metadata.json"));
    Assert.That(document.FromVersion, Is.EqualTo(2));
    Assert.That(document.ToVersion, Is.EqualTo(RecordedMetadataSchema.CurrentVersion));
    var at = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
    var mark = (await LoadMetadata(PathOf("metadata.json"))).InvalidItems["Mid"];
    Assert.That(mark.RecordedAt, Is.EqualTo(at));
    Assert.That(mark.Failures.Keys, Is.EqualTo(new[] { "rating" }));
    Assert.That(
      mark.Failures["rating"],
      Is.EqualTo(
        new MarkedFailure(
          "rating should not be negative",
          DefinitionHash: "",
          ItemFingerprint: null,
          CheckAt.AfterWrite,
          "1 row failed",
          at
        )
      ),
      "what wasn't recorded stays unknown; the mark is kept, never discarded"
    );
  }

  [Test]
  public async Task ANewerRecordedMetadataDocument_BlocksTheMigration_AndNothingIsWritten()
  {
    File.WriteAllText(PathOf("cache.json"), V3Manifest);
    File.WriteAllText(PathOf("metadata.json"), """{ "SchemaVersion": 99, "InvalidItems": {} }""");
    using var sp = Host();

    var plan = await sp.GetRequiredService<StateMigrator>().ApplyAsync(MigrationScope.All);

    Assert.That(plan.Blocked.Single().Location, Is.EqualTo(PathOf("metadata.json")));
    Assert.That(plan.Blocked.Single().Reason, Does.Contain("newer"));
    Assert.That(File.ReadAllText(PathOf("cache.json")), Is.EqualTo(V3Manifest));
    Assert.That(File.Exists(PathOf("beta-metadata.json")), Is.False);
  }

  [Test]
  public async Task AfterMigrating_ARunHonorsTheMovedMark()
  {
    File.WriteAllText(PathOf("cache.json"), V3Manifest);
    File.WriteAllText(PathOf("mid.json"), """[{"Id":"A"}]""");
    void Flows(IFlowthruBuilder b) =>
      b.RegisterFlow<AlphaCatalog>(
        "main",
        c =>
          FlowBuilder.CreateFlow(
            "main",
            p =>
              p.AddStep(
                "consume",
                (IEnumerable<Row> r) => r,
                c.Mid,
                TestItems.Memory<IEnumerable<Row>>("Sink")
              )
          )
      );

    using (var before = Host(Flows))
    {
      var refused = await before.GetRequiredService<IFlowthruService>().RunAsync();
      Assert.That(refused.PreFlightFailed, Is.True);
      Assert.That(refused.FirstFailure?.Error.Message, Does.Contain("flowthru migrate"));
      Assert.That(File.ReadAllText(PathOf("cache.json")), Is.EqualTo(V3Manifest));
      await before.GetRequiredService<StateMigrator>().ApplyAsync(MigrationScope.All);
    }

    using var after = Host(Flows);
    var result = await after.GetRequiredService<IFlowthruService>().RunAsync();
    var failed = result.StepResults.OfType<StepResult.Failed>().Single();
    Assert.That(failed.Error.Message, Does.Contain("invalid"));
  }

  // ── Upgraders an extension registers for a document it persists ────────

  [Test]
  public async Task ExtensionUpgraders_RunOneVersionStepAtATime_OnTheRawDocument()
  {
    var path = PathOf("sheets.json");
    File.WriteAllText(path, """{ "SchemaVersion": 1, "rows": [1, 2] }""");
    using var sp = Host(b =>
    {
      // Registered out of order: the migrator chains them by version.
      b.RegisterDocumentUpgrader(new RenameUpgrader(2, "cells", "values"));
      b.RegisterDocumentUpgrader(new RenameUpgrader(1, "rows", "cells"));
      b.RegisterVersionedDocument(_ => new FileDocument(path, current: 3));
    });
    var migrator = sp.GetRequiredService<StateMigrator>();

    var plan = await migrator.PlanAsync(MigrationScope.All);
    var sheets = plan.Documents.Single();
    Assert.That((sheets.FromVersion, sheets.ToVersion), Is.EqualTo((1, 3)));
    Assert.That(
      sheets.Steps,
      Is.EqualTo(new[] { "1 → 2: rename rows to cells", "2 → 3: rename cells to values" })
    );

    await migrator.ApplyAsync(MigrationScope.All);

    var upgraded = ReadJson(path);
    Assert.That((int)upgraded["SchemaVersion"]!, Is.EqualTo(3));
    Assert.That(upgraded["values"]!.ToJsonString(), Is.EqualTo("[1,2]"));
    Assert.That(upgraded["rows"], Is.Null);
  }

  [Test]
  public async Task AMissingUpgrader_BlocksThatDocument()
  {
    var path = PathOf("sheets.json");
    File.WriteAllText(path, """{ "SchemaVersion": 1, "rows": [] }""");
    using var sp = Host(b =>
    {
      b.RegisterDocumentUpgrader(new RenameUpgrader(1, "rows", "cells"));
      b.RegisterVersionedDocument(_ => new FileDocument(path, current: 3));
    });

    var plan = await sp.GetRequiredService<StateMigrator>().ApplyAsync(MigrationScope.All);

    Assert.That(plan.Blocked.Single().Reason, Does.Contain("2 → 3"));
    Assert.That(ReadJson(path)["rows"], Is.Not.Null, "nothing written");
  }

  private static async Task<RecordedMetadata> LoadMetadata(string path)
  {
    var load = await RecordedMetadataStore.LoadAsync(
      TestItems.Bind(Item.Of<RecordedMetadata>("m").Persistent().Bind(b => b.Json().AtPath(path)))
    );
    Assert.That(load.TryGetMetadata(out var metadata), Is.True, $"{load}");
    return metadata!;
  }
}
