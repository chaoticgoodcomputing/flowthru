using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;
using Flowthru.Data.Storage;
using Flowthru.Prelude;
using Flowthru.Tests.Kits.Catalog;
using Flowthru.Validation.Runtime;

namespace Flowthru.Core.Tests.Catalog;

/// <summary>
/// <c>.Constrain(t =&gt; t with { … })</c> is part of the item's
/// builder chain and records a trait requirement on the anchor. The
/// requirement survives every other chain method, in any order.
/// </summary>
[TestFixture]
[Category("Catalog")]
public class ConstrainOnAnchorTests
{
  public sealed record Company(string Id, decimal Rating);

  private static readonly StorageTraits Baseline = new();

  [Test]
  public void Constrain_RecordsTheRequirementOnTheAnchor()
  {
    var anchor = Item.Of<IEnumerable<Company>>("Companies")
      .Constrain(t => t with { CanWrite = false });

    Assert.That(anchor.Constraints.IsEmpty, Is.False);
    Assert.That(anchor.Constraints.Apply(Baseline).CanWrite, Is.False);
    Assert.That(anchor.Constraints.Apply(Baseline).CanRead, Is.True);
  }

  [Test]
  public void AnAnchorWithNoConstrain_HasNoConstraints()
  {
    var anchor = Item.Of<IEnumerable<Company>>("Companies").Bind(b => b.Memory());

    Assert.That(anchor.Constraints.IsEmpty, Is.True);
    Assert.That(anchor.Constraints.Apply(Baseline), Is.EqualTo(Baseline));
  }

  [Test]
  public void SuccessiveConstrains_Compose()
  {
    var anchor = Item.Of<IEnumerable<Company>>("Companies")
      .Constrain(t => t with { CanWrite = false })
      .Constrain(t => t with { WriteCapacity = 1 });

    var traits = anchor.Constraints.Apply(Baseline);
    Assert.That(traits.CanWrite, Is.False);
    Assert.That(traits.WriteCapacity, Is.EqualTo(1));
  }

  [Test]
  public void Constraints_SurviveALaterBind_AndChecks()
  {
    var anchor = Item.Of<IEnumerable<Company>>("Companies")
      .Constrain(t => t with { CanWrite = false })
      .CheckEach(condition: c => c.Rating >= 0m, label: "rating should not be negative")
      .Bind(b => b.Memory())
      .Check(condition: r => r.RowCount().MustBeGreaterThan(0), label: "should not be empty");

    Assert.That(anchor.Constraints.Apply(Baseline).CanWrite, Is.False);
    Assert.That(anchor.Checks, Has.Count.EqualTo(2));
    Assert.That(anchor.Binding, Is.Not.Null);
  }

  [Test]
  public void ChecksAndBinding_SurviveALaterConstrain()
  {
    var anchor = Item.Of<IEnumerable<Company>>("Companies")
      .Bind(b => b.Memory())
      .CheckEach(condition: c => c.Rating >= 0m, label: "rating should not be negative")
      .Constrain(t => t with { CanWrite = false });

    Assert.That(anchor.Constraints.Apply(Baseline).CanWrite, Is.False);
    Assert.That(anchor.Checks, Has.Count.EqualTo(1));
    Assert.That(anchor.Binding, Is.Not.Null);
  }

  public sealed class StageCatalog : CatalogAbstract<Stage>
  {
    public ItemAnchor<IEnumerable<Company>, Stage> ConstrainedThenBound =>
      Item.Of<IEnumerable<Company>>("Companies")
        .Constrain(t => t with { CanWrite = false })
        .CheckEach(condition: c => c.Rating >= 0m, label: "rating should not be negative")
        .Bind(
          (env, b) =>
            env switch
            {
              Stage.Development => b.Memory(),
              Stage.Staging => b.Memory(),
            }
        );

    public ItemAnchor<IEnumerable<Company>, Stage> BoundThenConstrained =>
      Item.Of<IEnumerable<Company>>("Companies")
        .Bind(
          (env, b) =>
            env switch
            {
              Stage.Development => b.Memory(),
              Stage.Staging => b.Memory(),
            }
        )
        .Constrain(t => t with { CanWrite = false });
  }

