using Flowthru.Caching;
using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;
using Flowthru.State;
using Flowthru.Tests.Kits.Catalog;

namespace Flowthru.Core.Tests.Caching;

/// <summary>
/// Load, upsert, and last-write-wins-merge behaviour of
/// <see cref="CacheManifestStore"/>. Tests use a real file-backed
/// JSON item to exercise the round-trip path the default
/// <c>UseCacheStorage</c> uses.
/// </summary>
[TestFixture]
public class CacheManifestStoreTests
{
  private string _tempDir = null!;

  [SetUp]
  public void SetUp()
  {
    _tempDir = Path.Combine(Path.GetTempPath(), $"flowthru-manifest-{Guid.NewGuid():N}");
    Directory.CreateDirectory(_tempDir);
  }

  [TearDown]
  public void TearDown()
  {
    if (Directory.Exists(_tempDir))
    {
      try
      {
        Directory.Delete(_tempDir, recursive: true);
      }
      catch
      { /* best effort */
      }
    }
  }

  [Test]
  public async Task LoadAsync_FileMissing_IsMissing_AndStartsEmpty()
  {
    var load = await CacheManifestStore.LoadAsync(MakeManifestItem("missing.json"));

    Assert.That(load, Is.InstanceOf<CacheManifestLoad.Missing>());
    Assert.That(load.TryGetManifest(out var manifest), Is.True);
    Assert.That(manifest, Is.SameAs(CacheManifest.Empty));
  }

  [Test]
  public async Task LoadAsync_ACurrentManifest_IsCurrent()
  {
    var item = MakeManifestItem("current.json");
    var saved = CacheManifest.Empty with
    {
      Steps = new Dictionary<string, NodeFingerprint>
      {
        ["copy"] = new NodeFingerprint("abc", DateTimeOffset.UnixEpoch),
      },
    };
    await item.Save(saved).Run();

    var load = await CacheManifestStore.LoadAsync(item);

    Assert.That(load, Is.InstanceOf<CacheManifestLoad.Current>());
    Assert.That(((CacheManifestLoad.Current)load).Manifest.Steps["copy"].Value, Is.EqualTo("abc"));
  }

  [Test]
  public async Task LoadAsync_RoundTripsManifest()
  {
    var item = MakeManifestItem("round-trip.json");
    var t1 = new DateTimeOffset(2026, 5, 14, 12, 0, 0, TimeSpan.Zero);
    var t2 = new DateTimeOffset(2026, 5, 14, 12, 1, 0, TimeSpan.Zero);
    var original = new CacheManifest(
      CacheManifestSchema.CurrentVersion,
      new Dictionary<string, NodeFingerprint>(StringComparer.Ordinal)
      {
        ["step-alpha"] = new NodeFingerprint("hash-step-alpha", t1),
      },
      new Dictionary<string, NodeFingerprint>(StringComparer.Ordinal)
      {
        ["item-beta"] = new NodeFingerprint("hash-item-beta", t2),
      },
      new Dictionary<string, NodeFingerprint>(StringComparer.Ordinal)
    );

    await item.Save(original).Run();

    var loaded = await LoadManifestAsync(item);

    Assert.That(loaded.Steps, Has.Count.EqualTo(1));
    Assert.That(loaded.Steps["step-alpha"].Value, Is.EqualTo("hash-step-alpha"));
    Assert.That(loaded.Items, Has.Count.EqualTo(1));
    Assert.That(loaded.Items["item-beta"].Value, Is.EqualTo("hash-item-beta"));
  }

  [Test]
  public async Task LoadAsync_AnOlderManifest_IsDiscarded_AndStartsEmpty()
  {
    // Versions 1 and 2 hold no invalid marks, so nothing is lost rebuilding.
    var item = MakeManifestItem("stale-schema.json");
    await item.Save(CacheManifest.Empty with { SchemaVersion = 2 }).Run();

    var load = await CacheManifestStore.LoadAsync(item);

    Assert.That(load, Is.EqualTo(new CacheManifestLoad.Older(2)));
    Assert.That(load.TryGetManifest(out var manifest), Is.True);
    Assert.That(manifest, Is.SameAs(CacheManifest.Empty));
  }

