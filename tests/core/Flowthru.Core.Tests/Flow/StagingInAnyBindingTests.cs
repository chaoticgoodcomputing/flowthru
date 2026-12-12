using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;
using Flowthru.Data.Schema;
using Flowthru.Data.Storage;
using Flowthru.Flow;
using Flowthru.Prelude;
using Flowthru.Validation.PreFlight;
using Flowthru.Validation.Runtime;

namespace Flowthru.Core.Tests.Flow;

/// <summary>
/// A binding derives its staging item's binding (<c>.Staged()</c>) and may
/// stage in a binding of another type: another medium for the same format,
/// or another binding altogether. Core publishes the pair on the best rung
/// both sides support: in place and native only when both have it, and a
/// copy for any readable staging item into a writable item.
/// </summary>
[TestFixture]
[Category("Flow")]
[NonParallelizable]
public class StagingInAnyBindingTests
{
  public sealed record Company(string Id, decimal Rating) : IStructuredSerializable;

  private static readonly Company[] Good = [new("C1", 0.5m), new("C2", 0.25m)];
  private static readonly Company[] Negative = [new("C1", 0.5m), new("C2", -1m)];

  private string _dir = null!;

  [SetUp]
  public void SetUp()
  {
    _dir = Path.Combine(Path.GetTempPath(), $"flowthru-stage-any-{Guid.NewGuid():N}");
    Directory.CreateDirectory(_dir);
    TableStore.Databases.Clear();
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

  private static void WriteJson(string path, IEnumerable<Company> rows)
  {
    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
    File.WriteAllText(
      path,
      "[" + string.Join(",", rows.Select(r => $"{{\"Id\":\"{r.Id}\",\"Rating\":{r.Rating}}}")) + "]"
    );
  }

  private static PublishRung RungOf(BuiltFlow flow) =>
    (
      (Validated<PreFlightError, IReadOnlyList<PublishDecision>>.Valid)
        ((PublishStep)flow.Steps.Single(s => s is PublishStep)).Negotiation
    )
      .Value.Single()
      .Rung;

  private static string ReasonOf(BuiltFlow flow) =>
    (
      (Validated<PreFlightError, IReadOnlyList<PublishDecision>>.Valid)
        ((PublishStep)flow.Steps.Single(s => s is PublishStep)).Negotiation
    )
      .Value.Single()
      .Reason;

  // ── A vault file staged on local disk: another medium, the same format ───

  public sealed class VaultCatalog(string input, string vault, string local) : CatalogAbstract
  {
    public IItem<IEnumerable<Company>> Companies =>
      Declare(Item.Of<IEnumerable<Company>>("Companies").Bind(b => b.Json().AtPath(input)));

    public IItem<IEnumerable<Company>> Orders =>
      Declare(
        Item.Of<IEnumerable<Company>>("Orders")
          .CheckEach(
            condition: c => c.Rating >= 0m,
            label: "rating should not be negative",
            at: CheckAt.AfterWrite
          )
          .Staged()
          .Bind(b => b.Json().On(new VaultMedium(vault, local)))
      );
  }

  private VaultCatalog Vault() =>
    new(PathOf("companies.json"), PathOf("vault/orders.json"), PathOf("local"));

  private static BuiltFlow CopyFlow(VaultCatalog c) =>
    FlowBuilder.CreateFlow(
      "main",
      p => p.AddStep("copy", (IEnumerable<Company> r) => r, c.Companies, c.Orders)
    );

  [Test]
  public async Task AnItemStagedOnAnotherMedium_IsPublishedByACopy()
  {
    WriteJson(PathOf("companies.json"), Good);
    var catalog = Vault();
    var flow = CopyFlow(catalog);

    var result = await flow.RunAsync();

    Assert.That(result.IsSuccess, Is.True, string.Join("; ", result.StepResults));
    Assert.That(RungOf(flow), Is.EqualTo(PublishRung.Copy));
    Assert.That(ReasonOf(flow), Does.Contain("no in-place commit"));
    Assert.That(File.ReadAllText(PathOf("vault/orders.json")), Does.Contain("C2"));
    Assert.That(File.ReadAllText(PathOf("local/orders.json")), Does.Contain("C2"));
  }

  [Test]
  public async Task AFailedAuditOnAnotherMedium_KeepsTheItem()
  {
    WriteJson(PathOf("companies.json"), Negative);
    var catalog = Vault();

    var result = await CopyFlow(catalog).RunAsync();

    Assert.That(result.IsSuccess, Is.False);
    Assert.That(File.Exists(PathOf("vault/orders.json")), Is.False);
    Assert.That(File.ReadAllText(PathOf("local/orders.json")), Does.Contain("-1"));
  }

  // ── A file staged in memory: another binding altogether ──────────────────

  public sealed class MemoryStagedCatalog(string input, string output) : CatalogAbstract
  {
    public IItem<IEnumerable<Company>> Companies =>
      Declare(Item.Of<IEnumerable<Company>>("Companies").Bind(b => b.Json().AtPath(input)));

    public IItem<IEnumerable<Company>> Orders =>
      Declare(
        Item.Of<IEnumerable<Company>>("Orders")
          .Staged()
          .Bind(b => b.Json().On(new ScratchMedium(output)))
      );
  }

  [Test]
  public async Task AFileStagedInMemory_IsPublishedByACopy()
  {
    WriteJson(PathOf("companies.json"), Good);
    var catalog = new MemoryStagedCatalog(PathOf("companies.json"), PathOf("orders.json"));
    var flow = FlowBuilder.CreateFlow(
      "main",
      p => p.AddStep("copy", (IEnumerable<Company> r) => r, catalog.Companies, catalog.Orders)
    );

    var result = await flow.RunAsync();

    Assert.That(result.IsSuccess, Is.True, string.Join("; ", result.StepResults));
    Assert.That(RungOf(flow), Is.EqualTo(PublishRung.Copy));
    Assert.That(File.ReadAllText(PathOf("orders.json")), Does.Contain("C2"));
    Assert.That(
      Directory.EnumerateFileSystemEntries(_dir).Select(Path.GetFileName),
      Is.EquivalentTo(new[] { "companies.json", "orders.json" }),
      "The staging item lives in memory, not beside the file."
    );
  }

  // ── A store that copies the staging data itself: the native rung ─────────

  public sealed class TableCatalog(string input, string database) : CatalogAbstract
  {
    public IItem<IEnumerable<Company>> Companies =>
      Declare(Item.Of<IEnumerable<Company>>("Companies").Bind(b => b.Json().AtPath(input)));

    public IItem<IEnumerable<Company>> Orders =>
      Declare(
        Item.Of<IEnumerable<Company>>("Orders")
          .Staged()
          .Bind(_ => new TableStore<Company>(database, "orders"))
      );
  }

  [Test]
  public async Task AStoreThatCopiesItsStagingItself_PublishesNatively()
  {
    WriteJson(PathOf("companies.json"), Good);
    var catalog = new TableCatalog(PathOf("companies.json"), "warehouse");
    var flow = FlowBuilder.CreateFlow(
      "main",
      p => p.AddStep("copy", (IEnumerable<Company> r) => r, catalog.Companies, catalog.Orders)
    );

    var result = await flow.RunAsync();

    Assert.That(result.IsSuccess, Is.True, string.Join("; ", result.StepResults));
    Assert.That(RungOf(flow), Is.EqualTo(PublishRung.Native));
    Assert.That(ReasonOf(flow), Does.Contain("copies the staging data itself"));
    Assert.That(TableStore.Databases["warehouse"]["orders"], Is.EquivalentTo(Good));
    Assert.That(
      TableStore.Databases["warehouse"]["orders_staging"],
      Is.EquivalentTo(Good),
      "A native copy leaves the staging data where it was."
    );
  }

  [Test]
  public async Task AStoreStagedInAnotherDatabase_IsPublishedByACopy()
  {
    WriteJson(PathOf("companies.json"), Good);
    TableStore.StageInDatabase = "elsewhere";
    try
    {
      var catalog = new TableCatalog(PathOf("companies.json"), "warehouse");
      var flow = FlowBuilder.CreateFlow(
        "main",
        p => p.AddStep("copy", (IEnumerable<Company> r) => r, catalog.Companies, catalog.Orders)
      );

      var result = await flow.RunAsync();

      Assert.That(result.IsSuccess, Is.True, string.Join("; ", result.StepResults));
      Assert.That(RungOf(flow), Is.EqualTo(PublishRung.Copy));
      Assert.That(ReasonOf(flow), Does.Contain("no store copy"));
      Assert.That(TableStore.Databases["warehouse"]["orders"], Is.EquivalentTo(Good));
    }
    finally
    {
      TableStore.StageInDatabase = null;
    }
  }

  // ── Test media and stores ───────────────────────────────────────────────

  /// <summary>
  /// A remote-looking file medium (a local file underneath) that can't
  /// publish in place, and stages on local disk.
  /// </summary>
  public sealed record VaultMedium(string Path, string LocalRoot)
    : Medium<VaultMedium>,
      IWritableMedium,
      IStageableBinding
  {
    protected override VaultMedium Self => this;

    public override string Location => $"vault:{Path}";

    public override IReadOnlyDictionary<string, string> Values =>
      new Dictionary<string, string> { ["Vault"] = Path };

    public override IReadOnlyList<string> AcceptedKeys => ["Vault"];

    public override VaultMedium WithValues(IReadOnlyDictionary<string, string> values) =>
      values.TryGetValue("Vault", out var path) ? this with { Path = path } : this;

    public override IStorageMedium CreateMedium(BindingContext context) =>
      new FileStorageMedium(Path);

    public IBinding<T> DeriveStaging<T>(StagingRequest<T> item)
      where T : notnull =>
      item.OnMedium(
        new LocalMedium(System.IO.Path.Combine(LocalRoot, System.IO.Path.GetFileName(Path)))
      );
  }

  /// <summary>A local file medium that stages its items in memory.</summary>
  public sealed record ScratchMedium(string Path)
    : Medium<ScratchMedium>,
      IWritableMedium,
      IStageableBinding
  {
    protected override ScratchMedium Self => this;

    public override string Location => Path;

    public override IReadOnlyDictionary<string, string> Values =>
      new Dictionary<string, string> { ["Scratch"] = Path };

    public override IReadOnlyList<string> AcceptedKeys => [];

    public override ScratchMedium WithValues(IReadOnlyDictionary<string, string> values) => this;

    public override IStorageMedium CreateMedium(BindingContext context) =>
      new FileStorageMedium(Path);

    public IBinding<T> DeriveStaging<T>(StagingRequest<T> item)
      where T : notnull => BindingBuilder<T>.Instance.Memory();
  }

  /// <summary>In-memory "databases" of named tables, shared by every <see cref="TableStore{TRow}"/>.</summary>
  public static class TableStore
  {
    public static Dictionary<string, Dictionary<string, List<object>>> Databases { get; } = [];

    /// <summary>When set, a staging table is derived in this database instead.</summary>
    public static string? StageInDatabase { get; set; }

    public static List<object> Table(string database, string table)
    {
      if (!Databases.TryGetValue(database, out var tables))
        Databases[database] = tables = [];
      if (!tables.TryGetValue(table, out var rows))
        tables[table] = rows = [];
      return rows;
    }
  }

  /// <summary>
  /// A table in an in-memory database: it stages in a <c>_staging</c> table
  /// of the same database and copies it in itself when published.
  /// </summary>
  public sealed record TableStore<TRow>(string Database, string Table)
    : StoreBinding<IEnumerable<TRow>, TableStore<TRow>>,
      IWritableFormat,
      IWritableMedium,
      IStageableBinding,
      INativePublishBinding
    where TRow : notnull
  {
    protected override TableStore<TRow> Self => this;

    public override string Format => "table";

    public override IReadOnlyDictionary<string, string> Values =>
      new Dictionary<string, string> { ["Database"] = Database, ["Table"] = Table };

    public override IReadOnlyList<string> AcceptedKeys => [];

    public override TableStore<TRow> WithValues(IReadOnlyDictionary<string, string> values) => this;

    public override IStorageAdapter<IEnumerable<TRow>> CreateAdapter(BindingContext context) =>
      new TableAdapter(Database, Table);

    public IBinding<T> DeriveStaging<T>(StagingRequest<T> item)
      where T : notnull =>
      (this with { Database = TableStore.StageInDatabase ?? Database, Table = Table + "_staging" })
        is IBinding<T> staging
        ? staging
        : throw new InvalidOperationException("Not this store's item type.");

    public ISupportsNativePublish CreateNativePublish(BindingContext context) =>
      new NativeCopy(Database, Table);

    private sealed record NativeCopy(string Database, string Table) : ISupportsNativePublish
    {
      public bool CanPublishNativelyFrom(ISupportsNativePublish staging) =>
        staging is NativeCopy other && other.Database == Database && other.Table != Table;

      public FlowIO<IStagedPublish> StagePublishFrom(ISupportsNativePublish staging)
      {
        var from = (NativeCopy)staging;
        var copy = TableStore.Table(from.Database, from.Table).ToList();
        return FlowIO.Pure<IStagedPublish>(new Staged(Database, Table, copy));
      }
    }

    private sealed class Staged(string database, string table, List<object> copy) : IStagedPublish
    {
      public FlowIO<FlowUnit> Publish() =>
        FlowIO.Lift(() =>
        {
          var rows = TableStore.Table(database, table);
          rows.Clear();
          rows.AddRange(copy);
          return FlowUnit.Default;
        });

      public FlowIO<FlowUnit> Discard() => FlowIO.Pure(FlowUnit.Default);
    }

    private sealed class TableAdapter(string database, string table)
      : IStorageAdapter<IEnumerable<TRow>>
    {
      public StorageTraits Traits { get; } = new();

      public FlowIO<IEnumerable<TRow>> Load() =>
        FlowIO.Lift(
          () => (IEnumerable<TRow>)TableStore.Table(database, table).Cast<TRow>().ToList()
        );

      public FlowIO<FlowUnit> Save(IEnumerable<TRow> data) =>
        FlowIO.Lift(() =>
        {
          var rows = TableStore.Table(database, table);
          rows.Clear();
          rows.AddRange(data.Cast<object>());
          return FlowUnit.Default;
        });

      public FlowIO<bool> Exists() =>
        FlowIO.Lift(
          () => TableStore.Databases.TryGetValue(database, out var t) && t.ContainsKey(table)
        );

      public FlowIO<ValidationResult> ProbeSample(int sampleSize) =>
        FlowIO.Pure(ValidationResult.Success());

      public FlowIO<ValidationResult> ProbeAllRows() => FlowIO.Pure(ValidationResult.Success());

      public FlowIO<ValidationResult> ProbeWriteTarget() => FlowIO.Pure(ValidationResult.Success());
    }
  }
}
