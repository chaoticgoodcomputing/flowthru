using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;
using Flowthru.Data.Storage;

namespace Flowthru.Core.Tests.Catalog;

/// <summary>
/// Built-in checks are opt-in (maintainer decision 2026-11-30):
/// an item declares the ones it wants on its anchor, each with
/// an <c>at:</c> like any check, and they resolve to pre-flight or on-demand
/// timings.
/// </summary>
[TestFixture]
[Category("Catalog")]
public class BuiltinCheckDeclarationTests
{
  public sealed record Company(string Id, decimal Rating);

  private static readonly ItemRole Unwritten = new ItemRole.Unwritten();
  private static readonly ItemRole Written = new ItemRole.Written();

  // ── Declaring ─────────────────────────────────────────────────────────

  [Test]
  public void AnAnchor_DeclaresNoBuiltins_ByDefault()
  {
    var anchor = Item.Of<IEnumerable<Company>>("Companies").Bind(b => b.Memory());

    Assert.That(anchor.Builtins, Is.Empty);
  }

  [Test]
  public void TheFourAnchorMethods_DeclareTheBuiltinLabels_InChainOrder()
  {
    var anchor = Item.Of<IEnumerable<Company>>("Companies")
      .CheckWriteTarget(at: CheckAt.OnDemand)
      .CheckEveryRowDeserializes(at: CheckAt.PreFlightFull)
      .CheckConformsToSchema()
      .CheckExists();

    Assert.That(
      anchor.Builtins.Select(b => (b.Label, b.At)),
      Is.EqualTo(
        new[]
        {
          (BuiltinChecks.ShouldExist, CheckAt.Auto),
          (BuiltinChecks.ShouldConformToSchema, CheckAt.Auto),
          (BuiltinChecks.EveryRowShouldDeserialize, CheckAt.PreFlightFull),
          (BuiltinChecks.WriteTargetShouldBeReachable, CheckAt.OnDemand),
        }
      )
    );
  }

  [Test]
  public void Builtins_SurviveBindConstrainAndCheckGroup_InAnyOrder()
  {
    var anchor = Item.Of<IEnumerable<Company>>("Companies")
      .CheckExists()
      .Bind(b => b.Memory())
      .Constrain(t => t with { CanWrite = false })
      .CheckGroup(
        at: CheckAt.PreFlightFull | CheckAt.OnDemand,
        group: g =>
          g.CheckEveryRowDeserializes()
            .CheckEach(condition: c => c.Rating >= 0m, label: "rating should not be negative")
      )
      .Observe(metric: rows => rows.Count(), label: "row count")
      .CheckConformsToSchema(at: CheckAt.PreFlightSample)
      .Bind(b => b.Memory());

    Assert.That(
      anchor.Builtins.Select(b => (b.Label, b.At)),
      Is.EqualTo(
        new[]
        {
          (BuiltinChecks.ShouldExist, CheckAt.Auto),
          (BuiltinChecks.ShouldConformToSchema, CheckAt.PreFlightSample),
          (BuiltinChecks.EveryRowShouldDeserialize, CheckAt.PreFlightFull | CheckAt.OnDemand),
        }
      )
    );
    Assert.That(anchor.Checks.Single().Label, Is.EqualTo("rating should not be negative"));
  }

  [Test]
  public void ABuiltin_InAGroupItSharesNoTimingWith_Throws()
  {
    // FT1409 reports this at build time; the runtime guard still has to hold.
#pragma warning disable FT1409
    Assert.Throws<ArgumentException>(
      () =>
        Item.Of<IEnumerable<Company>>("Companies")
          .CheckGroup(at: CheckAt.BeforeRead, group: g => g.CheckExists(at: CheckAt.OnDemand))
    );
#pragma warning restore FT1409
  }

  [Test]
  public void DeclaringABuiltinTwice_Throws()
  {
    Assert.Throws<ArgumentException>(
      () =>
        Item.Of<IEnumerable<Company>>("Companies").CheckExists().CheckExists(at: CheckAt.OnDemand)
    );
  }