  [Test]
  public async Task LoadAsync_ANewerManifest_IsRefused()
  {
    var path = Path.Combine(_tempDir, "newer.json");
    File.WriteAllText(path, NewerManifestJson);

    var load = await CacheManifestStore.LoadAsync(MakeManifestItem("newer.json"));

    Assert.That(
      load,
      Is.EqualTo(new CacheManifestLoad.Newer(CacheManifestSchema.CurrentVersion + 1, path))
    );
    Assert.That(load.TryGetManifest(out _), Is.False);
  }

  [Test]
  public async Task LoadAsync_ANewerManifestThisFlowthruCantBind_IsStillReportedAsNewer()
  {
    // A later Flowthru changed a field's shape: Steps is no longer a map.
    var path = Path.Combine(_tempDir, "newer-shape.json");
    File.WriteAllText(path, """{ "SchemaVersion": 9, "Steps": ["copy"] }""");

    var load = await CacheManifestStore.LoadAsync(MakeManifestItem("newer-shape.json"));

    Assert.That(load, Is.EqualTo(new CacheManifestLoad.Newer(9, path)));
  }

  [TestCase("truncated", """{ "SchemaVersion": 3, "Steps": { "copy": { "Val""")]
  [TestCase("not-json", "this is not JSON")]
  [TestCase("no-version", "{}")]
  public async Task LoadAsync_AnUnreadableManifest_IsRefused(string name, string content)
  {
    var path = Path.Combine(_tempDir, $"{name}.json");
    File.WriteAllText(path, content);

    var load = await CacheManifestStore.LoadAsync(MakeManifestItem($"{name}.json"));

    Assert.That(load, Is.InstanceOf<CacheManifestLoad.Unreadable>());
    Assert.That(((CacheManifestLoad.Unreadable)load).Location, Is.EqualTo(path));
    Assert.That(load.TryGetManifest(out _), Is.False);
  }

  [TestCase("newer", NewerManifestJson)]
  [TestCase("truncated", """{ "SchemaVersion": 3, "Steps": { "copy": { "Val""")]
  public async Task UpsertEntriesAsync_NeverWritesOverARefusedManifest(string name, string content)
  {
    var path = Path.Combine(_tempDir, $"{name}.json");
    File.WriteAllText(path, content);
    var before = File.ReadAllBytes(path);

    await CacheManifestStore.UpsertEntriesAsync(
      MakeManifestItem($"{name}.json"),
      new Dictionary<string, string> { ["copy"] = "new-hash" },
      new Dictionary<string, string> { ["Companies"] = "new-fp" },
      DateTimeOffset.UtcNow,
      StateWriteLock.Unlocked
    );

    Assert.That(File.ReadAllBytes(path), Is.EqualTo(before));
  }

  [TestCase("newer", NewerManifestJson)]
  [TestCase("truncated", """{ "SchemaVersion": 3, "Steps": { "copy": { "Val""")]
  public async Task CheckCacheSaveAsync_NeverWritesOverARefusedManifest(string name, string content)
  {
    var path = Path.Combine(_tempDir, $"{name}.json");
    File.WriteAllText(path, content);
    var before = File.ReadAllBytes(path);
    var cache = new CheckCache(CacheManifest.Empty);
    cache.Record("Companies", "ids-should-be-unique", "hash", "fp", CheckOutcome.Passed);

    await cache.SaveAsync(MakeManifestItem($"{name}.json"), StateWriteLock.Unlocked);

    Assert.That(File.ReadAllBytes(path), Is.EqualTo(before));
  }

  [Test]
  public void CheckCacheApplyTo_RefusesANewerManifest()
  {
    var newer = CacheManifest.Empty with { SchemaVersion = CacheManifestSchema.CurrentVersion + 1 };

    Assert.Throws<ArgumentException>(() => new CheckCache(CacheManifest.Empty).ApplyTo(newer));
  }

