using Flowthru.Data.Catalog;
using Flowthru.Prelude;
using Flowthru.Step;
using Flowthru.Tests.Kits;
using Flowthru.Tests.Kits.Catalog;
using Flowthru.Tests.Kits.Step;

namespace Flowthru.Core.Tests.Step;

/// <summary>
/// Concrete <see cref="IStepNodeLaws{TIn, TOut}"/> subclass that
/// binds the standard <see cref="Step{TIn, TOut}"/> implementation to
/// a trivial transform — proves the kit runs and the reference step
/// type satisfies the laws.
/// </summary>
[LawsSubject(typeof(Step<,>))]
[TestFixture]
public class StepStandardImplLawsTests : IStepNodeLaws<int, int>
{
  protected override int SampleInput => 5;

  protected override async Task PrepareInputs(IStepNode step) =>
    await Ok(((IItem<int>)step.Inputs[0]).Save(SampleInput));

  protected override IStepNode<int, int> CreateStep()
  {
    var input = TestItems.Memory<int>("law-input");
    var output = TestItems.Memory<int>("law-output");
    return new Step<int, int>(
      label: "double",
      transform: x => FlowIO.Pure(x * 2),
      inputs: new IItem[] { input },
      outputs: new IItem[] { output },
      loadInputs: _ => input.Load(),
      saveOutputs: (_, result) => output.Save(result)
    );
  }
}
