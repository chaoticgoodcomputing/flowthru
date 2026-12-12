using Flowthru.Data.Catalog;
using Flowthru.Data.Storage;
using Flowthru.Extensions.DuckDB.Tests.Fixtures;
using Flowthru.Flow;
using Flowthru.Hosting;
using Flowthru.Prelude;
using Flowthru.Step.DuckDb;
using Flowthru.Step.DuckDb.Internal;
using Flowthru.Tests.Kits.Catalog;
using Flowthru.Validation.PreFlight;
using Flowthru.Validation.PreFlight.DuckDb;
using Flowthru.Validation.Runtime;
using Flowthru.Validation.Runtime.DuckDb;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SysIO = System.IO;

namespace Flowthru.Extensions.DuckDB.Tests;

/// <summary>
/// A DuckDB transform reads and writes Parquet. Byte addressing is a medium
/// capability, so a CSV item on a local file is byte-addressable too, and its
/// in-place view type-checks as a transform endpoint. The engine refuses an
/// endpoint whose bytes aren't Parquet: at pre-flight (FTDDB3004), from the
/// design-time surfaces that run the same check, and, for a run that skips
/// pre-flight, before the engine touches anything (FTDDB4004).
/// </summary>
[TestFixture]
[Category("DuckDB")]
public class DuckDbEndpointEncodingTests
{
  private string _root = null!;
  private IDuckDbEngine _engine = null!;

  [SetUp]
  public void SetUp()
  {
    _root = SysIO.Path.Combine(
      SysIO.Path.GetTempPath(),
      $"flowthru-duckdb-encoding-{Guid.NewGuid():N}"
    );
    SysIO.Directory.CreateDirectory(_root);
    _engine = new InProcessDuckDbEngine();
  }

  [TearDown]
  public void TearDown()
  {
    if (SysIO.Directory.Exists(_root))
      SysIO.Directory.Delete(_root, recursive: true);
  }

  // ── A run that skips pre-flight ─────────────────────────────────────────

  [Test]
  public async Task ACsvInput_FailsWithTheTypedEncodingError_BeforeTheEngineRuns()
  {
    var events = CsvEvents("events");
    await Save(events, [MakeEvent(2, "NZ", 2.0), MakeEvent(1, "AU", 1.0)]);
    var sorted = ParquetEvents("sorted_events");

    var result = await Sort(events, sorted).RunAsync();

    Assert.That(result.IsSuccess, Is.False, "A CSV input must not reach the engine.");
    var cause = ExtensionCause(result);
    Assert.Multiple(() =>
    {
      Assert.That(cause, Is.InstanceOf<DuckDbRuntimeError.EndpointNotParquet>(), cause.Message);
      Assert.That(cause.DiagnosticCode, Is.EqualTo("FTDDB4004"));
      Assert.That(cause.Message, Does.Contain("'events'").And.Contain("csv"));
      Assert.That(SysIO.File.Exists(Path("sorted_events.parquet")), Is.False);
    });
  }

  [Test]
  public async Task ACsvOutput_GetsNoParquetBytes_AndTheRunFails()
  {
    var events = ParquetEvents("events");
    await Save(events, [MakeEvent(1, "AU", 1.0)]);
    var sorted = CsvEvents("sorted_events");

    var result = await Sort(events, sorted).RunAsync();

    var csv = Path("sorted_events.csv");
    Assert.Multiple(() =>
    {
      Assert.That(
        SysIO.File.Exists(csv) && StartsWithParquetMagic(csv),
        Is.False,
        "The engine wrote Parquet bytes into a file its item reads as CSV."
      );
      Assert.That(result.IsSuccess, Is.False, "A run that can't write its output must fail.");
    });
    var cause = ExtensionCause(result);
    Assert.Multiple(() =>
    {
      Assert.That(cause, Is.InstanceOf<DuckDbRuntimeError.EndpointNotParquet>(), cause.Message);
      Assert.That(cause.DiagnosticCode, Is.EqualTo("FTDDB4004"));
      Assert.That(cause.Message, Does.Contain("'sorted_events'").And.Contain("csv"));
    });
  }

  // ── Pre-flight ──────────────────────────────────────────────────────────

  [Test]
  public async Task TheHook_RejectsACsvInput_NamingTheStepTheRelationAndTheEncoding()
  {
    var flow = Sort(CsvEvents("events"), ParquetEvents("sorted_events"));

    var error = Single(await RunHookExpectingErrors(flow));

    var rejected = (DuckDbPreFlightError.EndpointNotParquet)error;
    Assert.Multiple(() =>
    {
      Assert.That(rejected.DiagnosticCode, Is.EqualTo("FTDDB3004"));
      Assert.That(rejected.StepLabel, Is.EqualTo("sort_events"));
      Assert.That(rejected.ItemLabel, Is.EqualTo("events"));
      Assert.That(rejected.Encoding, Is.InstanceOf<ByteEncoding.Csv>());
      Assert.That(rejected.Message, Does.Contain("relation 'events'").And.Contain("csv"));
    });
  }