  // A manifest from a later Flowthru: an unknown key and an invalid mark.
  private const string NewerManifestJson = """
    {
      "SchemaVersion": 5,
      "Steps": {},
      "Items": {
        "Shuttles": {
          "Value": "b5fb",
          "RecordedAt": "2026-12-11T09:00:00+00:00",
          "Invalid": {
            "CheckId": "rating",
            "CheckLabel": "rating should not be negative",
            "Detail": "1 row failed",
            "RecordedAt": "2026-12-11T09:00:00+00:00"
          }
        }
      },
      "Lineage": { "Shuttles": ["Companies"] }
    }
    """;

  [Test]
  public async Task UpsertEntriesAsync_ReportsAFailedSave()
  {
    // A file where the manifest's directory should be: the write can't land.
    var blocker = Path.Combine(_tempDir, "not-a-directory");
    File.WriteAllText(blocker, "");
    var item = TestItems.Bind(
      Item.Of<CacheManifest>("cache-unwritable")
        .Bind(b => b.Json().AtPath(Path.Combine(blocker, "cache.json")))
    );
    var entries = new Dictionary<string, string>(StringComparer.Ordinal) { ["step"] = "hash" };

    var error = await CacheManifestStore.UpsertEntriesAsync(
      item,
      entries,
      new Dictionary<string, string>(),
      DateTimeOffset.UtcNow,
      StateWriteLock.Unlocked
    );

    Assert.That(error, Is.Not.Null, "the caller warns that the cache wasn't saved");
  }

  [Test]
  public async Task UpsertEntriesAsync_AddsNewStepAndItemEntries()
  {
    var item = MakeManifestItem("upsert-new.json");
    var now = DateTimeOffset.UtcNow;
    var newStepEntries = new Dictionary<string, string>(StringComparer.Ordinal)
    {
      ["step-alpha"] = "hash-step-alpha",
    };
    var newItemEntries = new Dictionary<string, string>(StringComparer.Ordinal)
    {
      ["item-beta"] = "hash-item-beta",
    };

    await CacheManifestStore.UpsertEntriesAsync(
      item,
      newStepEntries,
      newItemEntries,
      now,
      StateWriteLock.Unlocked
    );

    var loaded = await LoadManifestAsync(item);
    Assert.That(loaded.Steps["step-alpha"].Value, Is.EqualTo("hash-step-alpha"));
    Assert.That(loaded.Steps["step-alpha"].RecordedAt, Is.EqualTo(now));
    Assert.That(loaded.Items["item-beta"].Value, Is.EqualTo("hash-item-beta"));
    Assert.That(loaded.Items["item-beta"].RecordedAt, Is.EqualTo(now));
  }

  [Test]
  public async Task UpsertEntriesAsync_LaterTimestampWins()
  {
    var item = MakeManifestItem("upsert-lww.json");
    var early = new DateTimeOffset(2026, 5, 14, 12, 0, 0, TimeSpan.Zero);
    var late = new DateTimeOffset(2026, 5, 14, 12, 1, 0, TimeSpan.Zero);
    var empty = new Dictionary<string, string>(StringComparer.Ordinal);

    // Step 1 — write the initial value at the late timestamp.
    await CacheManifestStore.UpsertEntriesAsync(
      item,
      new Dictionary<string, string>(StringComparer.Ordinal) { ["alpha"] = "later-value" },
      empty,
      late,
      StateWriteLock.Unlocked
    );

    // Step 2 — try to write an earlier-timestamped update. LWW should reject it.
    await CacheManifestStore.UpsertEntriesAsync(
      item,
      new Dictionary<string, string>(StringComparer.Ordinal) { ["alpha"] = "earlier-value" },
      empty,
      early,
      StateWriteLock.Unlocked
    );

    var loaded = await LoadManifestAsync(item);
    Assert.That(
      loaded.Steps["alpha"].Value,
      Is.EqualTo("later-value"),
      "An earlier-timestamped upsert must not overwrite a later-timestamped entry — "
        + "this is how concurrent runs avoid losing each other's writes."
    );
  }

