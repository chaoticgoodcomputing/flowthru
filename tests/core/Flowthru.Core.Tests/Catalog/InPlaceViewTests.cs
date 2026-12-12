using System.Text;
using Flowthru.Core.Tests.Flow;
using Flowthru.Core.Tests.Storage;
using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;
using Flowthru.Data.Storage;
using Flowthru.Flow;
using Flowthru.Prelude;
using Flowthru.Step;
using Flowthru.Tests.Kits.Catalog;
using Flowthru.Validation.PreFlight;
using Flowthru.Validation.Runtime;

namespace Flowthru.Core.Tests.Catalog;

/// <summary>
/// The in-place view, <c>item.InPlace()</c>: an engine reads or writes the
/// item where it lives, and the item's checks are still honored. Each
/// operation demands the capability it uses; a write stages when the item's
/// binding stages the engine's write, so its checks judge it before it's
/// published, and otherwise its <c>AfterWrite</c> checks run on a separate
/// read.
/// </summary>
[TestFixture]
public class InPlaceViewTests
{
  /// <summary>A step of a run with no recorded state.</summary>
  private static StepRun AStep =>
    new(TestRuns.With(), outputsStaged: false, redirectsToStaging: false);

  private string _dir = null!;

  [SetUp]
  public void SetUp()
  {
    _dir = Path.Combine(Path.GetTempPath(), $"flowthru-in-place-{Guid.NewGuid():N}");
    Directory.CreateDirectory(_dir);
  }

  [TearDown]
  public void TearDown()
  {
    if (Directory.Exists(_dir))
      Directory.Delete(_dir, recursive: true);
  }

  // ── Locating bytes ─────────────────────────────────────────────────────

  [Test]
  public async Task AByteAddressableDeclaration_LocatesItsFile()
  {
    var path = Path.Combine(_dir, "rows.json");
    var rows = Declare(
      Item.Of<IEnumerable<TestRow>>("Rows").ByteAddressable().Bind(b => b.Json().AtPath(path))
    );

    var view = rows.InPlace();
    var located = await view.LocateBytes().Run();

    Assert.That(view.Capabilities, Is.EqualTo(new[] { ItemCapability.ByteAddressable }));
    Assert.That(((ByteLocation.LocalFile)Value(located)).Path, Is.EqualTo(Path.GetFullPath(path)));
  }

  [Test]
  public void ADeclarationWithoutAnInPlaceOptIn_HasNoInPlaceView()
  {
    var rows = Declare(
      Item.Of<IEnumerable<TestRow>>("Rows").Bind(b => b.Json().AtPath(Path.Combine(_dir, "r.json")))
    );

    var ex = Assert.Throws<InvalidOperationException>(() => rows.InPlace());
    Assert.That(ex!.Message, Does.Contain("'Rows'").And.Contain(".ByteAddressable()"));
  }

  [Test]
  public async Task AFileBackedItem_TakesItsCapabilityFromItsMedium()
  {
    var path = Path.Combine(_dir, "rows.json");
    var item = TestItems.Bind(
      Item.Of<IEnumerable<TestRow>>("rows").ByteAddressable().Bind(b => b.Json().AtPath(path))
    );

    var located = await item.InPlace().LocateBytes().Run();

    Assert.That(((ByteLocation.LocalFile)Value(located)).Path, Is.EqualTo(Path.GetFullPath(path)));
  }

  [Test]
  public async Task ASingletonJsonItem_LocatesItsFile()
  {
    var path = Path.Combine(_dir, "settings.json");
    var item = TestItems.Bind(
      Item.Of<TestRow>("settings").ByteAddressable().Bind(b => b.Json().AtPath(path))
    );

    var located = await item.InPlace().LocateBytes().Run();

    Assert.That(((ByteLocation.LocalFile)Value(located)).Path, Is.EqualTo(Path.GetFullPath(path)));
  }

  [Test]
  public void AnItemThatLivesInMemory_HasNoInPlaceView()
  {
    var item = TestItems.Over<IEnumerable<int>>(
      "in-memory",
      new MemoryStorageAdapter<IEnumerable<int>>()
    );

    var ex = Assert.Throws<InvalidOperationException>(() => item.InPlace());
    Assert.That(ex!.Message, Does.Contain("'in-memory'"));
  }