  [Test]
  public void ADeclaredItem_CarriesItsAnchorsBuiltins()
  {
    var catalog = new BuiltinCatalog();

    var item = (IHasBuiltinChecks)catalog.Companies;

    Assert.That(
      item.Builtins.Select(b => b.Label),
      Is.EqualTo(new[] { BuiltinChecks.ShouldExist, BuiltinChecks.ShouldConformToSchema })
    );
    Assert.That(((IHasBuiltinChecks)catalog.Bare).Builtins, Is.Empty);
  }

  public sealed class BuiltinCatalog : CatalogAbstract
  {
    public IItem<IEnumerable<Company>> Companies =>
      Declare(
        Item.Of<IEnumerable<Company>>("Companies")
          .CheckExists()
          .CheckConformsToSchema()
          .Bind(_ => new StoredBinding<IEnumerable<Company>>())
      );

    public IItem<IEnumerable<Company>> Bare =>
      Declare(
        Item.Of<IEnumerable<Company>>("Bare").Bind(_ => new StoredBinding<IEnumerable<Company>>())
      );
  }

  // ── Resolving timings ─────────────────────────────────────────────────

  [TestCase(BuiltinChecks.ShouldExist, CheckAt.PreFlightSample)]
  [TestCase(BuiltinChecks.ShouldConformToSchema, CheckAt.PreFlightSample)]
  [TestCase(BuiltinChecks.EveryRowShouldDeserialize, CheckAt.PreFlightFull)]
  [TestCase(BuiltinChecks.WriteTargetShouldBeReachable, CheckAt.PreFlightSample)]
  public void Auto_OnAnItemTheRunReads_IsAPreFlightTier(string label, CheckAt expected)
  {
    Assert.That(
      BuiltinChecks.Resolve(label, CheckAt.Auto, Unwritten),
      Is.EqualTo(new ResolvedTimings(expected, CheckAt.Auto))
    );
  }

  [TestCase(BuiltinChecks.ShouldExist, CheckAt.OnDemand)]
  [TestCase(BuiltinChecks.ShouldConformToSchema, CheckAt.OnDemand)]
  [TestCase(BuiltinChecks.EveryRowShouldDeserialize, CheckAt.OnDemand)]
  [TestCase(BuiltinChecks.WriteTargetShouldBeReachable, CheckAt.PreFlightSample)]
  public void Auto_OnAnItemTheRunWrites_IsOnDemand_ExceptTheWriteTarget(
    string label,
    CheckAt expected
  )
  {
    Assert.That(BuiltinChecks.Resolve(label, CheckAt.Auto, Written).At, Is.EqualTo(expected));
  }

  [Test]
  public void AMemoryItemTheRunDoesNotWrite_IsProbedLikeAStoredInput()
  {
    Assert.That(
      BuiltinChecks.RoleOf(BindingTraits.Memory, writtenByRun: false),
      Is.InstanceOf<ItemRole.Unwritten>()
    );
    Assert.That(
      BuiltinChecks.RoleOf(BindingTraits.Memory, writtenByRun: true),
      Is.InstanceOf<ItemRole.Memory>()
    );
  }

  [Test]
  public void ABuiltin_OnAMemoryItemTheRunWrites_RunsNowhere()
  {
    var resolved = BuiltinChecks.Resolve(
      BuiltinChecks.ShouldExist,
      CheckAt.PreFlightSample,
      new ItemRole.Memory()
    );

    Assert.That(resolved, Is.EqualTo(new ResolvedTimings(CheckAt.Auto, CheckAt.PreFlightSample)));
  }

  [Test]
  public void Deserializes_OnTheSample_IsUnhonored()
  {
    var resolved = BuiltinChecks.Resolve(
      BuiltinChecks.EveryRowShouldDeserialize,
      CheckAt.PreFlightSample | CheckAt.PreFlightFull,
      Unwritten
    );

    Assert.That(
      resolved,
      Is.EqualTo(new ResolvedTimings(CheckAt.PreFlightFull, CheckAt.PreFlightSample))
    );
  }

  [Test]
  public void ABuiltin_AtAStepTiming_IsUnhonored()
  {
    var resolved = BuiltinChecks.Resolve(
      BuiltinChecks.ShouldExist,
      CheckAt.BeforeRead | CheckAt.OnDemand,
      Unwritten
    );

    Assert.That(resolved, Is.EqualTo(new ResolvedTimings(CheckAt.OnDemand, CheckAt.BeforeRead)));
  }

