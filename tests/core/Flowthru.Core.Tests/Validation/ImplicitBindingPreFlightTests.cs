using Flowthru.Core.Tests.Catalog;
using Flowthru.Data.Catalog;
using Flowthru.Flow;
using Flowthru.Hosting;
using Flowthru.Validation.PreFlight;
using Flowthru.Validation.Runtime;
using Microsoft.Extensions.DependencyInjection;

namespace Flowthru.Core.Tests.Validation;

/// <summary>
/// ADR 0011: an item with no <c>.Bind</c> gets an in-memory binding only as
/// an intermediate, written and read within the run. An implicitly bound item
/// the run reads but no step in it writes would always be empty, so hermetic
/// pre-flight fails it with <see cref="PreFlightError.BindingFailed"/> (FT3011)
/// and no step runs.
/// </summary>
[TestFixture]
[Category("Validation")]
public class ImplicitBindingPreFlightTests
{
  private static readonly ExecutionOptions Hermetic =
    new() { ValidationDepth = ValidationDepth.Hermetic };

  public sealed class IntermediateCatalog : CatalogAbstract
  {
    public IItem<int> Seed => Declare(Item.Of<int>("Seed"));

    public IItem<int> Literal => Declare(Item.Of<int>("Literal").Bind(b => b.Literal(1)));

    public IItem<int> Explicit => Declare(Item.Of<int>("Explicit").Bind(b => b.Memory()));

    public IItem<int> Middle => Declare(Item.Of<int>("Middle"));

    public IItem<int> Result => Declare(Item.Of<int>("Result").Bind(b => b.Memory()));
  }

  private static async Task<(FlowResult Result, List<string> Ran)> Run(
    Func<IntermediateCatalog, Action<string>, BuiltFlow> flow,
    Func<IntermediateCatalog, Task>? seed = null
  )
  {
    var ran = new List<string>();
    var services = new ServiceCollection();
    services.AddFlowthru(b =>
    {
      b.RegisterCatalog<IntermediateCatalog>();
      b.RegisterFlow<IntermediateCatalog>("main", c => flow(c, ran.Add));
    });
    var provider = services.BuildServiceProvider();
    if (seed is not null)
      await seed(provider.GetRequiredService<IntermediateCatalog>());
    var result = await provider.GetRequiredService<IFlowthruService>().RunAsync("main", Hermetic);
    return (result, ran);
  }

  private static BuiltFlow OneStep(IItem<int> input, IItem<int> output, Action<string> ran) =>
    FlowBuilder.CreateFlow(
      "main",
      p =>
        p.AddStep<int, int>(
          "read",
          x =>
          {
            ran("read");
            return x + 1;
          },
          input,
          output
        )
    );

  [Test]
  public async Task AnImplicitlyBoundItemNoStepWrites_FailsHermeticPreFlight_AndNoStepRuns()
  {
    var (result, ran) = await Run((c, ran) => OneStep(c.Seed, c.Result, ran));

    Assert.That(result.IsSuccess, Is.False);
    var failed = result.StepResults.OfType<StepResult.Failed>().Single();
    var error = (PreFlightError.BindingFailed)((RuntimeError.PreFlightFailed)failed.Error).Cause;
    Assert.That(error.ItemId, Is.EqualTo("Seed"));
    Assert.That(error.Message, Does.Contain(".Bind").And.Contain("no step"));
    Assert.That(ran, Is.Empty);
  }

  [Test]
  public async Task AnImplicitlyBoundItemAStepWrites_Runs()
  {
    var (result, ran) = await Run(
      (c, ran) =>
        FlowBuilder.CreateFlow(
          "main",
          p =>
          {
            p.AddStep<int, int>(
              "produce",
              x =>
              {
                ran("produce");
                return x + 1;
              },
              c.Literal,
              c.Middle
            );
            p.AddStep<int, int>(
              "consume",
              x =>
              {
                ran("consume");
                return x * 2;
              },
              c.Middle,
              c.Result
            );
          }
        )
    );

    Assert.That(result.IsSuccess, Is.True, () => result.ToString());
    Assert.That(ran, Is.EqualTo(new[] { "produce", "consume" }));
  }

  [Test]
  public async Task AnExplicitMemoryBinding_IsTheAuthorsChoice_AndRuns()
  {
    var (result, ran) = await Run(
      (c, ran) => OneStep(c.Explicit, c.Result, ran),
      seed: async c => await c.Explicit.Save(41).Run()
    );

    Assert.That(result.IsSuccess, Is.True, () => result.ToString());
    Assert.That(ran, Is.EqualTo(new[] { "read" }));
  }
}
