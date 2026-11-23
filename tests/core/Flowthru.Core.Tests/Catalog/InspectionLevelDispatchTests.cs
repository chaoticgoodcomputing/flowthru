using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;
using Flowthru.Data.Storage;
using Flowthru.Flow;
using Flowthru.Prelude;
using Flowthru.Validation.PreFlight;

namespace Flowthru.Core.Tests.Catalog;

/// <summary>
/// Tests for <see cref="PreFlightPipeline"/>'s level-based dispatch onto a
/// catalog item's built-in checks. The pipeline runs
/// <see cref="IHasBuiltinChecks.RunBuiltinChecks"/> at the level picked from
/// the caller-requested
/// <see cref="InspectionLevel"/>, capped by the item's optional
/// <see cref="IItem.MaxInspectionLevel"/>. The <c>None</c> level (whether
/// global or via cap) skips inspection entirely.
/// </summary>
/// <remarks>
/// <para>
/// Ports the intent of the old <c>IItemValidateDimDispatchTests</c>. The old
/// dispatch lived on a default interface member on <c>INode.Validate()</c>
/// that read the implementer's <c>PreferredInspectionLevel</c>; the FP
/// rewrite moved the level-selection decision into the pipeline itself.
/// <see cref="MaxInspectionLevelTests"/> covers the cap interaction with a
/// global <c>Deep</c> level — this fixture pins the remaining global-level
/// branches (Shallow, Target, None) and the Math.Min relationship between
/// global and cap.
/// </para>
/// </remarks>
[TestFixture]
public class InspectionLevelDispatchTests
{
  // ─────────────────────────────────────────────────────────────────────────
  // Global-level dispatch
  // ─────────────────────────────────────────────────────────────────────────

  [Test]
  public async Task PreFlight_GlobalShallow_DispatchesToProbeSample()
  {
    var probe = new InspectionProbeItem<int>("shallow-target");

    await PreFlightPipeline
      .Run(BuildSingleStepFlow(probe), inspectionLevel: InspectionLevel.Shallow)
      .Run();

    Assert.That(probe.LastInvoked, Is.EqualTo("ProbeSample"),
      "A global Shallow level must route to ProbeSample on uncapped items.");
  }

  [Test]
  public async Task PreFlight_GlobalDeep_DispatchesToProbeAllRows()
  {
    var probe = new InspectionProbeItem<int>("deep-target");

    await PreFlightPipeline
      .Run(BuildSingleStepFlow(probe), inspectionLevel: InspectionLevel.Deep)
      .Run();

    Assert.That(probe.LastInvoked, Is.EqualTo("ProbeAllRows"),
      "A global Deep level must route to ProbeAllRows on uncapped items.");
  }

  [Test]
  public async Task PreFlight_GlobalTarget_DispatchesToProbeWriteTarget()
  {
    var probe = new InspectionProbeItem<int>("target-target");

    await PreFlightPipeline
      .Run(BuildSingleStepFlow(probe), inspectionLevel: InspectionLevel.Target)
      .Run();

    Assert.That(probe.LastInvoked, Is.EqualTo("ProbeWriteTarget"),
      "A global Target level must route to ProbeWriteTarget on uncapped items.");
  }

  [Test]
  public async Task PreFlight_GlobalNone_SkipsInspection()
  {
    var probe = new InspectionProbeItem<int>("none-global");

    await PreFlightPipeline
      .Run(BuildSingleStepFlow(probe), inspectionLevel: InspectionLevel.None)
      .Run();

    Assert.That(probe.LastInvoked, Is.Null,
      "A global None level must skip inspection on every input — no built-in check runs.");
  }

  // ─────────────────────────────────────────────────────────────────────────
  // Global × Cap interaction — Math.Min(global, cap)
  // ─────────────────────────────────────────────────────────────────────────

  [Test]
  public async Task PreFlight_GlobalShallow_CapDeep_RunsShallow()
  {
    // The cap is the ceiling, not the floor — when the global level is
    // already below the cap, the global wins.
    var probe = new InspectionProbeItem<int>("shallow-under-deep-cap");
    var capped = probe.WithMaxInspectionLevel(InspectionLevel.Deep);

    await PreFlightPipeline
      .Run(BuildSingleStepFlow(capped), inspectionLevel: InspectionLevel.Shallow)
      .Run();

    Assert.That(probe.LastInvoked, Is.EqualTo("ProbeSample"),
      "min(Shallow=1, Deep=2) = Shallow; the cap should not promote.");
  }

  [Test]
  public async Task PreFlight_GlobalDeep_CapTarget_RunsDeep()
  {
    // Likewise — Deep < Target by enum value, so the global wins.
    var probe = new InspectionProbeItem<int>("deep-under-target-cap");
    var capped = probe.WithMaxInspectionLevel(InspectionLevel.Target);

    await PreFlightPipeline
      .Run(BuildSingleStepFlow(capped), inspectionLevel: InspectionLevel.Deep)
      .Run();

    Assert.That(probe.LastInvoked, Is.EqualTo("ProbeAllRows"),
      "min(Deep=2, Target=3) = Deep; the cap should not promote.");
  }

  // ─────────────────────────────────────────────────────────────────────────
  // Probe item — records which Inspect method was invoked.
  // ─────────────────────────────────────────────────────────────────────────

  private sealed class InspectionProbeItem<T> : IItem<T>, IHasBuiltinChecks
  {
    public InspectionProbeItem(string label) => Label = label;

    public string Label { get; }
    public NodeTraits Traits => new() { CanInspect = true };
    public Type DataType => typeof(T);
    public string? LastInvoked { get; private set; }

    public FlowIO<T> Load() => FlowIO.Fail<T>(
      new Flowthru.Validation.Runtime.RuntimeError.External("probe-load", new NotImplementedException())
    );
    public FlowIO<FlowUnit> Save(T data) => FlowIO.Fail<FlowUnit>(
      new Flowthru.Validation.Runtime.RuntimeError.External("probe-save", new NotImplementedException())
    );
    public FlowIO<bool> Exists() => FlowIO.Pure(true);

    public FlowIO<BuiltinCheckRun> RunBuiltinChecks(InspectionLevel level, int sampleSize = 100) =>
      (
        level switch
        {
          InspectionLevel.Deep => ProbeAllRows(),
          InspectionLevel.Target => ProbeWriteTarget(),
          _ => ProbeSample(sampleSize),
        }
      ).Map(probe => new BuiltinCheckRun(probe, []));

    public FlowIO<ValidationResult> ProbeSample(int sampleSize = 100)
    {
      LastInvoked = "ProbeSample";
      return FlowIO.Pure(ValidationResult.Success());
    }
    public FlowIO<ValidationResult> ProbeAllRows()
    {
      LastInvoked = "ProbeAllRows";
      return FlowIO.Pure(ValidationResult.Success());
    }
    public FlowIO<ValidationResult> ProbeWriteTarget()
    {
      LastInvoked = "ProbeWriteTarget";
      return FlowIO.Pure(ValidationResult.Success());
    }

    public FlowIO<object> LoadUntyped() => Load().Map(value => (object)value!);
    public FlowIO<FlowUnit> SaveUntyped(object data) => Save((T)data);
    public FlowIO<ValidationResult> Validate() => ProbeSample();
  }

  private static BuiltFlow BuildSingleStepFlow<T>(IItem<T> input) =>
    FlowBuilder.CreateFlow("dispatch-test", b =>
      b.AddStep<T>("consume", _ => { }, input)
    );
}