  [Test]
  public void AnOperationTheViewCantDo_ThrowsWhenAsked_NamingTheOptIn()
  {
    var table = Declare(
      Item.Of<IEnumerable<int>>("Table").BulkExportable().Bind(_ => new TableBinding(new Table()))
    );

    var ex = Assert.Throws<InvalidOperationException>(() => table.InPlace().LocateBytes());
    Assert.That(ex!.Message, Does.Contain(".ByteAddressable()"));
  }

  // ── How the bytes are encoded ──────────────────────────────────────────

  [Test]
  public void AByteAddressableView_IsEncodedAsItsFormatDeclares()
  {
    var rows = Declare(
      Item.Of<IEnumerable<TestRow>>("Rows")
        .ByteAddressable()
        .Bind(b => b.Json().AtPath(Path.Combine(_dir, "rows.json")))
    );

    Assert.That(rows.InPlace().ByteEncoding, Is.EqualTo(new ByteEncoding.Json()));
  }

  [Test]
  public void AFormatNoEngineReads_IsOpaque_AndNamedByItsFormat()
  {
    var notes = Declare(
      Item.Of<string>("Notes")
        .ByteAddressable()
        .Bind(b => b.Text().AtPath(Path.Combine(_dir, "n.txt")))
    );

    var encoding = notes.InPlace().ByteEncoding;

    Assert.That(encoding, Is.EqualTo(new ByteEncoding.Opaque("text")));
    Assert.That(encoding.Name, Is.EqualTo("text"));
  }

  [Test]
  public void AStore_IsOpaqueUnlessItDeclaresAnEncoding()
  {
    var location = new FixedLocation(Path.Combine(_dir, "rows.parquet"));

    var opaque = TestItems.Bind(
      Item.Of<IEnumerable<int>>("opaque")
        .ByteAddressable()
        .Bind(_ =>
          TestBindings.ByteAddressable(new MemoryStorageAdapter<IEnumerable<int>>(), location)
        )
    );
    var parquet = TestItems.Bind(
      Item.Of<IEnumerable<int>>("parquet")
        .ByteAddressable()
        .Bind(_ =>
          TestBindings.ByteAddressable(
            new MemoryStorageAdapter<IEnumerable<int>>(),
            location,
            new ByteEncoding.Parquet()
          )
        )
    );

    Assert.That(
      opaque.InPlace().ByteEncoding,
      Is.EqualTo(new ByteEncoding.Opaque("byte-addressable-adapter"))
    );
    Assert.That(parquet.InPlace().ByteEncoding, Is.EqualTo(new ByteEncoding.Parquet()));
  }

  [Test]
  public void AViewThatIsntByteAddressable_HasNoEncoding_AndNamesTheOptIn()
  {
    var table = Declare(
      Item.Of<IEnumerable<int>>("Table").BulkExportable().Bind(_ => new TableBinding(new Table()))
    );

    var ex = Assert.Throws<InvalidOperationException>(() => _ = table.InPlace().ByteEncoding);
    Assert.That(ex!.Message, Does.Contain(".ByteAddressable()"));
  }

  [Test]
  public void ByteEncoding_MatchesEveryCase()
  {
    ByteEncoding[] encodings =
    [
      new ByteEncoding.Parquet(),
      new ByteEncoding.Csv(),
      new ByteEncoding.Json(),
      new ByteEncoding.Opaque("excel"),
    ];

    var names = encodings.Select(e =>
      e.Match(
        onParquet: p => p.Name,
        onCsv: c => c.Name,
        onJson: j => j.Name,
        onOpaque: o => $"opaque:{o.Format}"
      )
    );

    Assert.That(names, Is.EqualTo(new[] { "parquet", "csv", "json", "opaque:excel" }));
  }

  // ── An engine writing bytes ────────────────────────────────────────────

  [Test]
  public async Task AStagedWrite_ThatFailsItsChecks_IsNeverPublished()
  {
    var path = Path.Combine(_dir, "out.json");
    var output = Declare(
      Item.Of<IEnumerable<TestRow>>("Out")
        .ByteAddressable()
        // Auto: a written, lossless item is judged before its write.
        .CheckEach(condition: r => r.Id > 0, label: "ids should be positive")
        .Bind(b => b.Json().AtPath(path))
    );

    var result = await output
      .InPlace()
      .WriteBytes(AStep, location => EngineWrites(location, """[{"Id":-1,"Name":"bad"}]"""))
      .Run();

    var failure = (RuntimeError.CheckFailed)((EffResult<FlowUnit>.Failure)result).Error;
    Assert.That(failure.Timing, Is.EqualTo(CheckAt.BeforeWrite));
    Assert.That(File.Exists(path), Is.False, "A stage that failed its checks is discarded.");
  }

