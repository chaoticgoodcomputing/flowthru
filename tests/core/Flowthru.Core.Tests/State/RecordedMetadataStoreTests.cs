using Flowthru.Caching;
using Flowthru.Data.Catalog;
using Flowthru.Diagnostics;
using Flowthru.State;
using Flowthru.Tests.Kits.Catalog;
using Flowthru.Validation.PreFlight;

namespace Flowthru.Core.Tests.State;

/// <summary>
/// The recorded-metadata item's load policy and save path: a current document
/// loads, an older one waits for <c>flowthru migrate</c>, and a newer or
/// unreadable one is refused. Nothing ever writes over a document that isn't
/// current.
/// </summary>
[TestFixture]
public class RecordedMetadataStoreTests
{
  private static readonly DateTimeOffset T1 = new(2026, 12, 11, 9, 0, 0, TimeSpan.Zero);
  private static readonly DateTimeOffset T2 = T1.AddMinutes(5);

  private string _dir = null!;

  [SetUp]
  public void SetUp()
  {
    _dir = Path.Combine(Path.GetTempPath(), $"flowthru-metadata-{Guid.NewGuid():N}");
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

  private IItem<RecordedMetadata> MetadataItem(string name) =>
    TestItems.Bind(
      Item.Of<RecordedMetadata>("flowthru.metadata")
        .Persistent()
        .Bind(b => b.Json().AtPath(PathOf(name)))
    );

  private static InvalidItemMark Mark(string check, DateTimeOffset at) =>
    Flowthru.Core.Tests.Caching.TestMarks.Mark(check, $"{check} should hold", "1 row failed", at);

  [Test]
  public async Task AMissingDocument_IsMissing_AndStartsEmpty()
  {
    var load = await RecordedMetadataStore.LoadAsync(MetadataItem("missing.json"));

    Assert.That(load, Is.InstanceOf<RecordedMetadataLoad.Missing>());
    Assert.That(load.TryGetMetadata(out var metadata), Is.True);
    Assert.That(metadata!.InvalidItems, Is.Empty);
    Assert.That(RecordedMetadataStore.RefusalOf(load), Is.Null);
  }

  [Test]
  public async Task ACurrentDocument_LoadsItsInvalidMarks()
  {
    var item = MetadataItem("current.json");
    await item.Save(
        RecordedMetadata.Empty with
        {
          InvalidItems = new Dictionary<string, InvalidItemMark> { ["Mid"] = Mark("rating", T1) },
        }
      )
      .Run();

    var load = await RecordedMetadataStore.LoadAsync(item);

    Assert.That(load, Is.InstanceOf<RecordedMetadataLoad.Current>());
    Assert.That(load.TryGetMetadata(out var metadata), Is.True);
    Assert.That(metadata!.InvalidItems["Mid"].Earliest().Key, Is.EqualTo("rating"));
  }

  [Test]
  public void AnOlderVersion_IsOlder_AndNamesFlowthruMigrate()
  {
    var load = RecordedMetadataLoad.Classify(
      foundVersion: 1,
      currentVersion: 2,
      location: "/repo/.flowthru/metadata.json",
      metadata: RecordedMetadata.Empty
    );

    Assert.That(
      load,
      Is.EqualTo(new RecordedMetadataLoad.Older(1, "/repo/.flowthru/metadata.json"))
    );
    Assert.That(load.TryGetMetadata(out _), Is.False);
    var refusal = RecordedMetadataStore.RefusalOf(load);
    Assert.That(refusal, Is.InstanceOf<PreFlightError.StateNeedsMigration>());
    Assert.That(refusal!.Message, Does.Contain("flowthru migrate"));
    Assert.That(refusal.Message, Does.Contain("/repo/.flowthru/metadata.json"));
    Assert.That(
      PreFlightErrorClassifier.Classify(refusal).DiagnosticCode,
      Is.EqualTo(FlowthruDiagnosticCodes.PreFlightStateNeedsMigration)
    );
  }

  [Test]
  public async Task ANewerDocument_IsRefused_AndNeverWrittenOver()
  {
    var path = PathOf("newer.json");
    File.WriteAllText(
      path,
      $$"""{ "SchemaVersion": {{RecordedMetadataSchema.CurrentVersion + 1}}, "InvalidItems": {}, "Owners": {} }"""
    );
    var before = File.ReadAllBytes(path);

    var load = await RecordedMetadataStore.LoadAsync(MetadataItem("newer.json"));
    await RecordedMetadataStore.SaveAsync(
      MetadataItem("newer.json"),
      new Dictionary<string, InvalidityChange>
      {
        ["Mid"] = new InvalidityChange(Mark("x", T1), T1),
      },
      StateWriteLock.Unlocked
    );

    Assert.That(
      load,
      Is.EqualTo(new RecordedMetadataLoad.Newer(RecordedMetadataSchema.CurrentVersion + 1, path))
    );
    var refusal = RecordedMetadataStore.RefusalOf(load);
    Assert.That(refusal, Is.InstanceOf<PreFlightError.RecordedMetadataRefused>());
    Assert.That(refusal!.Message, Does.Contain("newer Flowthru"));
    Assert.That(
      PreFlightErrorClassifier.Classify(refusal).DiagnosticCode,
      Is.EqualTo(FlowthruDiagnosticCodes.PreFlightRecordedMetadataRefused)
    );
    Assert.That(File.ReadAllBytes(path), Is.EqualTo(before));
  }

  [TestCase("truncated", """{ "SchemaVersion": 1, "InvalidItems": { "Mid": { "Che""")]
  [TestCase("not-json", "this is not JSON")]
  [TestCase("no-version", "{}")]
  public async Task AnUnreadableDocument_IsRefused_AndNeverWrittenOver(string name, string content)
  {
    var path = PathOf($"{name}.json");
    File.WriteAllText(path, content);
    var before = File.ReadAllBytes(path);

    var load = await RecordedMetadataStore.LoadAsync(MetadataItem($"{name}.json"));
    await RecordedMetadataStore.SaveAsync(
      MetadataItem($"{name}.json"),
      new Dictionary<string, InvalidityChange>
      {
        ["Mid"] = new InvalidityChange(Mark("x", T1), T1),
      },
      StateWriteLock.Unlocked
    );

    Assert.That(load, Is.InstanceOf<RecordedMetadataLoad.Unreadable>());
    Assert.That(((RecordedMetadataLoad.Unreadable)load).Location, Is.EqualTo(path));
    Assert.That(RecordedMetadataStore.RefusalOf(load), Is.Not.Null);
    Assert.That(File.ReadAllBytes(path), Is.EqualTo(before));
  }

  [Test]
  public async Task Save_MergesEachMarkByItsTimestamp_KeepingAConcurrentRunsMarks()
  {
    var item = MetadataItem("merge.json");
    // Another run recorded a mark on Other, and a later one on Mid.
    await item.Save(
        RecordedMetadata.Empty with
        {
          InvalidItems = new Dictionary<string, InvalidItemMark>
          {
            ["Other"] = Mark("other", T1),
            ["Mid"] = Mark("later", T2),
          },
        }
      )
      .Run();

    await RecordedMetadataStore.SaveAsync(
      item,
      new Dictionary<string, InvalidityChange>
      {
        ["Mid"] = new InvalidityChange(Mark("earlier", T1), T1),
        ["New"] = new InvalidityChange(Mark("new", T1), T1),
      },
      StateWriteLock.Unlocked
    );

    var load = await RecordedMetadataStore.LoadAsync(item);
    Assert.That(load.TryGetMetadata(out var metadata), Is.True);
    Assert.That(metadata!.InvalidItems["Other"].Earliest().Key, Is.EqualTo("other"));
    Assert.That(metadata.InvalidItems["Mid"].Earliest().Key, Is.EqualTo("later"));
    Assert.That(metadata.InvalidItems["New"].Earliest().Key, Is.EqualTo("new"));
  }

  [Test]
  public async Task Save_ALaterClear_RemovesTheMark()
  {
    var item = MetadataItem("clear.json");
    await item.Save(
        RecordedMetadata.Empty with
        {
          InvalidItems = new Dictionary<string, InvalidItemMark> { ["Mid"] = Mark("rating", T1) },
        }
      )
      .Run();

    await RecordedMetadataStore.SaveAsync(
      item,
      new Dictionary<string, InvalidityChange> { ["Mid"] = new InvalidityChange(null, T2) },
      StateWriteLock.Unlocked
    );

    var load = await RecordedMetadataStore.LoadAsync(item);
    Assert.That(load.TryGetMetadata(out var metadata), Is.True);
    Assert.That(metadata!.InvalidItems, Is.Empty);
  }

  [Test]
  public async Task Save_WhenTheWriteFails_ReportsIt()
  {
    if (OperatingSystem.IsWindows())
      Assert.Ignore("Uses Unix file modes to make the write fail.");
    var locked = Path.Combine(_dir, "locked");
    Directory.CreateDirectory(locked);
    var item = TestItems.Bind(
      Item.Of<RecordedMetadata>("flowthru.metadata")
        .Persistent()
        .Bind(b => b.Json().AtPath(Path.Combine(locked, "metadata.json")))
    );
    File.SetUnixFileMode(locked, UnixFileMode.UserRead | UnixFileMode.UserExecute);
    try
    {
      var saved = await RecordedMetadataStore.SaveAsync(
        item,
        new Dictionary<string, InvalidityChange>
        {
          ["Mid"] = new InvalidityChange(Mark("rating", T1), T1),
        },
        StateWriteLock.Unlocked
      );

      Assert.That(saved, Is.False);
    }
    finally
    {
      File.SetUnixFileMode(
        locked,
        UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
      );
    }
  }
}