  [Test]
  public void Constraints_SurviveALaterPerEnvironmentBind()
  {
    var anchor = new StageCatalog().ConstrainedThenBound;

    Assert.That(anchor.Constraints.Apply(Baseline).CanWrite, Is.False);
    Assert.That(anchor.Checks, Has.Count.EqualTo(1));
    Assert.That(anchor.BindsPerEnvironment, Is.True);
  }

  [Test]
  public void APerEnvironmentBinding_SurvivesALaterConstrain()
  {
    var anchor = new StageCatalog().BoundThenConstrained;

    Assert.That(anchor.Constraints.Apply(Baseline).CanWrite, Is.False);
    Assert.That(anchor.BindsPerEnvironment, Is.True);
  }

  [Test]
  public void Constrain_LeavesTheOriginalAnchorUnchanged()
  {
    var bare = Item.Of<IEnumerable<Company>>("Companies");
    _ = bare.Constrain(t => t with { CanWrite = false });

    Assert.That(bare.Constraints.IsEmpty, Is.True);
  }

  [Test]
  public void Unsatisfied_NamesTheTraitsABindingCannotMeet()
  {
    var constraints = Item.Of<IEnumerable<Company>>("Companies")
      .Constrain(t => t with { IsPersistent = true, CanWrite = false })
      .Constraints;

    Assert.That(
      constraints.Unsatisfied(new StorageTraits { IsPersistent = false }),
      Is.EqualTo(new[] { nameof(StorageTraits.IsPersistent) })
    );
    Assert.That(constraints.Unsatisfied(Baseline), Is.Empty);
  }

  // ── Runtime: the constrained traits govern the declared item ─────────

  public sealed class ReadOnlyCatalog : CatalogAbstract
  {
    public IItem<int> Seed =>
      Declare(
        Item.Of<int>("Seed").Constrain(t => t with { CanWrite = false }).Bind(b => b.Literal(7))
      );
  }

  [Test]
  public async Task AWriteToACanWriteFalseItem_IsRefused()
  {
    var item = new ReadOnlyCatalog().Seed;

    var result = await item.Save(99).Run();

    var failure = (EffResult<FlowUnit>.Failure)result;
    var violated = (RuntimeError.ConstraintViolated)failure.Error;
    Assert.That(violated.ItemLabel, Is.EqualTo("Seed"));
    Assert.That(violated.Operation, Is.EqualTo("Save"));
    Assert.That(violated.TraitName, Is.EqualTo(nameof(StorageTraits.CanWrite)));
    Assert.That(await item.Load().Run(), Is.EqualTo(new EffResult<int>.Success(7)));
  }

  public sealed class WriteOnlyCatalog : CatalogAbstract
  {
    public IItem<int> Sink =>
      Declare(
        Item.Of<int>("Sink").Constrain(t => t with { CanRead = false }).Bind(b => b.Memory())
      );
  }

  [Test]
  public async Task ALoadFromACanReadFalseItem_IsRefused()
  {
    var item = new WriteOnlyCatalog().Sink;

    Assert.That(await item.Save(3).Run(), Is.InstanceOf<EffResult<FlowUnit>.Success>());
    var failure = (EffResult<int>.Failure)await item.Load().Run();
    var violated = (RuntimeError.ConstraintViolated)failure.Error;
    Assert.That(violated.Operation, Is.EqualTo("Load"));
    Assert.That(violated.TraitName, Is.EqualTo(nameof(StorageTraits.CanRead)));
  }

  public sealed class BulkCatalog : CatalogAbstract
  {
    public IItem<IEnumerable<Company>> Writable =>
      Declare(Item.Of<IEnumerable<Company>>("Writable").Bind(_ => new BulkBinding()));

    public IItem<IEnumerable<Company>> ReadOnly =>
      Declare(
        Item.Of<IEnumerable<Company>>("ReadOnly")
          .Constrain(t => t with { CanWrite = false })
          .Bind(_ => new BulkBinding())
      );
  }