  [Test]
  public async Task AStagedWrite_ThatPassesItsChecks_IsPublished()
  {
    var path = Path.Combine(_dir, "out.json");
    var output = Declare(
      Item.Of<IEnumerable<TestRow>>("Out")
        .ByteAddressable()
        .CheckEach(condition: r => r.Id > 0, label: "ids should be positive")
        .Bind(b => b.Json().AtPath(path))
    );
    string? written = null;

    var result = await output
      .InPlace()
      .WriteBytes(
        AStep,
        location =>
        {
          written = ((ByteLocation.LocalFile)location).Path;
          return EngineWrites(location, """[{"Id":1,"Name":"ok"}]""");
        }
      )
      .Run();

    Assert.That(result, Is.InstanceOf<EffResult<FlowUnit>.Success>(), result.ToString());
    Assert.That(written, Is.Not.EqualTo(Path.GetFullPath(path)), "The engine wrote to a stage.");
    Assert.That(File.ReadAllText(path), Does.Contain("\"ok\""));
  }

  [Test]
  public async Task AnUnstagedWrite_JudgesItsAfterWriteChecks_OnASeparateRead_AndLeavesTheData()
  {
    var path = Path.Combine(_dir, "note.txt");
    var output = Declare(
      Item.Of<string>("Note")
        .ByteAddressable()
        .Check(condition: v => v != "bad", label: "should not be bad", at: CheckAt.AfterWrite)
        .Bind(b => b.Text().AtPath(path))
    );
    string? written = null;

    var result = await output
      .InPlace()
      .WriteBytes(
        AStep,
        location =>
        {
          written = ((ByteLocation.LocalFile)location).Path;
          return EngineWrites(location, "bad");
        }
      )
      .Run();

    var failure = (RuntimeError.CheckFailed)((EffResult<FlowUnit>.Failure)result).Error;
    Assert.That(failure.Timing, Is.EqualTo(CheckAt.AfterWrite));
    Assert.That(
      written,
      Is.EqualTo(Path.GetFullPath(path)),
      "Nothing stages, so it's written in place."
    );
    Assert.That(File.ReadAllText(path), Is.EqualTo("bad"));
  }

  [Test]
  public async Task AnUnstagedWrite_NarrowsAnAutoBeforeWriteCheck()
  {
    var path = Path.Combine(_dir, "note.txt");
    var output = Declare(
      Item.Of<string>("Note")
        .ByteAddressable()
        .Check(condition: v => v != "bad", label: "should not be bad")
        .Bind(b => b.Text().AtPath(path))
    );

    var result = await output
      .InPlace()
      .WriteBytes(AStep, location => EngineWrites(location, "bad"))
      .Run();

    Assert.That(result, Is.InstanceOf<EffResult<FlowUnit>.Success>(), result.ToString());
  }

  [Test]
  public async Task AnExplicitBeforeWriteCheck_OnAnUnstagedEngineWrite_FailsPreFlight()
  {
    var output = Declare(
      Item.Of<string>("Note")
        .ByteAddressable()
        .Check(condition: v => v != "bad", label: "should not be bad", at: CheckAt.BeforeWrite)
        .Bind(b => b.Text().AtPath(Path.Combine(_dir, "note.txt")))
    );
    var flow = FlowBuilder.CreateFlow(
      "engine",
      p => p.Add(new EngineWrite<string>("write", output.InPlace(), "bad"))
    );

    var error = CheckHonoringPreFlight
      .Check(flow)
      .OfType<Validated<PreFlightError, FlowUnit>.Invalid>()
      .SelectMany(i => i.Errors)
      .Cast<PreFlightError.CheckUnhonorable>()
      .Single();

    Assert.That(error.Timing, Is.EqualTo(CheckAt.BeforeWrite));
    Assert.That(error.Message, Does.Contain("writes it in place"));
    await Task.CompletedTask;
  }