  [Test]
  public void TheWriteTarget_OnConfiguration_RunsNowhere()
  {
    Assert.That(
      BuiltinChecks.Possible(
        BuiltinChecks.WriteTargetShouldBeReachable,
        new ItemRole.Configuration()
      ),
      Is.EqualTo(CheckAt.Auto)
    );
  }

  [Test]
  public void CheckTimings_RefusesTheBuiltinKind()
  {
    Assert.Throws<ArgumentException>(
      () => CheckTimings.Resolve(CheckKind.Builtin, CheckAt.Auto, Unwritten, BindingTraits.Default)
    );
  }

  // ── The matrix ────────────────────────────────────────────────────────

  [Test]
  public void TheMatrix_ShowsDeclaredBuiltins_BeforeDeclaredChecks()
  {
    var catalog = new MatrixCatalog();
    var flow = Flowthru.Flow.FlowBuilder.CreateFlow(
      "main",
      b =>
        b.AddStep<IEnumerable<Company>, IEnumerable<Company>>(
          "copy",
          rows => rows,
          catalog.Raw,
          catalog.Out
        )
    );

    var rows = CheckMatrix.Of(flow);

    Assert.That(
      rows.Select(r => (r.ItemLabel, r.CheckLabel, r.Kind, r.Resolved.At)),
      Is.EqualTo(
        new[]
        {
          ("Raw", BuiltinChecks.ShouldExist, CheckKind.Builtin, CheckAt.PreFlightSample),
          (
            "Raw",
            BuiltinChecks.EveryRowShouldDeserialize,
            CheckKind.Builtin,
            CheckAt.PreFlightFull
          ),
          (
            "Raw",
            "rating should not be negative",
            CheckKind.Row,
            CheckAt.PreFlightSample | CheckAt.BeforeRead
          ),
          // An item with only a built-in still gets its row.
          ("Out", BuiltinChecks.WriteTargetShouldBeReachable, CheckKind.Builtin, CheckAt.OnDemand),
        }
      )
    );
    Assert.That(CheckMatrix.Render(rows), Does.Contain(BuiltinChecks.WriteTargetShouldBeReachable));
  }

  public sealed class MatrixCatalog : CatalogAbstract
  {
    public IItem<IEnumerable<Company>> Raw =>
      Declare(
        Item.Of<IEnumerable<Company>>("Raw")
          .CheckExists()
          .CheckEveryRowDeserializes()
          .CheckEach(condition: c => c.Rating >= 0m, label: "rating should not be negative")
          .Bind(_ => new StoredBinding<IEnumerable<Company>>())
      );

    public IItem<IEnumerable<Company>> Out =>
      Declare(
        Item.Of<IEnumerable<Company>>("Out")
          .CheckWriteTarget(at: CheckAt.OnDemand)
          .Bind(_ => new StoredBinding<IEnumerable<Company>>())
      );
  }

  /// <summary>A store-backed binding (not memory), kept in memory for the test.</summary>
  private sealed record StoredBinding<T> : IBinding<T>
    where T : notnull
  {
    public IReadOnlyList<global::Flowthru.Data.Quality.ResourceCheck> ResourceChecks => [];
    public IReadOnlyList<global::Flowthru.Validation.Runtime.ServiceDependency> ServiceDependencies =>
      [];
    public global::Flowthru.Data.Quality.StructuralChecks<T> StructuralChecks =>
      global::Flowthru.Data.Quality.StructuralChecks<T>.Standard;
    public global::Flowthru.Data.Catalog.BindingTraits Traits =>
      global::Flowthru.Data.Catalog.BindingTraits.Default;

    public string Format => "stored";

    public IReadOnlyDictionary<string, string> Values { get; } = new Dictionary<string, string>();

    public IBinding<T> WithValues(IReadOnlyDictionary<string, string> values) => this;

    public IStorageAdapter<T> CreateAdapter(BindingContext context) =>
      new MemoryStorageAdapter<T>();
  }
}
