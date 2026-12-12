using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;
using Flowthru.Flow;

namespace Flowthru.Core.Tests.Catalog;

/// <summary>
/// The resolved checks × timings matrix is shown, not written. It's
/// derived per environment from each item's role in the flows and its
/// binding's traits.
/// </summary>
[TestFixture]
[Category("Catalog")]
public class CheckMatrixTests
{
  public sealed record Company(string Id, decimal Rating);

  public sealed class Catalog : CatalogAbstract
  {
    public IItem<IEnumerable<Company>> Raw =>
      Declare(
        Item.Of<IEnumerable<Company>>("Raw")
          .CheckEach(condition: c => c.Rating >= 0m, label: "rating should not be negative")
#pragma warning disable FT1402 // The matrix shows the sample cell as asked for but impossible.
          .Check(
            condition: r => r.DuplicateValues(c => c.Id).MustBe(0),
            label: "ids should be unique",
            at: CheckAt.PreFlightSample | CheckAt.OnDemand
          )
#pragma warning restore FT1402
          .Bind(_ => new LossyBinding())
      );

    public IItem<IEnumerable<Company>> Cleaned =>
      Declare(
        Item.Of<IEnumerable<Company>>("Cleaned")
          .CheckEach(condition: c => c.Rating <= 1m, label: "rating should be at most 1")
          .Bind(_ => new LossyBinding())
      );

    public IItem<IEnumerable<Company>> Scratch =>
      Declare(
        Item.Of<IEnumerable<Company>>("Scratch")
          .CheckEach(
            condition: c => c.Id.Length > 0,
            label: "id should not be blank",
            at: CheckAt.AfterWrite
          )
      );
  }

  private static IReadOnlyList<CheckTimingRow> Matrix()
  {
    var c = new Catalog();
    var flow = FlowBuilder.CreateFlow(
      "main",
      p =>
        p.AddStep<IEnumerable<Company>, IEnumerable<Company>>("clean", r => r, c.Raw, c.Cleaned)
          .AddStep<IEnumerable<Company>, IEnumerable<Company>>(
            "scratch",
            r => r,
            c.Cleaned,
            c.Scratch
          )
    );
    return CheckMatrix.Of(flow);
  }

  [Test]
  public void EveryDeclaredCheck_HasARowWithItsResolvedTimings()
  {
    var rows = Matrix().Where(r => r.Kind != CheckKind.Builtin);

    Assert.That(
      rows.Select(r => (r.ItemLabel, r.CheckLabel, r.Role, r.Resolved.At, r.Resolved.Unhonored)),
      Is.EqualTo(
        new (string, string, ItemRole, CheckAt, CheckAt)[]
        {
          (
            "Raw",
            "rating should not be negative",
            new ItemRole.Unwritten(),
            CheckAt.PreFlightSample | CheckAt.BeforeRead,
            CheckTimings.None
          ),
          (
            "Raw",
            "ids should be unique",
            new ItemRole.Unwritten(),
            CheckAt.OnDemand,
            CheckAt.PreFlightSample
          ),
          (
            "Cleaned",
            "rating should be at most 1",
            new ItemRole.Written(),
            CheckAt.Promise,
            CheckTimings.None
          ),
          (
            "Scratch",
            "id should not be blank",
            new ItemRole.Memory(),
            CheckAt.BeforeWrite,
            CheckTimings.None
          ),
        }
      )
    );
  }

  [Test]
  public void TheDefaultShouldExist_HasARowOnlyWhereItRuns()
  {
    var builtins = Matrix().Where(r => r.Kind == CheckKind.Builtin).ToList();

    Assert.That(
      builtins.Select(r => (r.ItemLabel, r.CheckLabel, r.Resolved.At)),
      Is.EqualTo(new[] { ("Raw", BuiltinChecks.ShouldExist, CheckAt.PreFlightSample) })
    );
  }

  [Test]
  public void TheRenderedMatrix_MarksSelectedPossibleImpossibleAndUnhonoredCells()
  {
    var text = CheckMatrix.Render(Matrix());

    var lines = text.Split('\n');
    Assert.That(lines[0], Does.Contain("PreFlightSample").And.Contain("OnDemand"));
    Assert.That(Cells(lines, "ids should be unique"), Is.EqualTo("!  ○  -  -  ○  ●"));
    Assert.That(Cells(lines, "rating should be at most 1"), Is.EqualTo("-  -  ●  ●  ○  ○"));
    Assert.That(Cells(lines, "id should not be blank"), Is.EqualTo("-  -  ●  -  -  -"));
  }

  // ── Observations and resource checks have rows too ───────────────────────

  /// <summary>A stand-in for a shared database handle.</summary>
  public sealed class Warehouse;

  public sealed class ObservedCatalog : CatalogAbstract
  {
    public IItem<IEnumerable<Company>> Raw =>
      Declare(
        Item.Of<IEnumerable<Company>>("Raw")
          .Observe(metric: rows => rows.Average(c => c.Rating), label: "mean rating")
          .Observe(
            metric: rows => rows.Count(),
            label: "row count",
            at: CheckAt.PreFlightFull | CheckAt.AfterWrite
          )
          .Bind(_ => new WarehouseBinding())
      );

    // Bound through the same warehouse: its resource checks are listed once.
    public IItem<IEnumerable<Company>> Copy =>
      Declare(Item.Of<IEnumerable<Company>>("Copy").Bind(_ => new WarehouseBinding()));
  }