  [Test]
  public void AStagedEngineWrite_HonorsAnExplicitBeforeWriteCheck()
  {
    var output = Declare(
      Item.Of<IEnumerable<TestRow>>("Out")
        .ByteAddressable()
        .CheckEach(
          condition: r => r.Id > 0,
          label: "ids should be positive",
          at: CheckAt.BeforeWrite
        )
        .Bind(b => b.Json().AtPath(Path.Combine(_dir, "out.json")))
    );
    var flow = FlowBuilder.CreateFlow(
      "engine",
      p => p.Add(new EngineWrite<IEnumerable<TestRow>>("write", output.InPlace(), "[]"))
    );

    Assert.That(
      CheckHonoringPreFlight.Check(flow).OfType<Validated<PreFlightError, FlowUnit>.Invalid>(),
      Is.Empty
    );
  }

  [Test]
  public void TheMatrix_ListsAnEngineWrite_AsInPlace()
  {
    var output = Declare(
      Item.Of<string>("Note")
        .ByteAddressable()
        .Check(condition: v => v != "bad", label: "should not be bad", at: CheckAt.AfterWrite)
        .Bind(b => b.Text().AtPath(Path.Combine(_dir, "note.txt")))
    );
    var flow = FlowBuilder.CreateFlow(
      "engine",
      p => p.Add(new EngineWrite<string>("write", output.InPlace(), "bad"))
    );

    var plan = CheckMatrix.HonoringPlan(flow.Steps.Single(), _ => true);

    Assert.That(plan, Has.Some.Contain("should not be bad' at AfterWrite"));
  }

  // ── An in-place bulk transfer ──────────────────────────────────────────

  [Test]
  public async Task AnInPlaceTransfer_MovesTheRows_Natively()
  {
    var (from, to) = (new Table(1, 2, 3), new Table(9));
    var flow = Transfer(from, to);

    var result = await flow.RunAsync();

    Assert.That(result.IsSuccess, Is.True, Describe(result));
    Assert.That(to.Rows, Is.EqualTo(new[] { 1, 2, 3 }));
    Assert.That(from.Exports, Is.EqualTo(1));
  }

  [Test]
  public async Task AnInPlaceTransfer_JudgesTheSourcesBeforeReadChecks_BeforeExporting()
  {
    var (from, to) = (new Table(1, -2), new Table(9));
    var flow = Transfer(
      from,
      to,
      source: a =>
        a.CheckEach(condition: r => r > 0, label: "should be positive", at: CheckAt.BeforeRead)
    );

    var result = await flow.RunAsync();

    Assert.That(CheckFailure(result).Timing, Is.EqualTo(CheckAt.BeforeRead));
    Assert.That(from.Exports, Is.EqualTo(0), "Nothing is exported from a source that failed.");
    Assert.That(to.Rows, Is.EqualTo(new[] { 9 }));
  }

  [Test]
  public async Task AnInPlaceTransfer_IntoAStagingTarget_DiscardsAnImportThatFailsItsChecks()
  {
    var (from, to) = (new Table(1, -2), new Table(9));
    var flow = Transfer(
      from,
      to,
      target: a => a.CheckEach(condition: r => r > 0, label: "should be positive"),
      staging: true
    );

    var result = await flow.RunAsync();

    Assert.That(CheckFailure(result).Timing, Is.EqualTo(CheckAt.BeforeWrite));
    Assert.That(to.Rows, Is.EqualTo(new[] { 9 }), "The staged import was discarded.");
    Assert.That(to.Discarded, Is.EqualTo(1));
  }

  [Test]
  public async Task AnInPlaceTransfer_IntoAStagingTarget_PublishesAnImportThatPasses()
  {
    var (from, to) = (new Table(1, 2), new Table(9));
    var flow = Transfer(
      from,
      to,
      target: a => a.CheckEach(condition: r => r > 0, label: "should be positive"),
      staging: true
    );

    var result = await flow.RunAsync();

    Assert.That(result.IsSuccess, Is.True, Describe(result));
    Assert.That(to.Rows, Is.EqualTo(new[] { 1, 2 }));
    Assert.That(to.Published, Is.EqualTo(1));
  }

