using Flowthru.Core.Tests.Catalog;
using Flowthru.Data.Catalog;
using Flowthru.Data.Storage;
using Flowthru.Flow;
using Flowthru.Hosting;
using Flowthru.Prelude;
using Flowthru.Validation.PreFlight;
using Flowthru.Validation.Runtime;
using Microsoft.Extensions.DependencyInjection;
using static Flowthru.Core.Tests.Catalog.Stage;

namespace Flowthru.Core.Tests.Validation;

/// <summary>
/// <c>.Constrain</c> is a requirement on the binding, checked at
/// hermetic pre-flight against the selected environment's binding. A binding
/// that can't meet it, or a flow that does what it forbids, fails pre-flight
/// before any step runs.
/// </summary>
[TestFixture]
[Category("Validation")]
public class ConstraintPreFlightTests
{
  private static readonly ExecutionOptions Hermetic =
    new() { ValidationDepth = ValidationDepth.Hermetic };

  /// <summary>
  /// <c>Archive</c> must be persistent: Development binds it in memory, which
  /// isn't, and Staging binds it to persistent storage, which is.
  /// </summary>
  public sealed class ArchiveCatalog : CatalogAbstract<Stage>
  {
    public IItem<int> Seed => Declare(Item.Of<int>("Seed").Bind(b => b.Literal(21)));

    public IItem<int> Archive =>
      Declare(
        Item.Of<int>("Archive")
          .Constrain(t => t with { IsPersistent = true })
          .Bind(
            (env, b) =>
              env switch
              {
                Development => b.Memory(),
                Staging => new PersistentBinding<int>(),
              }
          )
      );
  }

  private static async Task<(FlowResult Result, ArchiveCatalog Catalog)> RunArchiveIn(
    string environment
  )
  {
    var services = new ServiceCollection();
    services.AddFlowthru(b =>
    {
      b.RegisterCatalog<ArchiveCatalog>().SelectEnvironment(environment);
      b.RegisterFlow<ArchiveCatalog>(
        "main",
        c =>
          FlowBuilder.CreateFlow(
            "main",
            p => p.AddStep<int, int>("archive", x => x, c.Seed, c.Archive)
          )
      );
    });
    var sp = services.BuildServiceProvider();
    var result = await sp.GetRequiredService<IFlowthruService>().RunAsync("main", Hermetic);
    return (result, sp.GetRequiredService<ArchiveCatalog>());
  }

  [Test]
  public async Task ABindingThatCannotMeetTheConstraint_FailsHermeticPreFlight()
  {
    var (result, catalog) = await RunArchiveIn("Development");

    Assert.That(result.IsSuccess, Is.False);
    var error = (PreFlightError.ConstraintUnsatisfied)
      (
        (RuntimeError.PreFlightFailed)result.StepResults.OfType<StepResult.Failed>().Single().Error
      ).Cause;
    Assert.That(error.ItemId, Is.EqualTo("Archive"));
    Assert.That(error.Trait, Is.EqualTo(nameof(StorageTraits.IsPersistent)));
    Assert.That(error.Message, Does.Contain("Archive").And.Contain("IsPersistent"));
    Assert.That(await catalog.Archive.Exists().Run(), Is.EqualTo(Success(false)));
  }

  [Test]
  public async Task ABindingThatMeetsTheConstraint_PassesInItsEnvironment()
  {
    var (result, catalog) = await RunArchiveIn("Staging");

    Assert.That(result.IsSuccess, Is.True, () => result.ToString());
    Assert.That(await catalog.Archive.Load().Run(), Is.EqualTo(new EffResult<int>.Success(21)));
  }

  /// <summary>A flow that writes a read-only item and reads an unreadable one.</summary>
  public sealed class ForbiddenUseCatalog : CatalogAbstract
  {
    public IItem<int> Seed =>
      Declare(
        Item.Of<int>("Seed").Constrain(t => t with { CanRead = false }).Bind(b => b.Literal(1))
      );

