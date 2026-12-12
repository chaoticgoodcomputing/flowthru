using Flowthru.Core.Tests.Catalog;
using Flowthru.Data.Catalog;
using Flowthru.Data.Storage;
using Flowthru.Flow;
using Flowthru.Hosting;
using Flowthru.Prelude;
using Flowthru.Tests.Kits.Catalog;
using Flowthru.Validation.PreFlight;
using Flowthru.Validation.Runtime;
using Microsoft.Extensions.DependencyInjection;

namespace Flowthru.Core.Tests.Validation;

/// <summary>
/// A binding its Catalog Developer made read-only (it says why in
/// <see cref="BindingTraits.ReadOnlyReason"/>) can't be a step's output:
/// hermetic pre-flight fails the flow before any step runs, naming the item,
/// the step that writes it, and the reason.
/// </summary>
[TestFixture]
[Category("Validation")]
public class ReadOnlyBindingPreFlightTests
{
  private const string Reason = "it reads only the active rows";

  private static readonly ExecutionOptions Hermetic =
    new() { ValidationDepth = ValidationDepth.Hermetic };

  public sealed class FilteredCatalog : CatalogAbstract
  {
    public IItem<int> Seed => Declare(Item.Of<int>("Seed").Bind(b => b.Literal(21)));

    public IItem<int> Active =>
      Declare(Item.Of<int>("Active").Bind(_ => new ReadOnlyBinding<int>(Reason, 7)));

    public IItem<int> Copy => Declare(Item.Of<int>("Copy").Bind(b => b.Memory()));

    public IItem<IEnumerable<int>> Rows =>
      Declare(Item.Of<IEnumerable<int>>("Rows").Bind(b => b.Memory()));

    /// <summary>
    /// Read-only by its binding, whose adapter says so too
    /// (<c>CanWrite = false</c>), and declared <c>.ReadOnly()</c> on its anchor.
    /// </summary>
    public IItem<int> ConstrainedActive =>
      Declare(
        Item.Of<int>("ConstrainedActive")
          .ReadOnly()
          .Bind(_ => new ReadOnlyBinding<int>(Reason, 7, AdapterCanWrite: false))
      );

    public IItem<IEnumerable<int>> ActiveRows =>
      Declare(
        Item.Of<IEnumerable<int>>("ActiveRows")
          .Bind(_ => new ReadOnlyBinding<IEnumerable<int>>(Reason, [1, 2]))
      );
  }

  private static async Task<(FlowResult Result, FilteredCatalog Catalog)> Run(
    Func<FilteredCatalog, BuiltFlow> flow
  )
  {
    var services = new ServiceCollection();
    services.AddFlowthru(b =>
    {
      b.RegisterCatalog(_ => new FilteredCatalog());
      b.RegisterFlow<FilteredCatalog>("main", flow);
    });
    var sp = services.BuildServiceProvider();
    var result = await sp.GetRequiredService<IFlowthruService>().RunAsync("main", Hermetic);
    return (result, sp.GetRequiredService<FilteredCatalog>());
  }

  [Test]
  public async Task AStepThatWritesAReadOnlyItem_FailsHermeticPreFlight()
  {
    var (result, catalog) = await Run(c =>
      FlowBuilder.CreateFlow("main", p => p.AddStep<int, int>("refresh", x => x, c.Seed, c.Active))
    );

    Assert.That(result.IsSuccess, Is.False);
    var error = result
      .StepResults.OfType<StepResult.Failed>()
      .Select(f => ((RuntimeError.PreFlightFailed)f.Error).Cause)
      .OfType<PreFlightError.ReadOnlyItemWritten>()
      .Single();
    Assert.That(error.ItemId, Is.EqualTo("Active"));
    Assert.That(error.StepLabel, Is.EqualTo("refresh"));
    Assert.That(error.Reason, Is.EqualTo(Reason));
    Assert.That(
      error.Message,
      Does.Contain("Active")
        .And.Contain("refresh")
        .And.Contain("read-only")
        .And.Contain("Catalog Developer")
        .And.Contain(Reason)
    );
    Assert.That(
      await catalog.Active.Load().Run(),
      Is.EqualTo(new EffResult<int>.Success(7)),
      "Nothing may be written."
    );
  }

