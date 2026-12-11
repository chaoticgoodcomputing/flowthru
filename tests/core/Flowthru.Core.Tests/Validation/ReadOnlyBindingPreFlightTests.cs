using Flowthru.Core.Tests.Catalog;
using Flowthru.Data.Catalog;
using Flowthru.Data.Storage;
using Flowthru.Flow;
using Flowthru.Hosting;
using Flowthru.Prelude;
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
  public async Task AStepThatOnlyReadsAReadOnlyItem_Passes()
  {
    var (result, catalog) = await Run(c =>
      FlowBuilder.CreateFlow("main", p => p.AddStep<int, int>("copy", x => x, c.Active, c.Copy))
    );

    Assert.That(result.IsSuccess, Is.True, () => result.ToString());
    Assert.That(await catalog.Copy.Load().Run(), Is.EqualTo(new EffResult<int>.Success(7)));
  }

  [Test]
  public async Task ABulkTransferIntoAReadOnlyItem_FailsHermeticPreFlight()
  {
    var (result, _) = await Run(c =>
      FlowBuilder.CreateFlow("main", p => p.AddBulkTransfer(c.Rows, c.ActiveRows))
    );

    var errors = result
      .StepResults.OfType<StepResult.Failed>()
      .Select(f => ((RuntimeError.PreFlightFailed)f.Error).Cause)
      .OfType<PreFlightError.ReadOnlyItemWritten>()
      .Select(e => (e.ItemId, e.StepLabel))
      .ToArray();
    Assert.That(errors, Is.EqualTo(new[] { ("ActiveRows", "BulkTransfer_Rows_to_ActiveRows") }));
  }

  /// <summary>A binding over memory whose Catalog Developer made it read-only.</summary>
  private sealed record ReadOnlyBinding<T>(string Why, T Value) : IBinding<T>
    where T : notnull
  {
    public string Format => "read-only";

    public IReadOnlyDictionary<string, string> Values { get; } = new Dictionary<string, string>();

    public BindingTraits Traits => new() { ReadOnlyReason = Why };

    public IBinding<T> WithValues(IReadOnlyDictionary<string, string> values) => this;

    public IStorageAdapter<T> CreateAdapter(BindingContext context)
    {
      var memory = new MemoryStorageAdapter<T>();
      memory.Save(Value).Run().GetAwaiter().GetResult();
      return memory;
    }
  }
}