  [Test]
  public async Task UpsertEntriesAsync_PreservesDisjointEntriesFromConcurrentWrite()
  {
    // Simulate two concurrent processes: A writes entries {x, y}; B
    // writes entries {y, z}. The merge path should preserve x AND z,
    // and resolve y by greater timestamp.
    var item = MakeManifestItem("upsert-concurrent.json");
    var tEarly = new DateTimeOffset(2026, 5, 14, 12, 0, 0, TimeSpan.Zero);
    var tLate = new DateTimeOffset(2026, 5, 14, 12, 5, 0, TimeSpan.Zero);
    var empty = new Dictionary<string, string>(StringComparer.Ordinal);

    await CacheManifestStore.UpsertEntriesAsync(
      item,
      new Dictionary<string, string>(StringComparer.Ordinal)
      {
        ["x"] = "x-from-A",
        ["y"] = "y-from-A",
      },
      empty,
      tEarly,
      StateWriteLock.Unlocked
    );

    await CacheManifestStore.UpsertEntriesAsync(
      item,
      new Dictionary<string, string>(StringComparer.Ordinal)
      {
        ["y"] = "y-from-B",
        ["z"] = "z-from-B",
      },
      empty,
      tLate,
      StateWriteLock.Unlocked
    );

    var loaded = await LoadManifestAsync(item);
    Assert.That(
      loaded.Steps["x"].Value,
      Is.EqualTo("x-from-A"),
      "Process B's save must preserve A's disjoint entry."
    );
    Assert.That(
      loaded.Steps["y"].Value,
      Is.EqualTo("y-from-B"),
      "Process B's later write to the same key wins."
    );
    Assert.That(
      loaded.Steps["z"].Value,
      Is.EqualTo("z-from-B"),
      "Process B's new entry must land."
    );
  }

  [Test]
  public async Task UpsertEntriesAsync_EmptyInputIsNoOp()
  {
    var item = MakeManifestItem("upsert-empty.json");
    var empty = new Dictionary<string, string>(StringComparer.Ordinal);
    await CacheManifestStore.UpsertEntriesAsync(
      item,
      empty,
      empty,
      DateTimeOffset.UtcNow,
      StateWriteLock.Unlocked
    );

    // No file should have been created since there was nothing to write.
    Assert.That(File.Exists(Path.Combine(_tempDir, "upsert-empty.json")), Is.False);
  }

  // ── Schema v3: check results nest inside their item's entry ──

  [Test]
  public async Task LoadAsync_RoundTripsCheckEntries_NestedUnderTheirItem()
  {
    var item = MakeManifestItem("v3-round-trip.json");
    var t = new DateTimeOffset(2026, 11, 23, 9, 0, 0, TimeSpan.Zero);
    var original = new CacheManifest(
      CacheManifestSchema.CurrentVersion,
      new Dictionary<string, NodeFingerprint>(StringComparer.Ordinal),
      new Dictionary<string, NodeFingerprint>(StringComparer.Ordinal)
      {
        ["Companies"] = new NodeFingerprint("fp-1", t)
        {
          Checks = new Dictionary<string, CheckCacheEntry>(StringComparer.Ordinal)
          {
            ["ids-should-be-unique"] = new CheckCacheEntry(
              "hash-a",
              "fp-1",
              CheckOutcome.Passed,
              t
            ),
            ["should-not-be-empty"] = new CheckCacheEntry("hash-b", "fp-1", CheckOutcome.Failed, t),
          },
        },
      },
      new Dictionary<string, NodeFingerprint>(StringComparer.Ordinal)
    );

    await item.Save(original).Run();
    var loaded = await LoadManifestAsync(item);

    Assert.That(loaded.SchemaVersion, Is.EqualTo(CacheManifestSchema.CurrentVersion));
    var checks = loaded.Items["Companies"].Checks;
    Assert.That(
      checks["ids-should-be-unique"],
      Is.EqualTo(new CheckCacheEntry("hash-a", "fp-1", CheckOutcome.Passed, t))
    );
    Assert.That(checks["should-not-be-empty"].Outcome, Is.EqualTo(CheckOutcome.Failed));
  }

