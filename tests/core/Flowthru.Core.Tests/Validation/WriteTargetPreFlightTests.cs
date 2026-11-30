using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;
using Flowthru.Data.Storage;
using Flowthru.Flow;
using Flowthru.Prelude;
using Flowthru.Validation.PreFlight;

namespace Flowthru.Core.Tests.Validation;

/// <summary>
/// "write target should be reachable" on the items a flow writes (ADR 0012):
/// pre-flight runs it on the items that declare it (.CheckWriteTarget()), at
/// the tiers it resolves to, through the probe the item's binding answers.
/// </summary>
[TestFixture]
[Category("Validation")]
[Category("PreFlight")]
public class WriteTargetPreFlightTests
{
  private static readonly ValidationResult Unreachable = ValidationResult.Failure(
    "out",
    ValidationErrorType.WriteAccessDenied,
    "no write access"
  );

  private static readonly ValidationResult Drifted = ValidationResult.Failure(
    "out",
    ValidationErrorType.TypeMismatch,
    "Price: numeric(18,6) vs numeric"
  );

  private const string DriftLabel = "write target column types should match the model";

  [TestCase(InspectionLevel.Shallow)]
  [TestCase(InspectionLevel.Deep)]
  public async Task UnreachableOutput_FailsPreFlight(InspectionLevel depth)
  {
    var report = await Run(Output(Unreachable), depth);

    var invalid = (Validated<PreFlightError, FlowUnit>.Invalid)report.Outcome;
    Assert.That(invalid.Errors.Single(), Is.InstanceOf<PreFlightError.InspectionFailed>());
    Assert.That(
      ((PreFlightError.InspectionFailed)invalid.Errors.Single()).ItemId,
      Is.EqualTo("out")
    );
    var output = report.Items.Single(i => i.ItemLabel == "out");
    Assert.That(output.Failed(BuiltinChecks.WriteTargetShouldBeReachable), Is.True);
  }

  [Test]
  public async Task ReachableOutput_ReportsThePassedCheck()
  {
    var report = await Run(Output(ValidationResult.Success()), InspectionLevel.Shallow);

    Assert.That(report.Outcome.IsValid, Is.True);
    var output = report.Items.Single(i => i.ItemLabel == "out");
    Assert.That(output.Passed(BuiltinChecks.WriteTargetShouldBeReachable), Is.True);
  }

  [Test]
  public async Task HermeticScope_DoesNotProbeOutputs()
  {
    var flow = Flow(Output(Unreachable));

    var result = await PreFlightPipeline
      .RunWithReport(flow, inspectionLevel: InspectionLevel.Shallow, scope: PreFlightScope.Hermetic)
      .Run();

    var report = ((EffResult<PreFlightReport>.Success)result).Value;
    Assert.That(report.Outcome.IsValid, Is.True);
    Assert.That(report.Items.Any(i => i.ItemLabel == "out"), Is.False);
  }

  [Test]
  public async Task NoneDepth_DoesNotProbeOutputs()
  {
    var report = await Run(Output(Unreachable), InspectionLevel.None);

    Assert.That(report.Outcome.IsValid, Is.True);
  }

  [Test]
  public async Task MemoryOutput_IsNotProbed()
  {
    var report = await Run(ItemFactory.Singleton.Memory<int>("out"), InspectionLevel.Shallow);

    Assert.That(report.Items.Any(i => i.ItemLabel == "out"), Is.False);
  }

  [Test]
  public async Task OutputCappedAtNone_IsNotProbed()
  {
    var report = await Run(
      Output(Unreachable).WithMaxInspectionLevel(InspectionLevel.None),
      InspectionLevel.Shallow
    );

    Assert.That(report.Outcome.IsValid, Is.True);
  }

  [Test]
  public async Task WriteTargetWarning_ReportsDriftAsAWarningAndPasses()
  {
    var checks = StructuralChecks<int>.Standard.WithWriteTargetWarning(
      DriftLabel,
      e => e.ErrorType == ValidationErrorType.TypeMismatch
    );

    var report = await Run(Output(Drifted, checks), InspectionLevel.Shallow);

    Assert.That(report.Outcome.IsValid, Is.True);
    var output = report.Items.Single(i => i.ItemLabel == "out");
    Assert.That(output.Passed(BuiltinChecks.WriteTargetShouldBeReachable), Is.True);
    Assert.That(output[DriftLabel].Failed, Is.True);
    Assert.That(output[DriftLabel].Severity, Is.EqualTo(CheckSeverity.Warn));
  }

