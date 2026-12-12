using System.Collections.Immutable;
using Flowthru.Data.Catalog;
using Flowthru.Data.Schema;
using Flowthru.Flow;
using Flowthru.Prelude;
using Flowthru.Step.Python;
using Flowthru.Step.Python.Internal;
using Flowthru.Tests.Kits;
using Flowthru.Tests.Kits.Catalog;
using Flowthru.Tests.Kits.Validation;
using Flowthru.Validation.PreFlight;
using Flowthru.Validation.PreFlight.Python;
using Flowthru.Validation.Runtime;
using Flowthru.Validation.Runtime.Python;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Flowthru.Extensions.Python.Tests.Laws;

/// <summary>
/// An executor that answers <see cref="IPythonExecutor.ValidateStep"/> with a
/// fixed declaration and passes every inspector, so hooks and dispatchers run
/// their laws without an interpreter.
/// </summary>
internal sealed class DeclaringExecutor(PythonStepMetadata declaration) : IPythonExecutor
{
  public int MaxConcurrency => 2;

  public string? GetInterpreterVersion() => "3.12.0";

  public FlowIO<PythonStepMetadata> ValidateStep(string moduleName, string functionName) =>
    FlowIO.Pure(declaration);

  public FlowIO<TOutput> Invoke<TInput, TOutput>(
    string moduleName,
    string functionName,
    TInput input
  ) =>
    FlowIO.Fail<TOutput>(
      new RuntimeError.InvariantViolated(nameof(DeclaringExecutor), "Invoke is not used.")
    );

  public FlowIO<Validated<PreFlightError, FlowUnit>> InvokeInspector(
    PythonServiceRegistration registration
  ) => FlowIO.Pure(Validated<PreFlightError, FlowUnit>.Pure(FlowUnit.Default));
}

/// <summary>The input schema of the laws' Python step.</summary>
[FlowthruSchema]
public sealed partial record LawsStepIn
{
  /// <summary>A value.</summary>
  public required int X { get; init; }
}

/// <summary>The output schema of the laws' Python step.</summary>
[FlowthruSchema]
public sealed partial record LawsStepOut
{
  /// <summary>A value.</summary>
  public required int Y { get; init; }
}

/// <summary>
/// Runs <see cref="IFlowValidationHookLaws"/> against the step-shape hook; it
/// rejects a Python step whose <c>@step</c> declares another input schema.
/// </summary>
[LawsSubject(typeof(PythonStepValidationHook))]
[TestFixture]
[Category("Python")]
public class PythonStepValidationHookLaws : IFlowValidationHookLaws
{
  private static readonly PythonStepMetadata Matching = new(["LawsStepIn"], ["LawsStepOut"], []);

  protected override IFlowValidationHook CreateHook() =>
    new PythonStepValidationHook(new DeclaringExecutor(Matching));

  protected override (IFlowValidationHook Hook, BuiltFlow Flow)? Rejection()
  {
    var executor = new DeclaringExecutor(new(["SomethingElse"], ["LawsStepOut"], []));
    var flow = FlowBuilder.CreateFlow(
      "laws-python",
      b =>
        b.AddPythonStep<LawsStepIn, LawsStepOut>(
          label: "step",
          module: "laws",
          function: "step",
          input: TestItems.Memory<LawsStepIn>("input"),
          output: TestItems.Memory<LawsStepOut>("output"),
          executor: executor
        )
    );
    return (new PythonStepValidationHook(executor), flow);
  }
}

/// <summary>
/// Runs <see cref="IFlowValidationHookLaws"/> against the requirements hook,
/// probing a stub venv; it rejects when the venv lacks the extension's
/// base requirement.
/// </summary>
[LawsSubject(typeof(PythonRequirementsValidationHook))]
[TestFixture]
[Category("Python")]
public class PythonRequirementsValidationHookLaws : IFlowValidationHookLaws
{
  private sealed class StubProbe(ImmutableDictionary<string, string> installed)
    : IInstalledPackageProbe
  {
    public ImmutableDictionary<string, string>? TryProbe() => installed;
  }

  private static PythonRequirementsValidationHook Hook(
    ImmutableDictionary<string, string> installed
  ) =>
    new(
      new StubProbe(installed),
      [new BasePythonExtensionCapability()],
      new DirectPythonLauncher(),
      () => "python3"
    );

  protected override IFlowValidationHook CreateHook() =>
    Hook(ImmutableDictionary<string, string>.Empty.Add("pyarrow", "18.0.0"));

  // The hook only checks the venv for a flow that has a Python step.
  protected override (IFlowValidationHook Hook, BuiltFlow Flow)? Rejection() =>
    (
      Hook(ImmutableDictionary<string, string>.Empty),
      FlowBuilder.CreateFlow(
        "laws-python-requirements",
        b =>
          b.AddPythonStep<LawsStepIn, LawsStepOut>(
            label: "step",
            module: "laws",
            function: "step",
            input: TestItems.Memory<LawsStepIn>("input"),
            output: TestItems.Memory<LawsStepOut>("output"),
            executor: new DeclaringExecutor(new(["LawsStepIn"], ["LawsStepOut"], []))
          )
      )
    );
}