  [Test]
  public async Task AConstrainedReadOnlyItemThatIsWritten_ReportsOnlyTheReadOnlyError()
  {
    var (result, _) = await Run(c =>
      FlowBuilder.CreateFlow(
        "main",
        p =>
#pragma warning disable FT1102 // the pre-flight backstop is what's under test
          p.AddStep<int, int>("refresh", x => x, c.Seed, c.ConstrainedActive)
#pragma warning restore FT1102
      )
    );

    var errors = result
      .StepResults.OfType<StepResult.Failed>()
      .Select(f => ((RuntimeError.PreFlightFailed)f.Error).Cause)
      .ToArray();
    Assert.That(
      errors,
      Has.Length.EqualTo(1),
      () => string.Join("; ", errors.Select(e => e.Message))
    );
    Assert.That(errors[0], Is.InstanceOf<PreFlightError.ReadOnlyItemWritten>());
  }

  [Test]
  public async Task AStepThatOnlyReadsAReadOnlyItem_Passes()
  {
    var (result, catalog) = await Run(c =>
      FlowBuilder.CreateFlow("main", p => p.AddStep<int, int>("copy", x => x, c.Active, c.Copy))
    );

    Assert.That(result.IsSuccess, Is.True, () => result.ToString());
    Assert.That(await catalog.Copy.Load().Run(), Is.EqualTo(new EffResult<int>.Success(7)));
  }

  [Test]
  public async Task ABulkTransferIntoAReadOnlyItem_FailsHermeticPreFlight_Once()
  {
    var (result, _) = await Run(c =>
      FlowBuilder.CreateFlow("main", p => p.AddBulkTransfer(c.Rows, c.ActiveRows))
    );

    var causes = result
      .StepResults.OfType<StepResult.Failed>()
      .Select(f => ((RuntimeError.PreFlightFailed)f.Error).Cause)
      .ToArray();
    var errors = causes
      .OfType<PreFlightError.ReadOnlyItemWritten>()
      .Select(e => (e.ItemId, e.StepLabel))
      .ToArray();
    Assert.That(errors, Is.EqualTo(new[] { ("ActiveRows", "BulkTransfer_Rows_to_ActiveRows") }));
    // The read-only target leaves the transfer no rung either; FT3013 says
    // why, so the negotiation doesn't report the same mistake again.
    Assert.That(
      causes.OfType<PreFlightError.BulkTransferRungUnavailable>(),
      Is.Empty,
      string.Join(" | ", causes.Select(c => c.Message))
    );
  }

  /// <summary>Items over hand-built adapters, one of them read-only.</summary>
  public sealed class HandBuiltCatalog : CatalogAbstract
  {
    public IItem<int> Seed =>
      Declare(Item.Of<int>("Seed").Bind(_ => TestBindings.Adapter(Literal(21))));

    public IItem<int> Active =>
      Declare(
        Item.Of<int>("Active")
          .Bind(_ =>
            TestBindings.Adapter(Literal(7), traits: new BindingTraits { ReadOnlyReason = Reason })
          )
      );

    private static MemoryStorageAdapter<int> Literal(int value)
    {
      var memory = new MemoryStorageAdapter<int>();
      memory.Save(value).Run().GetAwaiter().GetResult();
      return memory;
    }
  }

  [Test]
  public async Task AStepThatWritesAHandBuiltReadOnlyItem_FailsHermeticPreFlight()
  {
    var services = new ServiceCollection();
    services.AddFlowthru(b =>
    {
      b.RegisterCatalog(_ => new HandBuiltCatalog());
      b.RegisterFlow<HandBuiltCatalog>(
        "main",
        c =>
          FlowBuilder.CreateFlow(
            "main",
            p => p.AddStep<int, int>("refresh", x => x, c.Seed, c.Active)
          )
      );
    });
    await using var sp = services.BuildServiceProvider();

    var result = await sp.GetRequiredService<IFlowthruService>().RunAsync("main", Hermetic);

    var error = result
      .StepResults.OfType<StepResult.Failed>()
      .Select(f => ((RuntimeError.PreFlightFailed)f.Error).Cause)
      .OfType<PreFlightError.ReadOnlyItemWritten>()
      .Single();
    Assert.That((error.ItemId, error.Reason), Is.EqualTo(("Active", Reason)));
  }

