using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;
using Flowthru.Data.Storage;
using Flowthru.Flow;
using Flowthru.Prelude;
using Flowthru.Validation.PreFlight;

namespace Flowthru.Core.Tests.Validation;

/// <summary>
/// A store that admits one writer at a time (<see cref="IHasSingleWriterStore"/>)
/// can't take a step's staged and unstaged writes together: the staged write
/// holds its only write lock until it is published, so the unstaged one would
/// wait on it. Hermetic pre-flight refuses the mix (FT3025); a step may stage
/// all of its writes into the store, or none.
/// </summary>
[TestFixture]
[Category("Validation")]
public class SingleWriterStorePreFlightTests
{
  public sealed record Row(string Id);

  private static readonly Row[] Rows = [new("R1")];

  // ── A step's own writes ───────────────────────────────────────────────

  [Test]
  public async Task StagedAndUnstagedWritesIntoOneSingleWriterStore_AreRefused()
  {
    var (staged, unstaged) = (Store("db"), Store("db"));
    var flow = SplitFlow(Checked("Staged", staged), Unchecked("Unstaged", unstaged));

    var errors = await HermeticErrors(flow);

    var mix = errors.OfType<PreFlightError.StagedWriteMix>().Single();
    Assert.That(mix.StepLabel, Is.EqualTo("split"));
    Assert.That(mix.Store, Is.EqualTo("db"));
    Assert.That(mix.Staged, Is.EqualTo(new[] { "Staged" }));
    Assert.That(mix.Unstaged, Is.EqualTo(new[] { "Unstaged" }));
    Assert.That(
      global::Flowthru.Diagnostics.PreFlightErrorClassifier.Classify(mix).DiagnosticCode,
      Is.EqualTo("FT3025")
    );
    Assert.That(mix.Message, Does.Contain("'Staged'").And.Contain("'Unstaged'"));
  }

  [Test]
  public async Task AnUnstagedWriteThroughAStoreThatCantStage_CountsAsUnstaged()
  {
    var (staged, declining) = (Store("db"), Store("db", canStage: false));
    var flow = SplitFlow(Checked("Staged", staged), Checked("Declining", declining));

    var errors = await HermeticErrors(flow);

    Assert.That(
      errors.OfType<PreFlightError.StagedWriteMix>().Single().Unstaged,
      Is.EqualTo(new[] { "Declining" })
    );
  }

  [Test]
  public async Task EveryWriteStaged_OrNone_IsAllowed()
  {
    var allStaged = SplitFlow(Checked("A", Store("db")), Checked("B", Store("db")));
    var noneStaged = SplitFlow(Unchecked("C", Store("db")), Unchecked("D", Store("db")));

    Assert.That(await HermeticErrors(allStaged), Is.Empty);
    Assert.That(await HermeticErrors(noneStaged), Is.Empty);
  }

  [Test]
  public async Task AMixAcrossStores_OrOnAStoreWithConcurrentWriters_IsAllowed()
  {
    var acrossStores = SplitFlow(Checked("A", Store("one")), Unchecked("B", Store("two")));
    var concurrent = SplitFlow(Checked("C", Store(null)), Unchecked("D", Store(null)));

    Assert.That(await HermeticErrors(acrossStores), Is.Empty);
    Assert.That(await HermeticErrors(concurrent), Is.Empty);
  }

  // ── A publish step's writes ───────────────────────────────────────────

  [Test]
  public async Task APublishThatStagesOneCopyAndWritesAnotherDirectly_IsRefused()
  {
    // Each item copies in from a staging item elsewhere; one item's store
    // stages the copy, the other's can't.
    var catalog = new StandaloneCatalog();
    var a = catalog.Bind(
      Item.Of<IEnumerable<Row>>("A").Staged(b => b.Memory()).Bind(_ => Store("db").Binding()),
      "A"
    );
    var b = catalog.Bind(
      Item.Of<IEnumerable<Row>>("B")
        .Staged(b => b.Memory())
        .Bind(_ => Store("db", canStage: false).Binding()),
      "B"
    );
    var flow = SplitFlow(a, b);

    var errors = await HermeticErrors(flow);

    var mix = errors.OfType<PreFlightError.StagedWriteMix>().Single();
    Assert.That(mix.StepLabel, Is.EqualTo("Publish_A_B"));
    Assert.That(mix.Staged, Is.EqualTo(new[] { "A" }));
    Assert.That(mix.Unstaged, Is.EqualTo(new[] { "B" }));
  }

  // ── Fixtures ──────────────────────────────────────────────────────────

