using Flowthru.Data.Quality;
using Flowthru.Data.Storage;
using Flowthru.Prelude;
using Flowthru.Validation.Runtime;

namespace Flowthru.Data.Catalog;

/// <summary>
/// A read-only catalog item whose payload is a deferred
/// <see cref="FlowSource{TRow}"/> stream — the view produced by
/// <c>IItem&lt;IEnumerable&lt;TRow&gt;&gt;.AsStream()</c>. <see cref="Load"/>
/// hands back the (lazy) source description; nothing is read until a consumer
/// compiles and runs it. Node-level concerns (existence, inspection,
/// fingerprint, gating) delegate to the eager origin item, since both are
/// backed by the same medium.
/// </summary>
/// <typeparam name="TRow">The row type produced by the stream.</typeparam>
internal sealed class StreamingItem<TRow>
  : IReadOnlyItem<FlowSource<TRow>>,
    IRunItem<FlowSource<TRow>>,
    IHasBuiltinChecks,
    IConstrainedItem
  where TRow : notnull
{
  private readonly ISupportsStreamingView<TRow> _source;
  private readonly IItem _origin;

  internal StreamingItem(string label, ISupportsStreamingView<TRow> source, IItem origin)
  {
    Label = label ?? throw new ArgumentNullException(nameof(label));
    _source = source ?? throw new ArgumentNullException(nameof(source));
    _origin = origin ?? throw new ArgumentNullException(nameof(origin));
  }

  public string Label { get; }

  // A streamed read of the origin item: its checks, judged as rows are pulled.
  ItemChecking IItem.Checking => new(_origin.Checking.Declared, new AccessPath.Streamed());
  public NodeTraits Traits => _origin.Traits;
  public Type DataType => typeof(FlowSource<TRow>);
  public IReadOnlyList<ServiceDependency> ServiceDependencies => _origin.ServiceDependencies;
  StorageFacets IItem.StorageFacets => _origin.StorageFacets;

  /// <summary>
  /// The stream, or a refusal when the origin is marked invalid:
  /// checked here as well as at the step, since a view wrapping this one can
  /// carry its own label. The origin's <c>BeforeRead</c> checks judge the rows
  /// as they're pulled.
  /// </summary>
  // The origin's constraints, so pre-flight's use check sees a streamed read.
  ItemConstraints IConstrainedItem.Constraints =>
    _origin is IConstrainedItem constrained ? constrained.Constraints : ItemConstraints.Empty;

  public FlowIO<FlowSource<TRow>> Load() => Load(Flow.StepRun.None);

  /// <summary>
  /// The stream for a step of <paramref name="run"/>: refused when the run
  /// marks the origin invalid, and judged by the origin's <c>BeforeRead</c>
  /// checks as rows are pulled, reusing the run's cached passes.
  /// </summary>
  public FlowIO<FlowSource<TRow>> Load(Flow.StepRun run) =>
    _origin is Item<IEnumerable<TRow>> { PermitsRead: false }
      ? FlowIO.Fail<FlowSource<TRow>>(
        new RuntimeError.ConstraintViolated(
          _origin.Label,
          "Load",
          nameof(ItemConstraints.WriteOnly)
        )
      )
      : Step.StepInputs.RefuseIfInvalid<FlowSource<TRow>>(run.Run, _origin.Label)
        ?? (
          _origin is Item<IEnumerable<TRow>> { HasChecks: true } declared
            ? declared.JudgeStreamAt(CheckAt.BeforeRead, _source.OpenStreamingSource(), run)
            : FlowIO.Pure(_source.OpenStreamingSource())
        );

  public FlowIO<FlowUnit> Save(Flow.StepRun run, FlowSource<TRow> data) => Save(data);

  public FlowIO<FlowUnit> Save(FlowSource<TRow> data) =>
    FlowIO.Fail<FlowUnit>(
      new RuntimeError.External(
        $"StreamingItem[{Label}].Save",
        new InvalidOperationException(
          $"Streaming item '{Label}' is read-only — .AsStream() produces an input-only view. "
            + "Write through the eager item instead."
        )
      )
    );

  public FlowIO<bool> Exists() => _origin.Exists();

  public BuiltinCheckSet Builtins => BuiltinCheckRuns.DeclaredBy(_origin);

  public FlowIO<BuiltinCheckRun> RunBuiltinChecks(BuiltinProbe probe, int sampleSize = 100) =>
    BuiltinCheckRuns.Of(_origin, probe, sampleSize);

  public FlowIO<ValidationResult> Validate() => _origin.Validate();
}