  [Test]
  public async Task AnInPlaceTransfer_IntoATargetThatCantStage_JudgesAfterWrite_AndLeavesTheData()
  {
    var (from, to) = (new Table(1, -2), new Table(9));
    var flow = Transfer(
      from,
      to,
      target: a =>
        a.CheckEach(condition: r => r > 0, label: "should be positive", at: CheckAt.AfterWrite)
    );

    var result = await flow.RunAsync();

    Assert.That(CheckFailure(result).Timing, Is.EqualTo(CheckAt.AfterWrite));
    Assert.That(to.Rows, Is.EqualTo(new[] { 1, -2 }));
  }

  [Test]
  public void AnInPlaceTransfer_AskingBeforeWrite_OfATargetThatCantStage_FailsPreFlight()
  {
    var flow = Transfer(
      new Table(1),
      new Table(),
      target: a =>
        a.CheckEach(condition: r => r > 0, label: "should be positive", at: CheckAt.BeforeWrite)
    );

    var error = CheckHonoringPreFlight
      .Check(flow)
      .OfType<Validated<PreFlightError, FlowUnit>.Invalid>()
      .SelectMany(i => i.Errors)
      .Cast<PreFlightError.CheckUnhonorable>()
      .Single();

    Assert.That(error.ItemId, Is.EqualTo("To"));
    Assert.That(error.Timing, Is.EqualTo(CheckAt.BeforeWrite));
  }

  [Test]
  public async Task AnItemTransfer_OnTheNativeRung_HonorsTheTargetsChecks_OnAStagedImport()
  {
    var (from, to) = (new Table(1, -2), new Table(9));
    var catalog = new StandaloneCatalog();
    var source = catalog.Bind(
      Item.Of<IEnumerable<int>>("From").BulkExportable().Bind(_ => new TableBinding(from)),
      "From"
    );
    var target = catalog.Bind(
      Item.Of<IEnumerable<int>>("To")
        .BulkImportable()
        .CheckEach(condition: r => r > 0, label: "should be positive")
        .Bind(_ => new StagingTableBinding(to)),
      "To"
    );
    var flow = FlowBuilder.CreateFlow("t", p => p.AddBulkTransfer(source, target));

    var result = await flow.RunAsync();

    Assert.That(CheckFailure(result).Timing, Is.EqualTo(CheckAt.BeforeWrite));
    Assert.That(to.Rows, Is.EqualTo(new[] { 9 }));
    Assert.That(to.Discarded, Is.EqualTo(1));
  }

  // ── helpers ────────────────────────────────────────────────────────────

  private static T Value<T>(EffResult<T> result) =>
    result is EffResult<T>.Success success
      ? success.Value
      : throw new AssertionException(result.ToString());

  private static FlowIO<FlowUnit> EngineWrites(ByteLocation location, string content) =>
    FlowIO.LiftAsync(
      async ct =>
      {
        var path = ((ByteLocation.LocalFile)location).Path;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllTextAsync(path, content, ct);
        return FlowUnit.Default;
      },
      source: "engine"
    );

  private static RuntimeError.CheckFailed CheckFailure(FlowResult result) =>
    (RuntimeError.CheckFailed)
      (
        (RuntimeError.StepFailed)result.StepResults.OfType<StepResult.Failed>().Single().Error
      ).Cause;

  private static string Describe(FlowResult result) =>
    string.Join(" | ", result.StepResults.OfType<StepResult.Failed>().Select(f => f.Error.Message));

  private static BuiltFlow Transfer(
    Table from,
    Table to,
    Func<
      ItemAnchor<IEnumerable<int>, SingleEnvironment, object, IAnd<IBulkExportBinding, object>>,
      ItemAnchor<IEnumerable<int>, SingleEnvironment, object, IAnd<IBulkExportBinding, object>>
    >? source = null,
    Func<
      ItemAnchor<IEnumerable<int>, SingleEnvironment, object, IAnd<IBulkImportBinding, object>>,
      ItemAnchor<IEnumerable<int>, SingleEnvironment, object, IAnd<IBulkImportBinding, object>>
    >? target = null,
    bool staging = false
  )
  {
    var catalog = new StandaloneCatalog();
    var exported = Item.Of<IEnumerable<int>>("From").BulkExportable();
    var imported = Item.Of<IEnumerable<int>>("To").BulkImportable();
    var fromItem = catalog.Bind(
      (source?.Invoke(exported) ?? exported).Bind(_ => new TableBinding(from)),
      "From"
    );
    var toItem = catalog.Bind(
      (target?.Invoke(imported) ?? imported).Bind(_ =>
        staging ? new StagingTableBinding(to) : new TableBinding(to)
      ),
      "To"
    );
    return FlowBuilder.CreateFlow(
      "t",
      p => p.AddBulkTransfer(fromItem.InPlace(), toItem.InPlace())
    );
  }