  [Test]
  public async Task LoadAsync_AVersion2File_IsOlder()
  {
    File.WriteAllText(
      Path.Combine(_tempDir, "v2.json"),
      """
      {
        "SchemaVersion": 2,
        "Steps": { "copy": { "Value": "abc", "RecordedAt": "2026-11-01T00:00:00+00:00" } },
        "Items": { "Companies": { "Value": "fp", "RecordedAt": "2026-11-01T00:00:00+00:00" } }
      }
      """
    );

    var load = await CacheManifestStore.LoadAsync(MakeManifestItem("v2.json"));

    Assert.That(load, Is.EqualTo(new CacheManifestLoad.Older(2)));
  }

  [Test]
  public async Task UpsertEntriesAsync_RebuildsAnOlderManifest_AtTheCurrentVersion()
  {
    var item = MakeManifestItem("v1.json");
    File.WriteAllText(
      Path.Combine(_tempDir, "v1.json"),
      """{ "SchemaVersion": 1, "Entries": { "copy": "abc" } }"""
    );

    await CacheManifestStore.UpsertEntriesAsync(
      item,
      new Dictionary<string, string> { ["copy"] = "new-hash" },
      new Dictionary<string, string>(),
      DateTimeOffset.UtcNow,
      StateWriteLock.Unlocked
    );

    var loaded = await LoadManifestAsync(item);
    Assert.That(loaded.SchemaVersion, Is.EqualTo(CacheManifestSchema.CurrentVersion));
    Assert.That(loaded.Steps["copy"].Value, Is.EqualTo("new-hash"));
  }

  [Test]
  public async Task UpsertEntriesAsync_KeepsAnItemsCheckEntries_WhenItsFingerprintIsReRecorded()
  {
    var item = MakeManifestItem("v3-keep-checks.json");
    var t = new DateTimeOffset(2026, 11, 23, 9, 0, 0, TimeSpan.Zero);
    var entry = new CheckCacheEntry("hash-a", "fp-1", CheckOutcome.Passed, t);
    await item.Save(
        new CacheManifest(
          CacheManifestSchema.CurrentVersion,
          new Dictionary<string, NodeFingerprint>(StringComparer.Ordinal),
          new Dictionary<string, NodeFingerprint>(StringComparer.Ordinal)
          {
            ["Companies"] = new NodeFingerprint("fp-1", t)
            {
              Checks = new Dictionary<string, CheckCacheEntry> { ["ids-should-be-unique"] = entry },
            },
          },
          new Dictionary<string, NodeFingerprint>(StringComparer.Ordinal)
        )
      )
      .Run();

    await CacheManifestStore.UpsertEntriesAsync(
      item,
      new Dictionary<string, string>(),
      new Dictionary<string, string> { ["Companies"] = "fp-1" },
      t.AddMinutes(1),
      StateWriteLock.Unlocked
    );

    var loaded = await LoadManifestAsync(item);
    Assert.That(loaded.Items["Companies"].RecordedAt, Is.EqualTo(t.AddMinutes(1)));
    Assert.That(loaded.Items["Companies"].Checks["ids-should-be-unique"], Is.EqualTo(entry));
  }

  private sealed class Clock(DateTimeOffset now) : TimeProvider
  {
    public DateTimeOffset Now { get; set; } = now;

    public override DateTimeOffset GetUtcNow() => Now;
  }