  [Test]
  public async Task WriteTargetWarning_LeavesOtherErrorsBlocking()
  {
    var checks = StructuralChecks<int>.Standard.WithWriteTargetWarning(
      DriftLabel,
      e => e.ErrorType == ValidationErrorType.TypeMismatch
    );

    var report = await Run(Output(Unreachable, checks), InspectionLevel.Shallow);

    Assert.That(report.Outcome.IsValid, Is.False);
    var output = report.Items.Single(i => i.ItemLabel == "out");
    Assert.That(output.Failed(BuiltinChecks.WriteTargetShouldBeReachable), Is.True);
    Assert.That(output[DriftLabel].Passed, Is.True);
  }

  [Test]
  public void WriteTargetWarning_RejectsABuiltinLabel()
  {
    Assert.Throws<ArgumentException>(
      () =>
        StructuralChecks<int>.Standard.WithWriteTargetWarning(
          BuiltinChecks.WriteTargetShouldBeReachable,
          _ => true
        )
    );
  }

  private static async Task<PreFlightReport> Run(IItem<int> output, InspectionLevel depth)
  {
    var result = await PreFlightPipeline.RunWithReport(Flow(output), inspectionLevel: depth).Run();
    return ((EffResult<PreFlightReport>.Success)result).Value;
  }

  private static BuiltFlow Flow(IItem<int> output) =>
    FlowBuilder.CreateFlow(
      "write-target",
      b =>
        b.AddStep<int, int>(
          "step",
          x => x,
          new Item<int>("in", new TargetAdapter(ValidationResult.Success())),
          output
        )
    );

  private static IItem<int> Output(
    ValidationResult target,
    StructuralChecks<int>? checks = null,
    CheckAt? declared = CheckAt.Auto
  ) =>
    new Item<int>(
      "out",
      new TargetAdapter(target),
      ItemChecks<int>.Empty,
      logger: null,
      structuralChecks: checks,
      builtins: declared is { } at
        ? BuiltinCheckSet.Empty.Add(
          new BuiltinCheck(BuiltinChecks.WriteTargetShouldBeReachable, at)
        )
        : null
    );

  [Test]
  public async Task OutputThatDeclaresNoWriteTarget_IsNotProbed()
  {
    var report = await Run(Output(Unreachable, declared: null), InspectionLevel.Deep);

    Assert.That(report.Outcome.IsValid, Is.True);
    Assert.That(report.Items.Any(i => i.ItemLabel == "out"), Is.False);
  }

  [Test]
  public async Task WriteTargetPinnedOnDemand_IsNotProbedAtPreFlight()
  {
    var report = await Run(Output(Unreachable, declared: CheckAt.OnDemand), InspectionLevel.Deep);

    Assert.That(report.Outcome.IsValid, Is.True);
  }

  [Test]
  public async Task WriteTargetPinnedToTheFullTier_WaitsForDeep()
  {
    var output = Output(Unreachable, declared: CheckAt.PreFlightFull);

    Assert.That((await Run(output, InspectionLevel.Shallow)).Outcome.IsValid, Is.True);
    Assert.That((await Run(output, InspectionLevel.Deep)).Outcome.IsValid, Is.False);
  }

  /// <summary>An adapter whose stored data is fine and whose write target answers <paramref name="target"/>.</summary>
  private sealed class TargetAdapter(ValidationResult target) : IStorageAdapter<int>
  {
    public StorageTraits Traits => new();

    public FlowIO<int> Load() => FlowIO.Pure(0);

    public FlowIO<FlowUnit> Save(int data) => FlowIO.Pure(FlowUnit.Default);

    public FlowIO<bool> Exists() => FlowIO.Pure(true);

    public FlowIO<ValidationResult> ProbeSample(int sampleSize) =>
      FlowIO.Pure(ValidationResult.Success());

    public FlowIO<ValidationResult> ProbeAllRows() => FlowIO.Pure(ValidationResult.Success());

    public FlowIO<ValidationResult> ProbeWriteTarget() => FlowIO.Pure(target);
  }
}
