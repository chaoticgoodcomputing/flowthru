using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;
using Flowthru.Data.Storage;
using Flowthru.Flow;
using Flowthru.Prelude;
using Flowthru.Tests.Kits.Catalog;
using Flowthru.Validation.PreFlight;

namespace Flowthru.Core.Tests.Validation;

/// <summary>
/// A binding's read warnings (<see cref="StructuralChecks{T}.WithReadWarning"/>):
/// the read probes' errors a warning accepts are reported as a
/// <see cref="CheckSeverity.Warn"/> check instead of failing
/// <see cref="BuiltinChecks.ShouldConformToSchema"/>.
/// </summary>
[TestFixture]
[Category("Validation")]
[Category("PreFlight")]
public class ReadWarningPreFlightTests
{
  private static readonly ValidationResult Drifted = ValidationResult.Failure(
    "in",
    ValidationErrorType.TypeMismatch,
    "Price: numeric(18,6) vs numeric"
  );

  private static readonly ValidationResult Missing = ValidationResult.Failure(
    "in",
    ValidationErrorType.SchemaMismatch,
    "missing column Price"
  );

  private const string DriftLabel = "column types should match the model";

  private static readonly StructuralChecks<int> WithDriftWarning =
    StructuralChecks<int>.Standard.WithReadWarning(
      DriftLabel,
      e => e.ErrorType == ValidationErrorType.TypeMismatch
    );

  [TestCase(InspectionLevel.Shallow)]
  [TestCase(InspectionLevel.Deep)]
  public async Task ReadWarning_ReportsDriftAsAWarningAndPasses(InspectionLevel depth)
  {
    var report = await Run(Input(Drifted, WithDriftWarning), depth);

    Assert.That(report.Outcome.IsValid, Is.True);
    var input = report.Items.Single(i => i.ItemLabel == "in");
    Assert.That(input.Passed(BuiltinChecks.ShouldConformToSchema), Is.True);
    Assert.That(input[DriftLabel].Failed, Is.True);
    Assert.That(input[DriftLabel].Severity, Is.EqualTo(CheckSeverity.Warn));
    Assert.That(input[DriftLabel].Detail, Does.Contain("numeric(18,6)"));
  }

  [Test]
  public async Task ReadWarning_LeavesOtherErrorsBlocking()
  {
    var report = await Run(Input(Missing, WithDriftWarning), InspectionLevel.Shallow);

    Assert.That(report.Outcome.IsValid, Is.False);
    var input = report.Items.Single(i => i.ItemLabel == "in");
    Assert.That(input.Failed(BuiltinChecks.ShouldConformToSchema), Is.True);
    Assert.That(input[DriftLabel].Passed, Is.True);
  }

  [Test]
  public async Task ReadWarning_DoesNotTouchTheWriteTarget()
  {
    var checks = StructuralChecks<int>.Standard.WithReadWarning(DriftLabel, _ => true);
    var item = (IHasBuiltinChecks)Input(Drifted, checks, target: Drifted);

    var run = Value(await item.RunBuiltinChecks(BuiltinProbe.WriteTarget).Run());

    Assert.That(run.Probe.IsValid, Is.False);
    Assert.That(run.Warnings, Is.Empty);
  }

  [Test]
  public async Task WriteTargetWarning_DoesNotTouchTheReadProbes()
  {
    var checks = StructuralChecks<int>.Standard.WithWriteTargetWarning(DriftLabel, _ => true);
    var item = (IHasBuiltinChecks)Input(Drifted, checks);

    var run = Value(await item.RunBuiltinChecks(BuiltinProbe.Sample).Run());

    Assert.That(run.Probe.IsValid, Is.False);
    Assert.That(run.Warnings, Is.Empty);
  }

  [Test]
  public async Task StandardChecks_TypeMismatchAtDeepDepth_FailsSchemaConformance()
  {
    var report = await Run(Input(Drifted, checks: null), InspectionLevel.Deep);

    var input = report.Items.Single(i => i.ItemLabel == "in");
    Assert.That(input.Failed(BuiltinChecks.ShouldConformToSchema), Is.True);
    Assert.That(
      input[BuiltinChecks.EveryRowShouldDeserialize].Outcome,
      Is.EqualTo(CheckOutcome.Skipped)
    );
  }

  [Test]
  public void ReadWarnings_ListsTheLabels()
  {
    Assert.That(WithDriftWarning.ReadWarnings, Is.EqualTo(new[] { DriftLabel }));
    Assert.That(WithDriftWarning.WriteTargetWarnings, Is.Empty);
  }

  [Test]
  public void ReadWarning_RejectsABuiltinLabel()
  {
    Assert.Throws<ArgumentException>(
      () =>
        StructuralChecks<int>.Standard.WithReadWarning(
          BuiltinChecks.ShouldConformToSchema,
          _ => true
        )
    );
  }

  [Test]
  public async Task ItemEvaluation_ReportsTheReadWarnings()
  {
    var report = await ItemEvaluation.FullyAsync(Input(Drifted, WithDriftWarning));

    Assert.That(report.Passed(BuiltinChecks.ShouldConformToSchema), Is.True);
    Assert.That(report[DriftLabel].Failed, Is.True);
  }

  [Test]
  public void TheBindingsStructuralChecks_ReachTheItem()
  {
    var item = TestItems.Over<int>("in", new ProbeAdapter(Drifted, Drifted), WithDriftWarning);

    Assert.That(((Item<int>)item).StructuralChecks, Is.SameAs(WithDriftWarning));
  }

  private static async Task<PreFlightReport> Run(IItem<int> input, InspectionLevel depth)
  {
    var result = await PreFlightPipeline.RunWithReport(Flow(input), inspectionLevel: depth).Run();
    return ((EffResult<PreFlightReport>.Success)result).Value;
  }

  private static BuiltinCheckRun Value(EffResult<BuiltinCheckRun> result) =>
    ((EffResult<BuiltinCheckRun>.Success)result).Value;

  private static BuiltFlow Flow(IItem<int> input) =>
    FlowBuilder.CreateFlow(
      "read-warning",
      b => b.AddStep<int, int>("step", x => x, input, TestItems.Memory<int>("out"))
    );

  private static IItem<int> Input(
    ValidationResult read,
    StructuralChecks<int>? checks,
    ValidationResult? target = null
  ) =>
    // Built-ins are opt-in: the input declares the read-side ones.
    TestItems.Bind(
      Item.Of<int>("in")
        .Declaring()
        .Bind(_ =>
          TestBindings.Adapter(new ProbeAdapter(read, target ?? ValidationResult.Success()), checks)
        )
    );

  /// <summary>An adapter whose read probes answer <paramref name="read"/>.</summary>
  private sealed class ProbeAdapter(ValidationResult read, ValidationResult target)
    : IStorageAdapter<int>
  {
    public StorageTraits Traits => new();

    public FlowIO<int> Load() => FlowIO.Pure(0);

    public FlowIO<FlowUnit> Save(int data) => FlowIO.Pure(FlowUnit.Default);

    public FlowIO<bool> Exists() => FlowIO.Pure(true);

    public FlowIO<ValidationResult> ProbeSample(int sampleSize) => FlowIO.Pure(read);

    public FlowIO<ValidationResult> ProbeAllRows() => FlowIO.Pure(read);

    public FlowIO<ValidationResult> ProbeWriteTarget() => FlowIO.Pure(target);
  }
}