  private static IReadOnlyList<CheckTimingRow> ObservedMatrix()
  {
    var c = new ObservedCatalog();
    return CheckMatrix.Of(
      FlowBuilder.CreateFlow(
        "main",
        p => p.AddStep<IEnumerable<Company>, IEnumerable<Company>>("copy", r => r, c.Raw, c.Copy)
      )
    );
  }

  [Test]
  public void EveryObservation_HasARowWithItsResolvedTimings()
  {
    var rows = ObservedMatrix().Where(r => r.Entry == CheckMatrixEntry.Observation);

    Assert.That(
      rows.Select(r => (r.ItemLabel, r.CheckLabel, r.Resolved.At, r.Resolved.Unhonored)),
      Is.EqualTo(
        new (string, string, CheckAt, CheckAt)[]
        {
          ("Raw", "mean rating", CheckAt.BeforeRead, CheckTimings.None),
          ("Raw", "row count", CheckAt.PreFlightFull, CheckAt.AfterWrite),
        }
      )
    );
  }

  [Test]
  public void EveryResourceCheck_HasOneRow_UnderItsResource_EvenWhenOnlyOnDemand()
  {
    var rows = ObservedMatrix().Where(r => r.Entry == CheckMatrixEntry.ResourceCheck).ToList();

    Assert.That(
      rows.Select(r => (r.ItemLabel, r.CheckLabel, r.Resolved.At)),
      Is.EqualTo(
        new (string, string, CheckAt)[]
        {
          ("Warehouse", "warehouse should be reachable", CheckAt.PreFlightSample),
          ("Warehouse", "warehouse should answer", CheckAt.OnDemand),
        }
      )
    );
  }

  [Test]
  public void TheRenderedMatrix_ShowsResourcesFirst_AndMarksObservations()
  {
    var text = CheckMatrix.Render(ObservedMatrix());

    var lines = text.Split('\n');
    Assert.That(text, Does.Contain("Warehouse (shared resource)"));
    Assert.That(
      text.IndexOf("Warehouse (shared resource)", StringComparison.Ordinal),
      Is.LessThan(text.IndexOf("Raw (", StringComparison.Ordinal))
    );
    Assert.That(Cells(lines, "warehouse should answer"), Is.EqualTo("○  ○  -  -  -  ●"));
    Assert.That(lines.Single(l => l.Contains("mean rating")).TrimStart(), Does.StartWith("◆"));
    Assert.That(Cells(lines, "row count"), Is.EqualTo("-  ●  -  !  ○  ○"));
  }

  private sealed record WarehouseBinding : IBinding<IEnumerable<Company>>
  {
    public global::Flowthru.Data.Quality.StructuralChecks<
      IEnumerable<CheckMatrixTests.Company>
    > StructuralChecks =>
      global::Flowthru
        .Data
        .Quality
        .StructuralChecks<IEnumerable<CheckMatrixTests.Company>>
        .Standard;
    public global::Flowthru.Data.Catalog.BindingTraits Traits =>
      global::Flowthru.Data.Catalog.BindingTraits.Default;

    public string Format => "warehouse";

    public IReadOnlyDictionary<string, string> Values { get; } = new Dictionary<string, string>();

    public IReadOnlyList<string> AcceptedKeys => [];

    public IBinding<IEnumerable<Company>> WithValues(IReadOnlyDictionary<string, string> values) =>
      this;

    public IReadOnlyList<Flowthru.Validation.Runtime.ServiceDependency> ServiceDependencies =>
      [Flowthru.Validation.Runtime.ServiceDependency.Of<Warehouse>()];

    public IReadOnlyList<ResourceCheck> ResourceChecks =>
      Resource
        .Of(Flowthru.Validation.Runtime.ServiceDependency.Of<Warehouse>())
        .Using<Warehouse>()
        .Check(condition: (_, _) => Task.FromResult(true), label: "warehouse should be reachable")
        .Check(
          condition: (_, _) => Task.FromResult(true),
          label: "warehouse should answer",
          at: CheckAt.OnDemand
        );

    public Flowthru.Data.Storage.IStorageAdapter<IEnumerable<Company>> CreateAdapter(
      BindingContext context
    ) => new Flowthru.Data.Storage.MemoryStorageAdapter<IEnumerable<Company>>();
  }

  private static string Cells(string[] lines, string check) =>
    lines.Single(l => l.Contains(check, StringComparison.Ordinal))[^16..].TrimEnd();

  private sealed record LossyBinding : IBinding<IEnumerable<Company>>
  {
    public IReadOnlyList<global::Flowthru.Data.Quality.ResourceCheck> ResourceChecks => [];
    public IReadOnlyList<global::Flowthru.Validation.Runtime.ServiceDependency> ServiceDependencies =>
      [];
    public global::Flowthru.Data.Quality.StructuralChecks<
      IEnumerable<CheckMatrixTests.Company>
    > StructuralChecks =>
      global::Flowthru
        .Data
        .Quality
        .StructuralChecks<IEnumerable<CheckMatrixTests.Company>>
        .Standard;

    public string Format => "lossy";

    public IReadOnlyDictionary<string, string> Values { get; } = new Dictionary<string, string>();

    public BindingTraits Traits => new() { LossyRoundTrip = true };

    public IReadOnlyList<string> AcceptedKeys => [];

    public IBinding<IEnumerable<Company>> WithValues(IReadOnlyDictionary<string, string> values) =>
      this;

    public Flowthru.Data.Storage.IStorageAdapter<IEnumerable<Company>> CreateAdapter(
      BindingContext context
    ) => new Flowthru.Data.Storage.MemoryStorageAdapter<IEnumerable<Company>>();
  }
}
