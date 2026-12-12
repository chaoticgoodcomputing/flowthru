using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;
using Flowthru.Data.Storage;
using Flowthru.Flow;
using Flowthru.Prelude;
using Flowthru.Validation.PreFlight;

namespace Flowthru.Core.Tests.Catalog;

/// <summary>
/// Tests for <see cref="PreFlightPipeline"/>'s level-based dispatch onto a
/// catalog item's built-in check probes. The run's
/// <see cref="InspectionLevel"/> picks the pre-flight tiers; each declared
/// built-in runs at its tier through the <see cref="BuiltinProbe"/> that
/// answers it. <c>None</c> skips inspection entirely.
/// </summary>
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

    Assert.That(
      probe.LastInvoked,
      Is.EqualTo("ProbeSample"),
      "A global Shallow level must route to ProbeSample."
    );
  }

  [Test]
  public async Task PreFlight_GlobalDeep_DispatchesToProbeAllRows()
  {
    var probe = new InspectionProbeItem<int>("deep-target");

    await PreFlightPipeline
      .Run(BuildSingleStepFlow(probe), inspectionLevel: InspectionLevel.Deep)
      .Run();

    Assert.That(
      probe.LastInvoked,
      Is.EqualTo("ProbeAllRows"),
      "A global Deep level must route to ProbeAllRows."
    );
  }

  [Test]
  public async Task PreFlight_DeclaredWriteTarget_DispatchesToProbeWriteTarget()
  {
    // Built-ins are opt-in (2026-11-30): the write-target probe runs on an
    // item that declares it, at its tier (the sample tier), not because of
    // the level.
    var probe = new InspectionProbeItem<int>(
      "target-target",
      BuiltinChecks.WriteTargetShouldBeReachable
    );

    await PreFlightPipeline
      .Run(BuildSingleStepFlow(probe), inspectionLevel: InspectionLevel.Shallow)
      .Run();

    Assert.That(
      probe.LastInvoked,
      Is.EqualTo("ProbeWriteTarget"),
      "An Auto write-target check runs in the sample tier."
    );
  }

  [Test]
  public void InspectionLevel_IsOnlyTheRunDepth()
  {
    // The write-target rung (Target) became BuiltinProbe.WriteTarget (33g).
    Assert.That(Enum.GetNames<InspectionLevel>(), Is.EqualTo(new[] { "None", "Shallow", "Deep" }));
  }

  [Test]
  public async Task PreFlight_NoDeclaredBuiltin_ProbesNothing()
  {
    var probe = new InspectionProbeItem<int>("bare");
    var bare = new BareItem<int>(probe);

    await PreFlightPipeline
      .Run(BuildSingleStepFlow(bare), inspectionLevel: InspectionLevel.Deep)
      .Run();

    Assert.That(probe.LastInvoked, Is.Null, "An item that declares no built-in runs none.");
  }

  /// <summary>The probe item, declaring no built-in checks.</summary>
  private sealed class BareItem<T>(InspectionProbeItem<T> inner) : IItem<T>, IHasBuiltinChecks
  {
    public global::Flowthru.Data.Storage.StorageFacets StorageFacets =>
      global::Flowthru.Data.Storage.StorageFacets.None;
    public IReadOnlyList<global::Flowthru.Validation.Runtime.ServiceDependency> ServiceDependencies =>
      [];

    Flowthru.Data.Quality.ItemChecking Flowthru.Data.Catalog.IItem.Checking =>
      Flowthru.Data.Quality.ItemChecking.None;

    public string Label => inner.Label;
    public NodeTraits Traits => inner.Traits;
    public Type DataType => inner.DataType;
    public BuiltinCheckSet Builtins => BuiltinCheckSet.Empty;

    public FlowIO<T> Load() => inner.Load();

    public FlowIO<FlowUnit> Save(T data) => inner.Save(data);

    public FlowIO<bool> Exists() => inner.Exists();

    public FlowIO<BuiltinCheckRun> RunBuiltinChecks(BuiltinProbe probe, int sampleSize = 100) =>
      inner.RunBuiltinChecks(probe, sampleSize);

    public FlowIO<ValidationResult> Validate() => inner.Validate();
  }

  [Test]
  public async Task PreFlight_GlobalNone_SkipsInspection()
  {
    var probe = new InspectionProbeItem<int>("none-global");

    await PreFlightPipeline
      .Run(BuildSingleStepFlow(probe), inspectionLevel: InspectionLevel.None)
      .Run();

    Assert.That(
      probe.LastInvoked,
      Is.Null,
      "A global None level must skip inspection on every input — no built-in check runs."
    );
  }

  // ─────────────────────────────────────────────────────────────────────────
  // Probe item — records which Inspect method was invoked.
  // ─────────────────────────────────────────────────────────────────────────

  private sealed class InspectionProbeItem<T> : IItem<T>, IHasBuiltinChecks
  {
    public global::Flowthru.Data.Storage.StorageFacets StorageFacets =>
      global::Flowthru.Data.Storage.StorageFacets.None;
    public IReadOnlyList<global::Flowthru.Validation.Runtime.ServiceDependency> ServiceDependencies =>
      [];

    Flowthru.Data.Quality.ItemChecking Flowthru.Data.Catalog.IItem.Checking =>
      Flowthru.Data.Quality.ItemChecking.None;

    public InspectionProbeItem(string label, params string[] builtins)
    {
      Label = label;
      foreach (var builtin in builtins.Length > 0 ? builtins : ReadSide)
        Builtins = Builtins.Add(new BuiltinCheck(builtin, CheckAt.Auto));
    }

    private static readonly string[] ReadSide =
    [
      BuiltinChecks.ShouldExist,
      BuiltinChecks.ShouldConformToSchema,
      BuiltinChecks.EveryRowShouldDeserialize,
    ];

    public BuiltinCheckSet Builtins { get; } = BuiltinCheckSet.Empty;

    public string Label { get; }
    public NodeTraits Traits => new() { CanInspect = true };
    public Type DataType => typeof(T);
    public string? LastInvoked { get; private set; }

    public FlowIO<T> Load() =>
      FlowIO.Fail<T>(
        new Flowthru.Validation.Runtime.RuntimeError.External(
          "probe-load",
          new NotImplementedException()
        )
      );

    public FlowIO<FlowUnit> Save(T data) =>
      FlowIO.Fail<FlowUnit>(
        new Flowthru.Validation.Runtime.RuntimeError.External(
          "probe-save",
          new NotImplementedException()
        )
      );

    public FlowIO<bool> Exists() => FlowIO.Pure(true);

    public FlowIO<BuiltinCheckRun> RunBuiltinChecks(BuiltinProbe probe, int sampleSize = 100) =>
      (
        probe switch
        {
          BuiltinProbe.AllRows => ProbeAllRows(),
          BuiltinProbe.WriteTarget => ProbeWriteTarget(),
          _ => ProbeSample(sampleSize),
        }
      ).Map(result => new BuiltinCheckRun(result, []));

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

    public FlowIO<ValidationResult> Validate() => ProbeSample();
  }

  private static BuiltFlow BuildSingleStepFlow<T>(IItem<T> input) =>
    FlowBuilder.CreateFlow("dispatch-test", b => b.AddStep<T>("consume", _ => { }, input));
}