  [Test]
  public async Task AResourceCheckWithATtl_SurvivesAFingerprintUpsert_AndIsReusedWithinItsTtl()
  {
    // The run's order: the fingerprint upsert, then the check-cache save.
    var item = MakeManifestItem("resources.json");
    var ttl = TimeSpan.FromHours(1);
    var clock = new Clock(new DateTimeOffset(2026, 12, 11, 9, 0, 0, TimeSpan.Zero));

    async Task<CheckCache> RunAsync(Action<CheckCache> checks)
    {
      var cache = new CheckCache(await LoadManifestAsync(item), clock);
      checks(cache);
      await CacheManifestStore.UpsertEntriesAsync(
        item,
        new Dictionary<string, string> { ["PreprocessCompanies"] = $"step-{clock.Now.Ticks}" },
        new Dictionary<string, string> { ["Companies"] = $"item-{clock.Now.Ticks}" },
        clock.Now,
        StateWriteLock.Unlocked
      );
      await cache.SaveAsync(item, StateWriteLock.Unlocked);
      return cache;
    }

    bool Reusable(CheckCache cache) =>
      cache.CanReuseResource("AppDbContext", "database-should-be-reachable", "hash", ttl);

    // Run 1 probes the resource and records the pass.
    await RunAsync(cache =>
      cache.RecordResource(
        "AppDbContext",
        "database-should-be-reachable",
        "hash",
        CheckOutcome.Passed
      )
    );

    // Run 2 reuses it and records nothing.
    clock.Now = clock.Now.AddMinutes(10);
    await RunAsync(cache => Assert.That(Reusable(cache), Is.True, "run 2"));

    // Run 3, still inside the ttl, reuses it again.
    clock.Now = clock.Now.AddMinutes(10);
    await RunAsync(cache => Assert.That(Reusable(cache), Is.True, "run 3"));
  }

  [Test]
  public async Task AV4ManifestWithoutLaterKeys_LoadsWithEmptyCollections()
  {
    // No Observations, Checks or Resources: the JSON binding builds records
    // without running their initializers, so each must read as empty.
    var t = new DateTimeOffset(2026, 11, 23, 19, 28, 39, TimeSpan.Zero);
    File.WriteAllText(
      Path.Combine(_tempDir, "v4.json"),
      """
      {
        "SchemaVersion": 4,
        "Steps": { "PreprocessCompanies": { "Value": "BFE1", "RecordedAt": "2026-11-23T19:28:39+00:00" } },
        "Items": {
          "Companies": {
            "Value": "a4ea",
            "RecordedAt": "2026-11-23T19:28:39+00:00",
            "Checks": {
              "ids-should-be-unique": {
                "DefinitionHash": "FFF6",
                "ItemFingerprint": "a4ea",
                "Outcome": "passed",
                "RecordedAt": "2026-11-23T19:28:39+00:00"
              }
            }
          },
          "Shuttles": { "Value": "b5fb", "RecordedAt": "2026-11-23T19:28:39+00:00" }
        }
      }
      """
    );

    var loaded = await LoadManifestAsync(MakeManifestItem("v4.json"));

    Assert.That(loaded.IsCurrentSchema(), Is.True);
    Assert.That(loaded.Resources, Is.Empty);
    var companies = loaded.Items["Companies"];
    Assert.That(companies.Observations, Is.Empty);
    Assert.That(loaded.Items["Shuttles"].Checks, Is.Empty);
    Assert.That(loaded.Steps["PreprocessCompanies"].Checks, Is.Empty);

    // The check cache reads and merges such entries without throwing.
    var cache = new CheckCache(loaded);
    Assert.That(cache.CanReuse("Companies", "ids-should-be-unique", "FFF6", "a4ea", null), Is.True);
    Assert.That(cache.ReusableObservation("Companies", "mean-rating", "hash", "a4ea"), Is.Null);
    cache.RecordObservation("Companies", "mean-rating", "hash", "a4ea", "0.76", t);
    var merged = cache.ApplyTo(loaded);
    Assert.That(merged.Items["Companies"].Observations["mean-rating"].Value, Is.EqualTo("0.76"));
    Assert.That(merged.Items["Shuttles"], Is.EqualTo(loaded.Items["Shuttles"]));
  }