  /// <summary>
  /// Items whose bindings' types say they can only be read: a medium half
  /// that isn't an <see cref="IWritableMedium"/>, a format half that isn't an
  /// <see cref="IWritableFormat"/>, and a directory of such a format.
  /// </summary>
  public sealed class TypedCatalog : CatalogAbstract
  {
    public IItem<string> Seed => Declare(Item.Of<string>("Seed").Bind(b => b.Memory()));

    public IItem<string> Feed =>
      Declare(Item.Of<string>("Feed").Bind(b => b.Text().On(new FeedMedium("feed.txt"))));

    public IItem<string> Report =>
      Declare(
        Item.Of<string>("Report")
          .Bind(_ => new ReportFormat().OnLocal(LocalRoot.Data).At("report.txt"))
      );

    public IItem<DirectoryOf<string>> Reports =>
      Declare(
        Item.Of<DirectoryOf<string>>("Reports")
          .Bind(b => b.Directory(_ => new ReportFormat()).OnLocal(LocalRoot.Data).At("reports"))
      );

    public IItem<string> Notes =>
      Declare(Item.Of<string>("Notes").Bind(b => b.Text().OnLocal(LocalRoot.Data).At("notes.txt")));
  }

  private static async Task<PreFlightError.ReadOnlyItemWritten[]> RunTyped(
    Func<TypedCatalog, BuiltFlow> flow
  )
  {
    var root = Path.Combine(Path.GetTempPath(), "flowthru-typed-" + Guid.NewGuid().ToString("N"));
    var services = new ServiceCollection();
    services.AddFlowthru(b =>
    {
      b.BindRoot(LocalRoot.Data, root);
      b.RegisterCatalog(_ => new TypedCatalog());
      b.RegisterFlow<TypedCatalog>("main", flow);
    });
    await using var sp = services.BuildServiceProvider();
    var result = await sp.GetRequiredService<IFlowthruService>().RunAsync("main", Hermetic);
    // A step that passes pre-flight may still fail to read a missing file.
    return result
      .StepResults.OfType<StepResult.Failed>()
      .Select(f => f.Error)
      .OfType<RuntimeError.PreFlightFailed>()
      .Select(f => f.Cause)
      .OfType<PreFlightError.ReadOnlyItemWritten>()
      .ToArray();
  }

  [Test]
  public async Task WritingAnItemWhoseMediumOnlyReads_FailsHermeticPreFlight()
  {
    var errors = await RunTyped(c =>
      FlowBuilder.CreateFlow(
        "main",
#pragma warning disable FT1425 // the pre-flight backstop is what's under test
        p => p.AddStep<string, string>("write", x => x, c.Seed, c.Feed)
#pragma warning restore FT1425
      )
    );

    Assert.That(
      errors.Select(e => (e.ItemId, e.Reason)),
      Is.EqualTo(new[] { ("Feed", "its medium (FeedMedium) can only be read") })
    );
  }

  [Test]
  public async Task WritingAnItemWhoseFormatOnlyReads_FailsHermeticPreFlight()
  {
    var errors = await RunTyped(c =>
      FlowBuilder.CreateFlow(
        "main",
#pragma warning disable FT1425 // the pre-flight backstop is what's under test
        p => p.AddStep<string, string>("write", x => x, c.Seed, c.Report)
#pragma warning restore FT1425
      )
    );

    Assert.That(
      errors.Select(e => (e.ItemId, e.Reason)),
      Is.EqualTo(new[] { ("Report", "its format (report) can only be read") })
    );
  }

  [Test]
  public async Task WritingADirectoryOfAFormatThatOnlyReads_FailsHermeticPreFlight()
  {
    var errors = await RunTyped(c =>
      FlowBuilder.CreateFlow(
        "main",
        p =>
          p.AddStep<string, DirectoryOf<string>>(
            "write",
            x => new DirectoryOf<string>(new Dictionary<string, string> { ["a"] = x }),
            c.Seed,
            c.Reports
          )
      )
    );

    Assert.That(
      errors.Select(e => (e.ItemId, e.Reason)),
      Is.EqualTo(new[] { ("Reports", "its files' format (report) can only be read") })
    );
  }

