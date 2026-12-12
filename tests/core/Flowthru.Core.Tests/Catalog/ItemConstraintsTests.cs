using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;
using Flowthru.Data.Storage;
using Flowthru.Prelude;
using Flowthru.Tests.Kits.Catalog;
using Flowthru.Validation.Runtime;

namespace Flowthru.Core.Tests.Catalog;

/// <summary>
/// An item's constraints (<c>.ReadOnly()</c>, <c>.WriteOnly()</c>,
/// <c>.MaxWriters(n)</c>, <c>.MaxReaders(n)</c>) are declared values on the
/// anchor. They survive every other chain method, in any order, and the
/// declared item enforces them.
/// </summary>
[TestFixture]
[Category("Catalog")]
public class ItemConstraintsTests
{
  public sealed record Company(string Id, decimal Rating);

  [Test]
  public void ReadOnly_RecordsTheConstraintOnTheAnchor()
  {
    var anchor = Item.Of<IEnumerable<Company>>("Companies").ReadOnly();

    Assert.That(anchor.Constraints.IsEmpty, Is.False);
    Assert.That(anchor.Constraints, Is.EqualTo(new ItemConstraints { ReadOnly = true }));
  }

  [Test]
  public void AnAnchorWithNoConstraint_HasNoConstraints()
  {
    var anchor = Item.Of<IEnumerable<Company>>("Companies").Bind(b => b.Memory());

    Assert.That(anchor.Constraints.IsEmpty, Is.True);
    Assert.That(anchor.Constraints, Is.EqualTo(ItemConstraints.Empty));
  }

  [Test]
  public void Constraints_Compose()
  {
    var anchor = Item.Of<IEnumerable<Company>>("Companies").ReadOnly().MaxWriters(1).MaxReaders(4);

    Assert.That(
      anchor.Constraints,
      Is.EqualTo(
        new ItemConstraints
        {
          ReadOnly = true,
          MaxWriters = 1,
          MaxReaders = 4,
        }
      )
    );
  }

  [Test]
  public void ACapacityDeclaredTwice_KeepsTheLowerCeiling()
  {
    var anchor = Item.Of<int>("Ledger").MaxWriters(2).MaxWriters(8).MaxReaders(3).MaxReaders(1);

    Assert.That(anchor.Constraints.MaxWriters, Is.EqualTo(2));
    Assert.That(anchor.Constraints.MaxReaders, Is.EqualTo(1));
  }

  [TestCase(0)]
  [TestCase(-1)]
  public void ACapacityBelowOne_Throws(int capacity)
  {
    Assert.Throws<ArgumentOutOfRangeException>(() => Item.Of<int>("Ledger").MaxWriters(capacity));
    Assert.Throws<ArgumentOutOfRangeException>(() => Item.Of<int>("Ledger").MaxReaders(capacity));
  }

  [Test]
  public void ReadOnlyAndWriteOnlyTogether_Throw()
  {
    var ex = Assert.Throws<InvalidOperationException>(
      () => Item.Of<int>("Nowhere").ReadOnly().WriteOnly()
    );
    Assert.That(
      ex!.Message,
      Does.Contain("Nowhere").And.Contain("ReadOnly").And.Contain("WriteOnly")
    );
    Assert.Throws<InvalidOperationException>(() => Item.Of<int>("Nowhere").WriteOnly().ReadOnly());
  }

  [Test]
  public void Constraints_SurviveALaterBind_AndChecks()
  {
    var anchor = Item.Of<IEnumerable<Company>>("Companies")
      .ReadOnly()
      .CheckEach(condition: c => c.Rating >= 0m, label: "rating should not be negative")
      .Bind(b => b.Memory())
      .Check(condition: r => r.RowCount().MustBeGreaterThan(0), label: "should not be empty");

    Assert.That(anchor.Constraints.ReadOnly, Is.True);
    Assert.That(anchor.Checks, Has.Count.EqualTo(2));
    Assert.That(anchor.Binding, Is.Not.Null);
  }

  [Test]
  public void ChecksAndBinding_SurviveALaterConstraint()
  {
    var anchor = Item.Of<IEnumerable<Company>>("Companies")
      .Bind(b => b.Memory())
      .CheckEach(condition: c => c.Rating >= 0m, label: "rating should not be negative")
      .ReadOnly();

    Assert.That(anchor.Constraints.ReadOnly, Is.True);
    Assert.That(anchor.Checks, Has.Count.EqualTo(1));
    Assert.That(anchor.Binding, Is.Not.Null);
  }

  [Test]
  public void Constraints_SurviveAnOptIn()
  {
    var anchor = Item.Of<string>("Notes")
      .MaxReaders(2)
      .Persistent()
      .ReadOnly()
      .Bind(b => b.Text().OnLocal(LocalRoot.Data).At("notes.txt"));

    Assert.That(
      anchor.Constraints,
      Is.EqualTo(new ItemConstraints { ReadOnly = true, MaxReaders = 2 })
    );
  }