  private static async Task<IReadOnlyList<PreFlightError>> HermeticErrors(BuiltFlow flow) =>
    await PreFlightPipeline.Run(flow, scope: PreFlightScope.Hermetic).Run() switch
    {
      EffResult<Validated<PreFlightError, FlowUnit>>.Success
      {
        Value: Validated<PreFlightError, FlowUnit>.Invalid invalid
      } => invalid.Errors,
      EffResult<Validated<PreFlightError, FlowUnit>>.Success => [],
      EffResult<Validated<PreFlightError, FlowUnit>>.Failure failure =>
        throw new AssertionException($"Pre-flight didn't run: {failure.Error}"),
    };

  private static BuiltFlow SplitFlow(IItem<IEnumerable<Row>> first, IItem<IEnumerable<Row>> second)
  {
    var input = new StandaloneCatalog().Bind(
      Item.Of<IEnumerable<Row>>("Input").Bind(b => b.Memory()),
      "Input"
    );
    return FlowBuilder.CreateFlow(
      "main",
      p =>
        p.AddStep<IEnumerable<Row>, IEnumerable<Row>, IEnumerable<Row>>(
          "split",
          rows => (rows, rows),
          input,
          (first, second)
        )
    );
  }

  private static IItem<IEnumerable<Row>> Checked(string label, SingleWriterTestStore store) =>
    new StandaloneCatalog().Bind(
      Item.Of<IEnumerable<Row>>(label)
        .Check(
          condition: r => r.RowCount().MustBeLessOrEqualTo(10),
          label: "should hold at most ten rows",
          at: CheckAt.AfterWrite
        )
        .Bind(_ => store.Binding()),
      label
    );

  private static IItem<IEnumerable<Row>> Unchecked(string label, SingleWriterTestStore store) =>
    new StandaloneCatalog().Bind(
      Item.Of<IEnumerable<Row>>(label).Bind(_ => store.Binding()),
      label
    );

  private static SingleWriterTestStore Store(string? store, bool canStage = true) =>
    new(store, canStage);

  private sealed class StandaloneCatalog : CatalogAbstract
  {
    public IItem<T> Bind<T, TEnv>(ItemAnchor<T, TEnv> anchor, string name)
      where T : notnull => Declare(anchor, name);
  }

  /// <summary>An in-process store over a named single-writer store, which may stage.</summary>
  private sealed class SingleWriterTestStore(string? store, bool canStage)
    : IStorageAdapter<IEnumerable<Row>>,
      ISupportsStagedWrite<IEnumerable<Row>>,
      IHasSingleWriterStore
  {
    private IEnumerable<Row> _stored = Rows;

    public IBinding<IEnumerable<Row>> Binding() => new Described(this);

    public string? SingleWriterStore => store;

    public StorageTraits Traits { get; } = new();

    public bool CanStage => canStage;

    public FlowIO<IEnumerable<Row>> Load() => FlowIO.Pure(_stored);

    public FlowIO<FlowUnit> Save(IEnumerable<Row> data) =>
      FlowIO.Lift(() =>
      {
        _stored = data;
        return FlowUnit.Default;
      });

    public FlowIO<IStagedWrite<IEnumerable<Row>>> Stage(IEnumerable<Row> data) =>
      FlowIO.Pure<IStagedWrite<IEnumerable<Row>>>(new Pending(this, data));

    public FlowIO<bool> Exists() => FlowIO.Pure(true);

    public FlowIO<ValidationResult> ProbeSample(int sampleSize) =>
      FlowIO.Pure(ValidationResult.Success());

    public FlowIO<ValidationResult> ProbeAllRows() => FlowIO.Pure(ValidationResult.Success());

    public FlowIO<ValidationResult> ProbeWriteTarget() => FlowIO.Pure(ValidationResult.Success());

    private sealed class Pending(SingleWriterTestStore owner, IEnumerable<Row> value)
      : IStagedWrite<IEnumerable<Row>>
    {
      public FlowIO<IEnumerable<Row>> Load() => FlowIO.Pure(value);

      public FlowIO<FlowUnit> Publish() => owner.Save(value);

      public FlowIO<FlowUnit> Discard() => FlowIO.Pure(FlowUnit.Default);
    }

    private sealed record Described(SingleWriterTestStore Store)
      : StoreBinding<IEnumerable<Row>, Described>,
        IStagedWriteBinding<IEnumerable<Row>>,
        IStagingMedium
    {
      protected override Described Self => this;

      public override string Format => "single-writer-test";

      public override IReadOnlyDictionary<string, string> Values { get; } =
        new Dictionary<string, string>();

      public override Described WithValues(IReadOnlyDictionary<string, string> values) => this;

      public override IStorageAdapter<IEnumerable<Row>> CreateAdapter(BindingContext context) =>
        Store;

      public ISupportsStagedWrite<IEnumerable<Row>> CreateStagedWrite(BindingContext context) =>
        Store;
    }
  }
}