  [Test]
  public void ACanWriteFalseItem_WithholdsItsBulkAndStreamingWritePaths()
  {
    var catalog = new BulkCatalog();

    Assert.That(catalog.Writable.TryGetBulkImport(), Is.Not.Null);
    Assert.That(
      Flowthru.Flow.BulkTransferNegotiation.ResolveStreamingSink(catalog.Writable),
      Is.Not.Null
    );
    Assert.That(catalog.ReadOnly.TryGetBulkImport(), Is.Null);
    Assert.That(
      Flowthru.Flow.BulkTransferNegotiation.ResolveStreamingSink(catalog.ReadOnly),
      Is.Null
    );
  }

  [Test]
  public void AnUnconstrainedItemOverAReadOnlyImporter_WithholdsItsBulkImport()
  {
    var item = TestItems.Over<IEnumerable<Company>>(
      "ReadOnlyStore",
      new BulkAdapter(canWrite: false)
    );

    Assert.That(item.TryGetBulkImport(), Is.Null);
  }

  private sealed record BulkBinding : IBinding<IEnumerable<Company>>
  {
    public IReadOnlyList<global::Flowthru.Data.Quality.ResourceCheck> ResourceChecks => [];
    public IReadOnlyList<global::Flowthru.Validation.Runtime.ServiceDependency> ServiceDependencies =>
      [];
    public global::Flowthru.Data.Quality.StructuralChecks<
      IEnumerable<ConstrainOnAnchorTests.Company>
    > StructuralChecks =>
      global::Flowthru
        .Data
        .Quality
        .StructuralChecks<IEnumerable<ConstrainOnAnchorTests.Company>>
        .Standard;
    public global::Flowthru.Data.Catalog.BindingTraits Traits =>
      global::Flowthru.Data.Catalog.BindingTraits.Default;

    public string Format => "bulk";

    public IReadOnlyDictionary<string, string> Values { get; } = new Dictionary<string, string>();

    public IBinding<IEnumerable<Company>> WithValues(IReadOnlyDictionary<string, string> values) =>
      this;

    public IStorageAdapter<IEnumerable<Company>> CreateAdapter(BindingContext context) =>
      new BulkAdapter();
  }

  private sealed class BulkAdapter(bool canWrite = true)
    : IStorageAdapter<IEnumerable<Company>>,
      ISupportsBulkImport,
      ISupportsStreamingSink<Company>
  {
    private readonly MemoryStorageAdapter<IEnumerable<Company>> _inner = new();

    public StorageTraits Traits => _inner.Traits with { CanWrite = canWrite };

    public FlowIO<IEnumerable<Company>> Load() => _inner.Load();

    public FlowIO<FlowUnit> Save(IEnumerable<Company> data) => _inner.Save(data);

    public FlowIO<bool> Exists() => _inner.Exists();

    public FlowIO<ValidationResult> ProbeSample(int sampleSize) => _inner.ProbeSample(sampleSize);

    public FlowIO<ValidationResult> ProbeAllRows() => _inner.ProbeAllRows();

    public FlowIO<ValidationResult> ProbeWriteTarget() => _inner.ProbeWriteTarget();

    public string BulkProvider => "test";

    public string BulkWireFormat => "test";

    public FlowIO<BulkImportChannel> OpenBulkImport() => throw new NotSupportedException();

    public IFlowSink<Company> OpenStreamingSink() => throw new NotSupportedException();
  }

  [Test]
  public void ADeclaredConstrainedItem_KeepsItsIdentityAndChecks()
  {
    var catalog = new CheckedReadOnlyCatalog();

    Assert.That(catalog.Seed, Is.SameAs(catalog.Seed));
    Assert.That(catalog.Seed, Is.InstanceOf<ICheckedItem>());
    Assert.That(((ICheckedItem)catalog.Seed).HasChecks, Is.True);
  }