  [Test]
  public async Task ReadingThem_AndWritingAWritableFile_Passes() =>
    Assert.That(
      await RunTyped(c =>
        FlowBuilder.CreateFlow(
          "main",
          p => p.AddStep<string, string>("copy", x => x, c.Feed, c.Notes)
        )
      ),
      Is.Empty
    );

  /// <summary>A medium that can be read but not written (an HTTP resource, say).</summary>
  private sealed record FeedMedium(string Path) : Medium<FeedMedium>
  {
    protected override FeedMedium Self => this;

    public override string Location => Path;

    public override IReadOnlyDictionary<string, string> Values =>
      new Dictionary<string, string> { [BindingKeys.Path] = Path };

    public override IReadOnlyList<string> AcceptedKeys => [BindingKeys.Path];

    public override FeedMedium WithValues(IReadOnlyDictionary<string, string> values) =>
      this with
      {
        Path = values.GetValueOrDefault(BindingKeys.Path, Path),
      };

    public override IStorageMedium CreateMedium(BindingContext context) =>
      new LocalMedium(LocalRoot.Data, Path).CreateMedium(context);
  }

  /// <summary>A format that can be read but not written (a spreadsheet, say).</summary>
  private sealed record ReportFormat : FileFormat<string, ReportFormat>
  {
    protected override ReportFormat Self => this;

    public override string Format => "report";

    public override ByteEncoding ByteEncoding => new ByteEncoding.Opaque(Format);

    public override string DefaultFilePattern => "*.txt";

    public override IReadOnlyList<string> AcceptedKeys => [];

    public override IStorageAdapter<string> CreateAdapter(
      IStorageMedium medium,
      BindingContext context
    ) => new MemoryStorageAdapter<string>();
  }

  /// <summary>A binding over memory whose Catalog Developer made it read-only.</summary>
  private sealed record ReadOnlyBinding<T>(string Why, T Value, bool AdapterCanWrite = true)
    : IBinding<T>
    where T : notnull
  {
    public IReadOnlyList<global::Flowthru.Data.Quality.ResourceCheck> ResourceChecks => [];
    public IReadOnlyList<global::Flowthru.Validation.Runtime.ServiceDependency> ServiceDependencies =>
      [];
    public global::Flowthru.Data.Quality.StructuralChecks<T> StructuralChecks =>
      global::Flowthru.Data.Quality.StructuralChecks<T>.Standard;

    public string Format => "read-only";

    public IReadOnlyDictionary<string, string> Values { get; } = new Dictionary<string, string>();

    public BindingTraits Traits => new() { ReadOnlyReason = Why };

    public IReadOnlyList<string> AcceptedKeys => [];

    public IBinding<T> WithValues(IReadOnlyDictionary<string, string> values) => this;

    public IStorageAdapter<T> CreateAdapter(BindingContext context)
    {
      var memory = new MemoryStorageAdapter<T>();
      memory.Save(Value).Run().GetAwaiter().GetResult();
      return AdapterCanWrite ? memory : new ReadOnlyAdapter<T>(memory);
    }
  }

  /// <summary>Memory storage whose traits say it can't be written.</summary>
  private sealed class ReadOnlyAdapter<T>(MemoryStorageAdapter<T> inner) : IStorageAdapter<T>
  {
    public StorageTraits Traits { get; } = inner.Traits with { CanWrite = false };

    public FlowIO<T> Load() => inner.Load();

    public FlowIO<FlowUnit> Save(T data) =>
      FlowIO.Fail<FlowUnit>(
        new RuntimeError.External(
          "ReadOnlyAdapter.Save",
          new InvalidOperationException("read-only")
        )
      );

    public FlowIO<bool> Exists() => inner.Exists();

    public FlowIO<ValidationResult> ProbeSample(int sampleSize) => inner.ProbeSample(sampleSize);

    public FlowIO<ValidationResult> ProbeAllRows() => inner.ProbeAllRows();

    public FlowIO<ValidationResult> ProbeWriteTarget() => inner.ProbeWriteTarget();
  }
}