  private static IItem<T> Declare<T, TFormat, TMedium>(
    ItemAnchor<T, SingleEnvironment, TFormat, TMedium> anchor
  )
    where T : notnull
    where TFormat : class
    where TMedium : class => new StandaloneCatalog().Bind(anchor, "Item");

  private static IItem<T> Declare<T>(ItemAnchor<T, SingleEnvironment> anchor)
    where T : notnull => new StandaloneCatalog().Bind(anchor, "Item");

  private sealed class StandaloneCatalog : CatalogAbstract
  {
    public IItem<T> Bind<T>(ItemAnchor<T, SingleEnvironment> anchor, string name)
      where T : notnull => Declare(anchor, name);

    public IItem<T> Bind<T, TFormat, TMedium>(
      ItemAnchor<T, SingleEnvironment, TFormat, TMedium> anchor,
      string name
    )
      where T : notnull
      where TFormat : class
      where TMedium : class => Declare(anchor, name);
  }

  /// <summary>A step whose engine writes <paramref name="content"/> to its output in place.</summary>
  private sealed class EngineWrite<T>(string label, InPlaceView<T> output, string content)
    : IStepNode
    where T : notnull
  {
    public IReadOnlyList<global::Flowthru.Validation.Runtime.ServiceDependency> ServiceDependencies =>
      [];
    public string? CodeVersion => null;
    public string? DeclaredCacheIdentity => null;
    public global::Flowthru.Caching.StepUncacheableReason? DeclaredUncacheableReason => null;
    public string FlowLabel => string.Empty;

    public void OnAddedToFlow(string flowLabel) { }

    public string? SourceLanguage => null;

    public string Label => label;
    public NodeTraits Traits { get; } = new();
    public IReadOnlyList<IItem> Inputs => [];
    public IReadOnlyList<IItem> Outputs => [output];

    public FlowIO<ValidationResult> Validate() => FlowIO.Pure(ValidationResult.Success());

    public FlowIO<FlowUnit> Execute(StepRun run) =>
      output.WriteBytes(run, l => EngineWrites(l, content));
  }

  /// <summary>Bytes at a fixed local path.</summary>
  private sealed class FixedLocation(string path) : ISupportsByteLocation
  {
    public FlowIO<ByteLocation> LocateBytes() =>
      FlowIO.Pure<ByteLocation>(new ByteLocation.LocalFile(path));
  }

  /// <summary>
  /// A table of ints that exports and imports its rows natively, one per
  /// line, and can stage an import.
  /// </summary>
  private sealed class Table(params int[] rows)
  {
    public List<int> Rows { get; private set; } = [.. rows];
    public int Exports { get; set; }
    public int Published { get; set; }
    public int Discarded { get; set; }

    public void Replace(IEnumerable<int> rows) => Rows = [.. rows];

    public static IEnumerable<int> Parse(byte[] bytes) =>
      Encoding
        .UTF8.GetString(bytes)
        .Split('\n', StringSplitOptions.RemoveEmptyEntries)
        .Select(int.Parse)
        .ToArray();
  }

  private record TableBinding(Table Table)
    : StoreBinding<IEnumerable<int>, TableBinding>,
      IBulkExportBinding,
      IBulkImportBinding
  {
    protected override TableBinding Self => this;

    public override string Format => "table";

    public override IReadOnlyDictionary<string, string> Values { get; } =
      new Dictionary<string, string>();

    public override IReadOnlyList<string> AcceptedKeys => [];

    public override TableBinding WithValues(IReadOnlyDictionary<string, string> values) => this;

    public override IStorageAdapter<IEnumerable<int>> CreateAdapter(BindingContext context) =>
      new TableAdapter(Table);

    public ISupportsBulkExport CreateBulkExport(BindingContext context) => new TableAdapter(Table);

    public ISupportsBulkImport CreateBulkImport(BindingContext context) => new TableAdapter(Table);
  }