  [Test]
  public async Task TheHook_RejectsACsvOutput()
  {
    var flow = Sort(ParquetEvents("events"), CsvEvents("sorted_events"));

    var error = Single(await RunHookExpectingErrors(flow));

    var rejected = (DuckDbPreFlightError.EndpointNotParquet)error;
    Assert.Multiple(() =>
    {
      Assert.That(rejected.DiagnosticCode, Is.EqualTo("FTDDB3004"));
      Assert.That(rejected.ItemLabel, Is.EqualTo("sorted_events"));
      Assert.That(rejected.Message, Does.Contain("output").And.Contain("csv"));
    });
  }

  [Test]
  public async Task TheHook_ReportsEveryNonParquetEndpoint_AndStillChecksTheSql()
  {
    var flow = FlowBuilder.CreateFlow(
      "csv-everywhere",
      f =>
        f.AddDuckDbTransform(
          label: "bad_projection",
          input: CsvEvents("events").InPlace(),
          output: CsvEvents("sorted_events").InPlace(),
          sql: "SELECT Id, Country, 1 AS Extra FROM events",
          engine: _engine
        )
    );

    var errors = await RunHookExpectingErrors(flow);

    Assert.That(
      errors.Select(e => e.DiagnosticCode),
      Is.EquivalentTo(new[] { "FTDDB3004", "FTDDB3004", "FTDDB3002" })
    );
  }

  [Test]
  public async Task TheHook_PassesParquetEndpoints()
  {
    var outcome = await RunHook(Sort(ParquetEvents("events"), ParquetEvents("sorted_events")));

    Assert.That(outcome.IsValid, Is.True);
  }

  [Test]
  public async Task AnEnvironmentThatBindsCsv_FailsTheOfflineSmokeTest_AndOneThatBindsParquetPasses()
  {
    var csv = await HostedDryRun("Csv");
    var parquet = await HostedDryRun("Parquet");

    var failed = csv.StepResults.OfType<StepResult.Failed>().Single();
    var cause = ((PreFlightError.External)((RuntimeError.PreFlightFailed)failed.Error).Cause).Cause;
    Assert.Multiple(() =>
    {
      Assert.That(failed.StepLabel, Is.EqualTo("preflight:external:duckdb"));
      Assert.That(cause, Is.InstanceOf<DuckDbPreFlightError.EndpointNotParquet>());
      Assert.That(cause.Message, Does.Contain("'Events'").And.Contain("csv"));
      Assert.That(parquet.IsSuccess, Is.True, string.Join("; ", parquet.StepResults));
    });
  }

  // ── Design time: the same check from a unit test ────────────────────────

  [Test]
  public async Task StepValidate_ACsvEndpoint_FailsWithTheSameDiagnostic()
  {
    var flow = Sort(CsvEvents("events"), ParquetEvents("sorted_events"));
    var step = (DuckDbTransformStep<EventRow>)flow.Steps.Single();

    var outcome = await step.Validate().Run();

    var result = ((EffResult<ValidationResult>.Success)outcome).Value;
    Assert.That(result.IsValid, Is.False);
    Assert.That(
      result.Errors.Single().Details,
      Is.EqualTo("FTDDB3004"),
      "The design-time surface carries the pre-flight code."
    );
  }

  [Test]
  public async Task ValidateDuckDbTransforms_ACsvEndpoint_Fails()
  {
    var flow = Sort(ParquetEvents("events"), CsvEvents("sorted_events"));

    var result = await flow.ValidateDuckDbTransforms();

    Assert.That(result.IsValid, Is.False);
    Assert.That(result.Errors.Single().Message, Does.Contain("sorted_events"));
  }

  // ── Harness ─────────────────────────────────────────────────────────────

  private string Path(string fileName) => SysIO.Path.Combine(_root, fileName);

  private IItem<IEnumerable<EventRow>> CsvEvents(string label) =>
    TestItems.Bind(
      Item.Of<IEnumerable<EventRow>>(label)
        .ByteAddressable()
        .Bind(b => b.Csv().AtPath(Path($"{label}.csv")))
    );

  private IItem<IEnumerable<EventRow>> ParquetEvents(string label) =>
    TestItems.Bind(
      Item.Of<IEnumerable<EventRow>>(label)
        .ByteAddressable()
        .Bind(b => b.Parquet().AtPath(Path($"{label}.parquet")))
    );

  private BuiltFlow Sort(IItem<IEnumerable<EventRow>> input, IItem<IEnumerable<EventRow>> output) =>
    FlowBuilder.CreateFlow(
      "duckdb-encoding",
      f =>
        f.AddDuckDbTransform(
          label: "sort_events",
          input: input.InPlace(),
          output: output.InPlace(),
          sql: $"SELECT * FROM {input.Label} ORDER BY Id",
          engine: _engine
        )
    );

