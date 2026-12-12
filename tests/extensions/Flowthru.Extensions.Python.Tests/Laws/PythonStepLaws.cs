using Flowthru.Data.Catalog;
using Flowthru.Flow;
using Flowthru.Prelude;
using Flowthru.Step;
using Flowthru.Step.Python;
using Flowthru.Tests.Kits;
using Flowthru.Tests.Kits.Catalog;
using Flowthru.Tests.Kits.Step;
using Flowthru.Validation.PreFlight;
using Flowthru.Validation.Runtime;

namespace Flowthru.Extensions.Python.Tests.Laws;

/// <summary>
/// Runs <see cref="IStepNodeLaws{TIn, TOut}"/> against <see cref="PythonStep{TIn, TOut}"/>.
/// No interpreter runs: the step's executor is a stand-in that doubles its
/// input in C#, so the laws cover the step's own wiring (loading, the
/// transform, saving), not the Python bridge.
/// </summary>
[LawsSubject(typeof(PythonStep<,>))]
[TestFixture]
public class PythonStepLaws : IStepNodeLaws<PythonStepLaws.LawIn, PythonStepLaws.LawOut>
{
  public sealed record LawIn(int Value);

  public sealed record LawOut(int Doubled);

  private sealed class DoublingExecutor : IPythonExecutor
  {
    public string? GetInterpreterVersion() => null;

    public int MaxConcurrency => 1;

    public FlowIO<PythonStepMetadata> ValidateStep(string moduleName, string functionName) =>
      FlowIO.Pure(PythonStepMetadata.Empty);

    public FlowIO<TOutput> Invoke<TInput, TOutput>(
      string moduleName,
      string functionName,
      TInput input
    ) => FlowIO.Lift(() => (TOutput)(object)new LawOut(((LawIn)(object)input!).Value * 2));

    public FlowIO<Validated<PreFlightError, FlowUnit>> InvokeInspector(
      PythonServiceRegistration registration
    ) => FlowIO.Pure(Validated<PreFlightError, FlowUnit>.Pure(FlowUnit.Default));
  }

  private IItem<LawIn> _input = null!;

  protected override IStepNode<LawIn, LawOut> CreateStep()
  {
    _input = TestItems.Memory<LawIn>("python-laws-in");
    var output = TestItems.Memory<LawOut>("python-laws-out");
    return (IStepNode<LawIn, LawOut>)
      FlowBuilder
        .CreateFlow(
          "laws",
          b =>
            b.AddPythonStep<LawIn, LawOut>(
              label: "Double",
              module: "laws",
              function: "double",
              input: _input,
              output: output,
              executor: new DoublingExecutor()
            )
        )
        .Steps.Single();
  }

  protected override LawIn SampleInput => new(21);

  protected override async Task PrepareInputs(IStepNode step) => await Ok(_input.Save(SampleInput));
}