  public sealed class CheckedReadOnlyCatalog : CatalogAbstract
  {
    public IItem<int> Seed =>
      Declare(
        Item.Of<int>("Seed")
          .Check(condition: n => n > 0, label: "seed should be positive")
          .Constrain(t => t with { CanWrite = false })
          .Bind(b => b.Literal(7))
      );
  }

  // ── Scheduler: constrained capacity reaches the conflict gate ────────

  public sealed class CappedCatalog : CatalogAbstract
  {
    public IItem<int> Unconstrained =>
      Declare(Item.Of<int>("Unconstrained").Bind(_ => new CapacityBinding()));

    public IItem<int> SingleWriter =>
      Declare(
        Item.Of<int>("SingleWriter")
          .Constrain(t => t with { WriteCapacity = 1, ReadCapacity = 3 })
          .Bind(_ => new CapacityBinding())
      );
  }

  [Test]
  public void AnUnconstrainedItem_ReportsItsBindingsCapacity()
  {
    var dependency = new CappedCatalog().Unconstrained.ServiceDependencies.Single();

    var capped = (CappedDependency)((ServiceDependency.External)dependency).Cause;
    Assert.That(capped.WriteCapacity, Is.EqualTo(8));
    Assert.That(capped.ReadCapacity, Is.EqualTo(int.MaxValue));
  }

  [Test]
  public void AConstrainedCapacity_IsClampedIntoTheItemsServiceDependencies()
  {
    var dependency = new CappedCatalog().SingleWriter.ServiceDependencies.Single();

    var capped = (CappedDependency)((ServiceDependency.External)dependency).Cause;
    Assert.That(capped.WriteCapacity, Is.EqualTo(1));
    Assert.That(capped.ReadCapacity, Is.EqualTo(3));
  }

  private sealed record CappedDependency(int WriteCapacity, int ReadCapacity)
    : IExtensionServiceDependency,
      ICapacityConstrainable
  {
    public string DagId => "capped";

    public string DisplayName => "capped";

    public string Category => "test";

    public IExtensionServiceDependency ClampTo(int writeCapacity, int readCapacity) =>
      new CappedDependency(
        Math.Min(WriteCapacity, writeCapacity),
        Math.Min(ReadCapacity, readCapacity)
      );
  }

  private sealed record CapacityBinding : IBinding<int>
  {
    public IReadOnlyList<global::Flowthru.Data.Quality.ResourceCheck> ResourceChecks => [];
    public IReadOnlyList<global::Flowthru.Validation.Runtime.ServiceDependency> ServiceDependencies =>
      [];
    public global::Flowthru.Data.Quality.StructuralChecks<int> StructuralChecks =>
      global::Flowthru.Data.Quality.StructuralChecks<int>.Standard;
    public global::Flowthru.Data.Catalog.BindingTraits Traits =>
      global::Flowthru.Data.Catalog.BindingTraits.Default;

    public string Format => "capacity";

    public IReadOnlyDictionary<string, string> Values { get; } = new Dictionary<string, string>();

    public IBinding<int> WithValues(IReadOnlyDictionary<string, string> values) => this;

    public IStorageAdapter<int> CreateAdapter(BindingContext context) => new CapacityAdapter();
  }

  private sealed class CapacityAdapter : IStorageAdapter<int>, IHasServiceDependencies
  {
    private readonly MemoryStorageAdapter<int> _inner = new();

    public StorageTraits Traits => _inner.Traits with { WriteCapacity = 8 };

    public IReadOnlyList<ServiceDependency> ServiceDependencies { get; } =
      [new ServiceDependency.External(new CappedDependency(8, int.MaxValue))];

    public FlowIO<int> Load() => _inner.Load();

    public FlowIO<FlowUnit> Save(int data) => _inner.Save(data);

    public FlowIO<bool> Exists() => _inner.Exists();

    public FlowIO<ValidationResult> ProbeSample(int sampleSize) => _inner.ProbeSample(sampleSize);

    public FlowIO<ValidationResult> ProbeAllRows() => _inner.ProbeAllRows();

    public FlowIO<ValidationResult> ProbeWriteTarget() => _inner.ProbeWriteTarget();
  }
}
