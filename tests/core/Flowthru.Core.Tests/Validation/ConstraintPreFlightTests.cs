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
/// An item's restrictions are checked at hermetic pre-flight against what the
/// flow does with it: a step that writes a <c>.ReadOnly()</c> item or reads a
/// <c>.WriteOnly()</c> one fails before any step runs. The check reads the
/// declaration only; it never consults the adapter. (The analyzers catch the
/// same mistakes at build time where they can read the declaration.)
/// </summary>
[TestFixture]
[Category("Validation")]
public class ConstraintPreFlightTests
{
  private static readonly ExecutionOptions Hermetic =
    new() { ValidationDepth = ValidationDepth.Hermetic };

  /// <summary>A flow that writes a read-only item and reads a write-only one.</summary>
  public sealed class ForbiddenUseCatalog : CatalogAbstract
  {
    public IItem<int> Seed =>
      Declare(
        Item.Of<int>("Seed").WriteOnly().Bind(b => b.Literal(1))
      );

    public IItem<int> Raw =>
      Declare(
        Item.Of<int>("Raw").ReadOnly().Bind(b => b.Memory())
      );
  }

  [Test]
  public async Task AFlowThatDoesWhatTheConstraintForbids_FailsHermeticPreFlight()
  {
    var services = new ServiceCollection();
    services.AddFlowthru(b =>
    {
      b.RegisterCatalog(_ => new ForbiddenUseCatalog());
      b.RegisterFlow<ForbiddenUseCatalog>(
        "main",
        c =>
          FlowBuilder.CreateFlow(
            "main",
            p =>
              // FT1415 and FT1102 flag this at build time; pre-flight catches
              // the flows the analyzers can't see.
#pragma warning disable FT1415, FT1102
              p.AddStep<int, int>("copy", x => x, c.Seed, c.Raw)
#pragma warning restore FT1415, FT1102
          )
      );
    });
    await using var sp = services.BuildServiceProvider();

    var result = await sp.GetRequiredService<IFlowthruService>().RunAsync("main", Hermetic);

    var errors = result
      .StepResults.OfType<StepResult.Failed>()
      .Select(f => ((RuntimeError.PreFlightFailed)f.Error).Cause)
      .Cast<PreFlightError.ConstraintUnsatisfied>()
      .Select(e => (e.ItemId, e.Constraint))
      .ToArray();
    Assert.That(
      errors,
      Is.EquivalentTo(
        new[]
        {
          ("Seed", nameof(ItemConstraints.WriteOnly)),
          ("Raw", nameof(ItemConstraints.ReadOnly)),
        }
      )
    );
  }

  /// <summary>
  /// <c>Ledger</c> is read-only and its adapter's traits can't be read: the
  /// constraint check must decide from the declaration alone.
  /// </summary>
  public sealed class OpaqueAdapterCatalog : CatalogAbstract
  {
    public IItem<int> Seed => Declare(Item.Of<int>("Seed").Bind(b => b.Literal(1)));

    public IItem<int> Ledger =>
      Declare(Item.Of<int>("Ledger").ReadOnly().Bind(_ => new OpaqueBinding<int>()));

    public IItem<int> Copy =>
      Declare(Item.Of<int>("Copy").Bind(_ => new OpaqueBinding<int>()));
  }

  [Test]
  public void TheConstraintCheck_DecidesFromTheDeclaration_WithoutTheAdaptersTraits()
  {
    var catalog = new OpaqueAdapterCatalog();
    var flow = FlowBuilder.CreateFlow(
      "main",
      p =>
#pragma warning disable FT1102 // the pre-flight backstop is what's under test
        p.AddStep<int, int>("write", x => x, catalog.Seed, catalog.Ledger)
#pragma warning restore FT1102
          .AddStep<int, int>("copy", x => x, catalog.Seed, catalog.Copy)
    );

    var errors = ConstraintPreFlight
      .Check(flow)
      .OfType<Validated<PreFlightError, FlowUnit>.Invalid>()
      .SelectMany(i => i.Errors)
      .ToArray();

    var error = (PreFlightError.ConstraintUnsatisfied)errors.Single();
    Assert.That(error.ItemId, Is.EqualTo("Ledger"));
    Assert.That(error.Constraint, Is.EqualTo(nameof(ItemConstraints.ReadOnly)));
    Assert.That(error.Message, Does.Contain("step 'write' writes it"));
  }

  /// <summary>A binding whose adapter's traits throw when read.</summary>
  private sealed record OpaqueBinding<T> : IBinding<T>
    where T : notnull
  {
    public IReadOnlyList<global::Flowthru.Data.Quality.ResourceCheck> ResourceChecks => [];
    public IReadOnlyList<global::Flowthru.Validation.Runtime.ServiceDependency> ServiceDependencies =>
      [];
    public global::Flowthru.Data.Quality.StructuralChecks<T> StructuralChecks =>
      global::Flowthru.Data.Quality.StructuralChecks<T>.Standard;
    public global::Flowthru.Data.Catalog.BindingTraits Traits =>
      global::Flowthru.Data.Catalog.BindingTraits.Default;

    public string Format => "opaque";

    public IReadOnlyDictionary<string, string> Values { get; } = new Dictionary<string, string>();

    public IBinding<T> WithValues(IReadOnlyDictionary<string, string> values) => this;

    public IStorageAdapter<T> CreateAdapter(BindingContext context) =>
      new OpaqueAdapter<T>(new MemoryStorageAdapter<T>());
  }

  private sealed class OpaqueAdapter<T>(MemoryStorageAdapter<T> inner) : IStorageAdapter<T>
  {
    public StorageTraits Traits =>
      throw new InvalidOperationException("The constraint check read the adapter's traits.");

    public FlowIO<T> Load() => inner.Load();

    public FlowIO<FlowUnit> Save(T data) => inner.Save(data);

    public FlowIO<bool> Exists() => inner.Exists();

    public FlowIO<ValidationResult> ProbeSample(int sampleSize) => inner.ProbeSample(sampleSize);

    public FlowIO<ValidationResult> ProbeAllRows() => inner.ProbeAllRows();

    public FlowIO<ValidationResult> ProbeWriteTarget() => inner.ProbeWriteTarget();
  }
}