  [Test]
  public void Persistent_IsAnOptIn_ThatTheDeclaredItemCarries()
  {
    var anchor = Item.Of<string>("Notes")
      .Persistent()
      .Bind(b => b.Text().OnLocal(LocalRoot.Data).At("notes.txt"));

    var item = (Item<string>)TestItems.Bind(anchor);

    Assert.That(anchor.Capabilities, Is.EqualTo(new[] { ItemCapability.Persistent }));
    Assert.That(item.Capabilities.Names, Is.EqualTo(new[] { ItemCapability.Persistent }));
    Assert.That(
      anchor.Constraints.IsEmpty,
      Is.True,
      "Persistence is a capability, not a constraint."
    );
  }

  public sealed class StageCatalog : CatalogAbstract<Stage>
  {
    public ItemAnchor<IEnumerable<Company>, Stage> ConstrainedThenBound =>
      Item.Of<IEnumerable<Company>>("Companies")
        .ReadOnly()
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
        .ReadOnly();
  }

  [Test]
  public void Constraints_SurviveALaterPerEnvironmentBind()
  {
    var anchor = new StageCatalog().ConstrainedThenBound;

    Assert.That(anchor.Constraints.ReadOnly, Is.True);
    Assert.That(anchor.Checks, Has.Count.EqualTo(1));
    Assert.That(anchor.BindsPerEnvironment, Is.True);
  }

  [Test]
  public void APerEnvironmentBinding_SurvivesALaterConstraint()
  {
    var anchor = new StageCatalog().BoundThenConstrained;

    Assert.That(anchor.Constraints.ReadOnly, Is.True);
    Assert.That(anchor.BindsPerEnvironment, Is.True);
  }

  [Test]
  public void AConstraint_LeavesTheOriginalAnchorUnchanged()
  {
    var bare = Item.Of<IEnumerable<Company>>("Companies");
    _ = bare.ReadOnly();

    Assert.That(bare.Constraints.IsEmpty, Is.True);
  }

  [Test]
  public void AConstraintInsideACheckGroup_Throws()
  {
    var ex = Assert.Throws<InvalidOperationException>(
      () =>
        Item.Of<int>("Seed")
          .CheckGroup(
            at: CheckAt.BeforeRead,
            group: g => g.Check(condition: n => n > 0, label: "should be positive").ReadOnly()
          )
    );
    Assert.That(ex!.Message, Does.Contain("ReadOnly()"));
  }

  // ── Runtime: the declared item enforces its constraints ─────────────

  public sealed class ReadOnlyCatalog : CatalogAbstract
  {
    public IItem<int> Seed => Declare(Item.Of<int>("Seed").ReadOnly().Bind(b => b.Literal(7)));
  }

  [Test]
  public async Task AWriteToAReadOnlyItem_IsRefused()
  {
    var item = new ReadOnlyCatalog().Seed;

    var result = await item.Save(99).Run();

    var failure = (EffResult<FlowUnit>.Failure)result;
    var violated = (RuntimeError.ConstraintViolated)failure.Error;
    Assert.That(violated.ItemLabel, Is.EqualTo("Seed"));
    Assert.That(violated.Operation, Is.EqualTo("Save"));
    Assert.That(violated.Constraint, Is.EqualTo(nameof(ItemConstraints.ReadOnly)));
    Assert.That(await item.Load().Run(), Is.EqualTo(new EffResult<int>.Success(7)));
  }

  public sealed class WriteOnlyCatalog : CatalogAbstract
  {
    public IItem<int> Sink => Declare(Item.Of<int>("Sink").WriteOnly().Bind(b => b.Memory()));
  }

  [Test]
  public async Task ALoadFromAWriteOnlyItem_IsRefused()
  {
    var item = new WriteOnlyCatalog().Sink;

    Assert.That(await item.Save(3).Run(), Is.InstanceOf<EffResult<FlowUnit>.Success>());
    var failure = (EffResult<int>.Failure)await item.Load().Run();
    var violated = (RuntimeError.ConstraintViolated)failure.Error;
    Assert.That(violated.Operation, Is.EqualTo("Load"));
    Assert.That(violated.Constraint, Is.EqualTo(nameof(ItemConstraints.WriteOnly)));
  }

  public sealed class BulkCatalog : CatalogAbstract
  {
    // The adapter imports natively, but the item doesn't declare it.
    public IItem<IEnumerable<Company>> Writable =>
      Declare(Item.Of<IEnumerable<Company>>("Writable").Bind(_ => new BulkBinding()));
  }

  private static IItem<IEnumerable<Company>> Importable(
    string label,
    BulkAdapter adapter,
    bool readOnly = false
  ) =>
    TestItems.Capable(
      label,
      adapter,
      bulkImport: adapter,
      declare: a => readOnly ? a.ReadOnly() : a
    );