/// <summary>Runs <see cref="IExtensionPreFlightErrorLaws"/> against every <see cref="PythonPreFlightError"/>.</summary>
[LawsSubject(typeof(PythonPreFlightError))]
[TestFixture]
[Category("Python")]
public class PythonPreFlightErrorLaws : IExtensionPreFlightErrorLaws
{
  protected override IEnumerable<IExtensionPreFlightError> Variants =>
    [
      new PythonPreFlightError.SchemaCountMismatch("step", PythonSchemaSide.Input, 1, 2),
      new PythonPreFlightError.SchemaCountMismatch("other", PythonSchemaSide.Output, 2, 0),
      new PythonPreFlightError.SchemaNameMismatch(
        "step",
        PythonSchemaSide.Input,
        0,
        "LawsStepIn",
        "Other"
      ),
      new PythonPreFlightError.ArityMismatch("step", "laws", "step", 1, 2),
      new PythonPreFlightError.ServiceInspectionFailed("laws.services.Alpha", "unreachable"),
      new PythonPreFlightError.MissingRequirement("pyarrow", ">=14", ["base"]),
      new PythonPreFlightError.VersionConstraintNotSatisfied("pyarrow", "13.0", ">=14", ["base"]),
    ];
}

/// <summary>Runs <see cref="IExtensionRuntimeErrorLaws"/> against every <see cref="PythonRuntimeError"/>.</summary>
[LawsSubject(typeof(PythonRuntimeError))]
[TestFixture]
[Category("Python")]
public class PythonRuntimeErrorLaws : IExtensionRuntimeErrorLaws
{
  protected override IEnumerable<IExtensionRuntimeError> Variants =>
    [
      new PythonRuntimeError.ModuleNotFound("laws", "No module named 'laws'"),
      new PythonRuntimeError.ModuleNotFound("other", "syntax error"),
      new PythonRuntimeError.FunctionMissing("laws", "step"),
      new PythonRuntimeError.DecoratorAbsent("laws", "step"),
      new PythonRuntimeError.WorkerError("laws", "step", "ValueError: boom"),
      new PythonRuntimeError.MarshallingFailed("input", "unsupported type"),
      new PythonRuntimeError.WorkerCrashed("exit code 137"),
    ];
}

/// <summary>Runs <see cref="IExtensionServiceDependencyLaws"/> against <see cref="PythonServiceDependency"/>.</summary>
[LawsSubject(typeof(PythonServiceDependency))]
[TestFixture]
[Category("Python")]
public class PythonServiceDependencyLaws : IExtensionServiceDependencyLaws
{
  protected override IExtensionServiceDependency CreateDependency() =>
    new PythonServiceDependency("laws.services.Alpha");

  protected override IExtensionServiceDependency? CreateOtherResource() =>
    new PythonServiceDependency("laws.services.Beta");
}

/// <summary>
/// Runs <see cref="IServiceDependencyDispatcherLaws"/> against the Python
/// dispatcher, with one registered service and an executor that passes its inspector.
/// </summary>
[LawsSubject(typeof(PythonServiceDependencyDispatcher))]
[TestFixture]
[Category("Python")]
public class PythonServiceDependencyDispatcherLaws : IServiceDependencyDispatcherLaws
{
  protected override IServiceDependencyDispatcher CreateDispatcher()
  {
    var options = new PythonRuntimeOptions();
    options.RegisterService("laws.services.Alpha", s => s.WithInspector("laws.inspectors.alpha"));
    return new PythonServiceDependencyDispatcher(
      new PythonServiceInspectorRegistry(Options.Create(options)),
      new DeclaringExecutor(PythonStepMetadata.Empty),
      NullLogger<PythonServiceDependencyDispatcher>.Instance
    );
  }

  protected override IExtensionServiceDependency OwnDependency() =>
    new PythonServiceDependency("laws.services.Alpha");
}

/// <summary>
/// Runs <see cref="IServiceProfileContributorLaws"/> against the executor's
/// profile contributor, which speaks for the <see cref="IPythonExecutor"/> service.
/// </summary>
[LawsSubject(typeof(PythonExecutorProfileContributor))]
[TestFixture]
[Category("Python")]
public class PythonExecutorProfileContributorLaws : IServiceProfileContributorLaws
{
  protected override IServiceProfileContributor CreateContributor() =>
    new PythonExecutorProfileContributor(new DeclaringExecutor(PythonStepMetadata.Empty));

  protected override ServiceDependency OwnDependency() => ServiceDependency.Of<IPythonExecutor>();
}