  // ── Version 3: the last manifest that held invalid marks ───────────────

  private const string V3WithMark = """
    {
      "SchemaVersion": 3,
      "Steps": {},
      "Items": {
        "Shuttles": {
          "Value": "b5fb",
          "RecordedAt": "2026-12-01T00:00:00+00:00",
          "Invalid": {
            "CheckId": "rating",
            "CheckLabel": "rating should not be negative",
            "Detail": "1 row failed",
            "RecordedAt": "2026-12-01T00:00:00+00:00"
          }
        }
      }
    }
    """;

  [Test]
  public async Task AV3ManifestHoldingInvalidMarks_WaitsForFlowthruMigrate()
  {
    var path = Path.Combine(_tempDir, "v3-marks.json");
    File.WriteAllText(path, V3WithMark);

    var load = await CacheManifestStore.LoadAsync(MakeManifestItem("v3-marks.json"));

    Assert.That(load, Is.EqualTo(new CacheManifestLoad.HoldsInvalidMarks(3, 1, path)));
    Assert.That(load.TryGetManifest(out _), Is.False);
    var refusal = CacheManifestStore.RefusalOf(load);
    Assert.That(
      refusal,
      Is.InstanceOf<Flowthru.Validation.PreFlight.PreFlightError.StateNeedsMigration>()
    );
    Assert.That(refusal!.Message, Does.Contain("flowthru migrate").And.Contain(path));
  }

  [Test]
  public async Task AV3ManifestHoldingInvalidMarks_IsNeverWrittenOver()
  {
    var path = Path.Combine(_tempDir, "v3-marks.json");
    File.WriteAllText(path, V3WithMark);
    var before = File.ReadAllBytes(path);
    var cache = new CheckCache(CacheManifest.Empty);
    cache.Record("Companies", "ids-should-be-unique", "hash", "fp", CheckOutcome.Passed);

    await CacheManifestStore.UpsertEntriesAsync(
      MakeManifestItem("v3-marks.json"),
      new Dictionary<string, string> { ["copy"] = "new-hash" },
      new Dictionary<string, string>(),
      DateTimeOffset.UtcNow,
      StateWriteLock.Unlocked
    );
    await cache.SaveAsync(MakeManifestItem("v3-marks.json"), StateWriteLock.Unlocked);

    Assert.That(File.ReadAllBytes(path), Is.EqualTo(before));
  }

  [Test]
  public async Task AV3ManifestWithoutInvalidMarks_IsDiscardedLikeAnyOlderCache()
  {
    File.WriteAllText(
      Path.Combine(_tempDir, "v3-plain.json"),
      """
      {
        "SchemaVersion": 3,
        "Steps": { "copy": { "Value": "abc", "RecordedAt": "2026-11-01T00:00:00+00:00" } },
        "Items": { "Companies": { "Value": "fp", "RecordedAt": "2026-11-01T00:00:00+00:00" } }
      }
      """
    );

    var load = await CacheManifestStore.LoadAsync(MakeManifestItem("v3-plain.json"));

    Assert.That(load, Is.EqualTo(new CacheManifestLoad.Older(3)));
    Assert.That(load.TryGetManifest(out var manifest), Is.True);
    Assert.That(manifest, Is.SameAs(CacheManifest.Empty));
  }

  private static async Task<CacheManifest> LoadManifestAsync(IItem<CacheManifest> item)
  {
    var load = await CacheManifestStore.LoadAsync(item);
    Assert.That(load.TryGetManifest(out var manifest), Is.True, $"refused: {load}");
    return manifest!;
  }

  private IItem<CacheManifest> MakeManifestItem(string filename) =>
    TestItems.Bind(
      Item.Of<CacheManifest>($"cache-{filename}")
        .Bind(b => b.Json().AtPath(Path.Combine(_tempDir, filename)))
    );
}