  [Test]
  public void AReadOnlyItem_WithholdsItsDeclaredBulkImport()
  {
    var writable = Importable("Writable", new BulkAdapter());
    var readOnly = Importable("ReadOnly", new BulkAdapter(), readOnly: true);

    Assert.That(Flowthru.Flow.BulkTransferNegotiation.ResolveBulkImport(writable), Is.Not.Null);
    Assert.That(Flowthru.Flow.BulkTransferNegotiation.ResolveBulkImport(readOnly), Is.Null);
  }

  [Test]
  public void AnItemThatDoesNotOptIntoABulkImport_HasNone_EvenWhenItsAdapterHasOne()
  {
    var catalog = new BulkCatalog();

    Assert.That(Flowthru.Flow.BulkTransferNegotiation.ResolveBulkImport(catalog.Writable), Is.Null);
  }

  [Test]
  public void AReadOnlyItem_WithholdsItsDeclaredStreamingSink()
  {
    var writable = TestItems.Bind(
      Item.Of<IEnumerable<Company>>("Writable")
        .StreamingSink()
        .Bind(_ => TestBindings.StreamingSink(new BulkAdapter()))
    );
    var readOnly = TestItems.Bind(
      Item.Of<IEnumerable<Company>>("ReadOnly")
        .StreamingSink()
        .ReadOnly()
        .Bind(_ => TestBindings.StreamingSink(new BulkAdapter()))
    );

    Assert.That(Flowthru.Flow.BulkTransferNegotiation.ResolveStreamingSink(writable), Is.Not.Null);
    Assert.That(Flowthru.Flow.BulkTransferNegotiation.ResolveStreamingSink(readOnly), Is.Null);
  }

  [Test]
  public void AnItemThatDoesNotOptIntoAStreamingSink_HasNone_EvenWhenItsAdapterHasOne()
  {
    var catalog = new BulkCatalog();

    Assert.That(
      Flowthru.Flow.BulkTransferNegotiation.ResolveStreamingSink(catalog.Writable),
      Is.Null
    );
  }

  [Test]
  public void ADeclaredBulkImport_IsNotWithheldByTheAdaptersOwnWriteTrait()
  {
    // Writability comes from the declaration (.ReadOnly()) and the binding,
    // not from what the live adapter says about itself.
    var item = Importable("ReadOnlyStore", new BulkAdapter(canWrite: false));

    Assert.That(Flowthru.Flow.BulkTransferNegotiation.ResolveBulkImport(item), Is.Not.Null);
  }

  private sealed record BulkBinding : IBinding<IEnumerable<Company>>
  {
    public IReadOnlyList<global::Flowthru.Data.Quality.ResourceCheck> ResourceChecks => [];
    public IReadOnlyList<global::Flowthru.Validation.Runtime.ServiceDependency> ServiceDependencies =>
      [];
    public global::Flowthru.Data.Quality.StructuralChecks<
      IEnumerable<ItemConstraintsTests.Company>
    > StructuralChecks =>
      global::Flowthru
        .Data
        .Quality
        .StructuralChecks<IEnumerable<ItemConstraintsTests.Company>>
        .Standard;
    public global::Flowthru.Data.Catalog.BindingTraits Traits =>
      global::Flowthru.Data.Catalog.BindingTraits.Default;

    public string Format => "bulk";

    public IReadOnlyDictionary<string, string> Values { get; } = new Dictionary<string, string>();

    public IReadOnlyList<string> AcceptedKeys => [];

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
  public void ADeclaredReadOnlyItem_KeepsItsIdentityAndChecks()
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
          .ReadOnly()
          .Bind(b => b.Literal(7))
      );
  }

  // ── Scheduler: a capacity ceiling reaches the conflict gate ──────────

  public sealed class CappedCatalog : CatalogAbstract
  {
    public IItem<int> Unconstrained =>
      Declare(Item.Of<int>("Unconstrained").Bind(_ => new CapacityBinding()));

    public IItem<int> SingleWriter =>
      Declare(
        Item.Of<int>("SingleWriter").MaxWriters(1).MaxReaders(3).Bind(_ => new CapacityBinding())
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
  public void ACapacityCeiling_IsClampedIntoTheItemsServiceDependencies()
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

    public IReadOnlyList<string> AcceptedKeys => [];

    public IBinding<int> WithValues(IReadOnlyDictionary<string, string> values) => this;

    public IStorageAdapter<int> CreateAdapter(BindingContext context) => new CapacityAdapter();
  }

  private sealed class CapacityAdapter : IStorageAdapter<int>, IHasServiceDependencies
  {
    private readonly MemoryStorageAdapter<int> _inner = new();

    public StorageTraits Traits => _inner.Traits;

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