  private sealed record StagingTableBinding(Table Staged)
    : TableBinding(Staged),
      IStagedBulkImportBinding<IEnumerable<int>>
  {
    public ISupportsStagedBulkImport<IEnumerable<int>> CreateStagedBulkImport(
      BindingContext context
    ) => new TableAdapter(Table);
  }

  private sealed class TableAdapter(Table table)
    : IStorageAdapter<IEnumerable<int>>,
      ISupportsBulkExport,
      ISupportsStagedBulkImport<IEnumerable<int>>
  {
    public StorageTraits Traits { get; } = new();
    public string BulkProvider => "table";
    public string BulkWireFormat => "lines";
    public bool SupportsBulkExport => true;

    public FlowIO<IEnumerable<int>> Load() =>
      FlowIO.Lift<IEnumerable<int>>(() => table.Rows.ToArray());

    public FlowIO<FlowUnit> Save(IEnumerable<int> data) =>
      FlowIO.Lift(() =>
      {
        table.Replace(data);
        return FlowUnit.Default;
      });

    public FlowIO<bool> Exists() => FlowIO.Pure(true);

    public FlowIO<ValidationResult> ProbeSample(int sampleSize) =>
      FlowIO.Pure(ValidationResult.Success());

    public FlowIO<ValidationResult> ProbeAllRows() => FlowIO.Pure(ValidationResult.Success());

    public FlowIO<ValidationResult> ProbeWriteTarget() => FlowIO.Pure(ValidationResult.Success());

    public FlowIO<Stream> OpenBulkExport() =>
      FlowIO.Lift<Stream>(() =>
      {
        table.Exports++;
        return new MemoryStream(Encoding.UTF8.GetBytes(string.Join('\n', table.Rows) + "\n"));
      });

    public FlowIO<BulkImportChannel> OpenBulkImport() =>
      FlowIO.Lift<BulkImportChannel>(() => new Import(table));

    public FlowIO<StagedBulkImportChannel<IEnumerable<int>>> OpenStagedBulkImport() =>
      FlowIO.Lift<StagedBulkImportChannel<IEnumerable<int>>>(() => new StagedImport(table));
  }

  private sealed class Import(Table table) : BulkImportChannel
  {
    private readonly MemoryStream _bytes = new();

    public override ValueTask CompleteAsync(CancellationToken cancellationToken)
    {
      table.Replace(Table.Parse(_bytes.ToArray()));
      return ValueTask.CompletedTask;
    }

    public override bool CanRead => false;
    public override bool CanSeek => false;
    public override bool CanWrite => true;
    public override long Length => _bytes.Length;
    public override long Position
    {
      get => _bytes.Position;
      set => throw new NotSupportedException();
    }

    public override void Flush() { }

    public override int Read(byte[] buffer, int offset, int count) =>
      throw new NotSupportedException();

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) =>
      _bytes.Write(buffer, offset, count);
  }

  private sealed class StagedImport(Table table) : StagedBulkImportChannel<IEnumerable<int>>
  {
    private readonly MemoryStream _bytes = new();

    public override ValueTask<IStagedWrite<IEnumerable<int>>> StageAsync(
      CancellationToken cancellationToken
    ) =>
      ValueTask.FromResult<IStagedWrite<IEnumerable<int>>>(
        new Pending(table, Table.Parse(_bytes.ToArray()))
      );

    public override bool CanRead => false;
    public override bool CanSeek => false;
    public override bool CanWrite => true;
    public override long Length => _bytes.Length;
    public override long Position
    {
      get => _bytes.Position;
      set => throw new NotSupportedException();
    }

    public override void Flush() { }

    public override int Read(byte[] buffer, int offset, int count) =>
      throw new NotSupportedException();

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) =>
      _bytes.Write(buffer, offset, count);

    private sealed class Pending(Table table, IEnumerable<int> rows)
      : IStagedWrite<IEnumerable<int>>
    {
      public FlowIO<IEnumerable<int>> Load() => FlowIO.Pure(rows);

      public FlowIO<FlowUnit> Publish() =>
        FlowIO.Lift(() =>
        {
          table.Published++;
          table.Replace(rows);
          return FlowUnit.Default;
        });

      public FlowIO<FlowUnit> Discard() =>
        FlowIO.Lift(() =>
        {
          table.Discarded++;
          return FlowUnit.Default;
        });
    }
  }
}