    public IItem<int> Raw =>
      Declare(
        Item.Of<int>("Raw").Constrain(t => t with { CanWrite = false }).Bind(b => b.Memory())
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
        c => FlowBuilder.CreateFlow("main", p => p.AddStep<int, int>("copy", x => x, c.Seed, c.Raw))
      );
    });
    await using var sp = services.BuildServiceProvider();

    var result = await sp.GetRequiredService<IFlowthruService>().RunAsync("main", Hermetic);

    var errors = result
      .StepResults.OfType<StepResult.Failed>()
      .Select(f => ((RuntimeError.PreFlightFailed)f.Error).Cause)
      .Cast<PreFlightError.ConstraintUnsatisfied>()
      .Select(e => (e.ItemId, e.Trait))
      .ToArray();
    Assert.That(
      errors,
      Is.EquivalentTo(
        new[] { ("Seed", nameof(StorageTraits.CanRead)), ("Raw", nameof(StorageTraits.CanWrite)) }
      )
    );
  }

  /// <summary>
  /// <c>Ledger</c> asks for eight concurrent writers of a store that takes
  /// one, as SQLite does.
  /// </summary>
  public sealed class SingleWriterCatalog : CatalogAbstract
  {
    public IItem<int> Seed => Declare(Item.Of<int>("Seed").Bind(b => b.Literal(1)));

    public IItem<int> Ledger =>
      Declare(
        Item.Of<int>("Ledger")
          .Constrain(t => t with { WriteCapacity = 8 })
          .Bind(_ => new PersistentBinding<int> { WriteCapacity = 1 })
      );
  }

  [Test]
  public async Task AConstraintThatRaisesACapacity_FailsHermeticPreFlight()
  {
    var services = new ServiceCollection();
    services.AddFlowthru(b =>
    {
      b.RegisterCatalog(_ => new SingleWriterCatalog());
      b.RegisterFlow<SingleWriterCatalog>(
        "main",
        c =>
          FlowBuilder.CreateFlow("main", p => p.AddStep<int, int>("copy", x => x, c.Seed, c.Ledger))
      );
    });
    await using var sp = services.BuildServiceProvider();

    var result = await sp.GetRequiredService<IFlowthruService>().RunAsync("main", Hermetic);

    var error = (PreFlightError.ConstraintUnsatisfied)
      (
        (RuntimeError.PreFlightFailed)result.StepResults.OfType<StepResult.Failed>().Single().Error
      ).Cause;
    Assert.That(error.ItemId, Is.EqualTo("Ledger"));
    Assert.That(error.Trait, Is.EqualTo(nameof(StorageTraits.WriteCapacity)));
  }

  private static EffResult<bool> Success(bool value) => new EffResult<bool>.Success(value);

  /// <summary>Storage that claims to survive across runs, backed by memory.</summary>
  private sealed record PersistentBinding<T> : IBinding<T>
    where T : notnull
  {
    public IReadOnlyList<global::Flowthru.Data.Quality.ResourceCheck> ResourceChecks => [];
    public IReadOnlyList<global::Flowthru.Validation.Runtime.ServiceDependency> ServiceDependencies =>
      [];
    public global::Flowthru.Data.Quality.StructuralChecks<T> StructuralChecks =>
      global::Flowthru.Data.Quality.StructuralChecks<T>.Standard;
    public global::Flowthru.Data.Catalog.BindingTraits Traits =>
      global::Flowthru.Data.Catalog.BindingTraits.Default;

    public string Format => "persistent";

    public IReadOnlyDictionary<string, string> Values { get; } = new Dictionary<string, string>();

    public IBinding<T> WithValues(IReadOnlyDictionary<string, string> values) => this;

    public int WriteCapacity { get; init; } = int.MaxValue;

    public IStorageAdapter<T> CreateAdapter(BindingContext context) =>
      new PersistentAdapter<T>(new MemoryStorageAdapter<T>(), WriteCapacity);
  }

  private sealed class PersistentAdapter<T>(MemoryStorageAdapter<T> inner, int writeCapacity)
    : IStorageAdapter<T>
  {
    public StorageTraits Traits { get; } = new() { WriteCapacity = writeCapacity };

    public FlowIO<T> Load() => inner.Load();

    public FlowIO<FlowUnit> Save(T data) => inner.Save(data);

    public FlowIO<bool> Exists() => inner.Exists();

    public FlowIO<ValidationResult> ProbeSample(int sampleSize) => inner.ProbeSample(sampleSize);

    public FlowIO<ValidationResult> ProbeAllRows() => inner.ProbeAllRows();

    public FlowIO<ValidationResult> ProbeWriteTarget() => inner.ProbeWriteTarget();
  }
}