  private static EventRow MakeEvent(long id, string country, double value) =>
    new()
    {
      Id = id,
      Country = country,
      OccurredAt = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddDays(id),
      Value = value,
    };

  private static async Task Save<TRow>(IItem<IEnumerable<TRow>> item, IReadOnlyList<TRow> rows)
  {
    var outcome = await item.Save(rows).Run();
    Assert.That(
      outcome,
      Is.InstanceOf<EffResult<FlowUnit>.Success>(),
      $"Seeding failed: {outcome}"
    );
  }

  private static bool StartsWithParquetMagic(string path)
  {
    var head = new byte[4];
    using var stream = SysIO.File.OpenRead(path);
    return stream.Read(head, 0, 4) == 4 && head.SequenceEqual("PAR1"u8.ToArray());
  }

  private static IExtensionRuntimeError ExtensionCause(FlowResult result)
  {
    var failed = result.StepResults.OfType<StepResult.Failed>().Single();
    var error = failed.Error;
    while (error is RuntimeError.StepFailed stepFailed)
      error = stepFailed.Cause;
    Assert.That(error, Is.InstanceOf<RuntimeError.ExtensionError>(), error.Message);
    return ((RuntimeError.ExtensionError)error).Cause;
  }

  private static async Task<Validated<PreFlightError, FlowUnit>> RunHook(BuiltFlow flow)
  {
    var outcome = await new DuckDbTransformValidationHook().Validate(flow).Run();
    return ((EffResult<Validated<PreFlightError, FlowUnit>>.Success)outcome).Value;
  }

  private static async Task<IReadOnlyList<DuckDbPreFlightError>> RunHookExpectingErrors(
    BuiltFlow flow
  )
  {
    var outcome = await RunHook(flow);
    Assert.That(
      outcome,
      Is.InstanceOf<Validated<PreFlightError, FlowUnit>.Invalid>(),
      "Expected pre-flight findings, got a pass."
    );
    return ((Validated<PreFlightError, FlowUnit>.Invalid)outcome)
      .Errors.Cast<PreFlightError.External>()
      .Select(e => (DuckDbPreFlightError)e.Cause)
      .ToList();
  }

  private static DuckDbPreFlightError Single(IReadOnlyList<DuckDbPreFlightError> errors)
  {
    Assert.That(errors, Has.Count.EqualTo(1), string.Join(" | ", errors.Select(e => e.Message)));
    return errors[0];
  }

  private async Task<FlowResult> HostedDryRun(string environment)
  {
    var services = new ServiceCollection();
    services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
    services.AddFlowthru(b =>
    {
      b.UseDuckDb();
      b.BindRoot(LocalRoot.Data, _root);
      b.RegisterCatalog<EncodingCatalog>().SelectEnvironment(environment);
      b.RegisterFlow<EncodingCatalog, IDuckDbEngine>(
        "analytics",
        (catalog, engine) =>
          FlowBuilder.CreateFlow(
            "analytics",
            f =>
              f.AddDuckDbTransform(
                label: "sort_events",
                input: catalog.Events.InPlace(),
                output: catalog.SortedEvents.InPlace(),
                sql: "SELECT * FROM Events ORDER BY Id",
                engine: engine
              )
          )
      );
    });
    await using var provider = services.BuildServiceProvider();
    return await provider
      .GetRequiredService<IFlowthruService>()
      .RunAsync(
        options: new ExecutionOptions
        {
          DryRun = DryRunOption.On,
          ValidationDepth = ValidationDepth.Hermetic,
        }
      );
  }

  /// <summary>Where the catalog's events live: Parquet in one environment, CSV in another.</summary>
  public abstract record Storage : IClosedEnvironment
  {
    private Storage() { }

    public sealed record Parquet : Storage;

    public sealed record Csv : Storage;
  }

  public sealed class EncodingCatalog : CatalogAbstract<Storage>
  {
    public IItem<IEnumerable<EventRow>> Events =>
      Declare(
        Item.Of<IEnumerable<EventRow>>("Events")
          .ByteAddressable()
          .Bind(
            (env, b) =>
              env switch
              {
                Storage.Parquet => b.Parquet().OnLocal(LocalRoot.Data).At("events.parquet"),
                Storage.Csv => b.Csv().OnLocal(LocalRoot.Data).At("events.csv"),
              }
          )
      );

    public IItem<IEnumerable<EventRow>> SortedEvents =>
      Declare(
        Item.Of<IEnumerable<EventRow>>("SortedEvents")
          .ByteAddressable()
          .Bind(b => b.Parquet().OnLocal(LocalRoot.Data).At("sorted.parquet"))
      );
  }
}
