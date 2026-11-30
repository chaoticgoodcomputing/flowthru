using Flowthru.Data.Storage;

namespace Flowthru.Data.Quality;

/// <summary>
/// The built-in checks (ADR 0012) a binding description contributes for the
/// items it binds: <see cref="BuiltinChecks.ShouldExist"/>,
/// <see cref="BuiltinChecks.ShouldConformToSchema"/>,
/// <see cref="BuiltinChecks.EveryRowShouldDeserialize"/> and
/// <see cref="BuiltinChecks.WriteTargetShouldBeReachable"/>, answered by the
/// live adapter's probes (<see cref="IStorageAdapter{T}.ProbeSample"/>,
/// <see cref="IStorageAdapter{T}.ProbeAllRows"/>,
/// <see cref="IStorageAdapter{T}.ProbeWriteTarget"/>).
/// </summary>
/// <remarks>
/// <para>
/// A binding returns <see cref="Standard"/> unless its store needs a probe's
/// errors read differently. EF Core, for example, reports column-type drift
/// on a write target that writes still succeed against, so its bindings move
/// that drift out of <see cref="BuiltinChecks.WriteTargetShouldBeReachable"/>
/// into a <see cref="CheckSeverity.Warn"/> check of their own
/// (<see cref="WithWriteTargetWarning"/>).
/// </para>
/// <para>
/// Immutable: every <c>With…</c> member returns a new set.
/// </para>
/// </remarks>
/// <typeparam name="T">The item's container type.</typeparam>
public sealed class StructuralChecks<T>
{
  private readonly IReadOnlyList<(
    string Label,
    Func<ValidationError, bool> Matches
  )> _writeTargetWarnings;

  private StructuralChecks(
    IReadOnlyList<(string Label, Func<ValidationError, bool> Matches)> writeTargetWarnings
  )
  {
    _writeTargetWarnings = writeTargetWarnings;
  }

  /// <summary>
  /// The built-in checks as the adapter's probes answer them: every probe
  /// error fails the built-in check it belongs to.
  /// </summary>
  public static StructuralChecks<T> Standard { get; } = new([]);

  /// <summary>
  /// The labels of the <see cref="CheckSeverity.Warn"/> checks this set adds
  /// beside <see cref="BuiltinChecks.WriteTargetShouldBeReachable"/>.
  /// </summary>
  public IReadOnlyList<string> WriteTargetWarnings =>
    _writeTargetWarnings.Select(w => w.Label).ToArray();

  /// <summary>
  /// This set, with the write-target probe's errors that
  /// <paramref name="matches"/> accepts reported as a
  /// <see cref="CheckSeverity.Warn"/> check labelled
  /// <paramref name="label"/> rather than failing
  /// <see cref="BuiltinChecks.WriteTargetShouldBeReachable"/>.
  /// </summary>
  /// <param name="label">A "should" sentence, like every check label.</param>
  /// <param name="matches">Selects the probe errors the warning covers.</param>
  public StructuralChecks<T> WithWriteTargetWarning(
    string label,
    Func<ValidationError, bool> matches
  )
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(label);
    ArgumentNullException.ThrowIfNull(matches);
    if (BuiltinChecks.All.Contains(label, StringComparer.Ordinal))
    {
      throw new ArgumentException(
        $"\"{label}\" is a built-in check's label; a write-target warning needs its own.",
        nameof(label)
      );
    }
    return new([.. _writeTargetWarnings, (label, matches)]);
  }

  /// <summary>
  /// Run the probe <paramref name="level"/> selects against
  /// <paramref name="adapter"/>. <see cref="InspectionLevel.None"/> runs
  /// nothing.
  /// </summary>
  internal FlowIO<BuiltinCheckRun> Run(
    IStorageAdapter<T> adapter,
    InspectionLevel level,
    int sampleSize
  )
  {
    ArgumentNullException.ThrowIfNull(adapter);
    var probe = level switch
    {
      InspectionLevel.None => FlowIO.Pure(ValidationResult.Success()),
      InspectionLevel.Shallow => adapter.ProbeSample(sampleSize),
      InspectionLevel.Deep => adapter.ProbeAllRows(),
      InspectionLevel.Target => adapter.ProbeWriteTarget(),
      _ => throw new ArgumentOutOfRangeException(nameof(level), level, null),
    };
    return probe.Map(result =>
      level == InspectionLevel.Target && _writeTargetWarnings.Count > 0
        ? SplitWarnings(result)
        : new BuiltinCheckRun(result, [])
    );
  }

  private BuiltinCheckRun SplitWarnings(ValidationResult result)
  {
    var blocking = new List<ValidationError>();
    var warned = _writeTargetWarnings.ToDictionary(w => w.Label, _ => new List<ValidationError>());
    foreach (var error in result.Errors)
    {
      var warning = _writeTargetWarnings.FirstOrDefault(w => w.Matches(error));
      if (warning.Label is null)
        blocking.Add(error);
      else
        warned[warning.Label].Add(error);
    }
    var warnings = _writeTargetWarnings
      .Select(w =>
      {
        var errors = warned[w.Label];
        return new CheckResult(
          CheckIds.FromLabel(w.Label),
          w.Label,
          CheckSeverity.Warn,
          errors.Count == 0 ? CheckOutcome.Passed : CheckOutcome.Failed,
          errors.Count == 0 ? null : string.Join("; ", errors.Select(e => e.Message)),
          ConditionSource: string.Empty,
          OffendingValues: []
        );
      })
      .ToArray();
    return new BuiltinCheckRun(new ValidationResult(blocking), warnings);
  }
}

/// <summary>
/// What one run of an item's built-in checks found.
/// </summary>
/// <param name="Probe">
/// The errors that fail built-in checks. Each belongs to one check by its
/// <see cref="ValidationErrorType"/>; an empty result means every built-in
/// check at the run's level passed.
/// </param>
/// <param name="Warnings">
/// The <see cref="CheckSeverity.Warn"/> checks the binding added beside the
/// built-in ones (<see cref="StructuralChecks{T}.WithWriteTargetWarning"/>),
/// passed or failed.
/// </param>
public sealed record BuiltinCheckRun(ValidationResult Probe, IReadOnlyList<CheckResult> Warnings)
{
  /// <summary>A run in which every built-in check passed.</summary>
  public static BuiltinCheckRun Passed { get; } = new(ValidationResult.Success(), []);
}

/// <summary>
/// An item that can report built-in checks (ADR 0012). It runs only the ones
/// it declares (<see cref="Builtins"/>), each at its resolved timings, before
/// the item's declared checks.
/// </summary>
public interface IHasBuiltinChecks
{
  /// <summary>The item's catalog label.</summary>
  string Label { get; }

  /// <summary>
  /// The built-in checks the item declared, with their timings. An item that
  /// declares none runs none. A wrapper forwards its inner item's.
  /// </summary>
  BuiltinCheckSet Builtins { get; }

  /// <summary>
  /// Probe the store for the built-in checks <paramref name="level"/> selects,
  /// whether or not the item declares them (the engine decides which results
  /// count, from <see cref="Builtins"/>):
  /// <see cref="InspectionLevel.Shallow"/> runs "should exist" and "should
  /// conform to the schema" on at most <paramref name="sampleSize"/> rows,
  /// <see cref="InspectionLevel.Deep"/> adds "every row should deserialize",
  /// and <see cref="InspectionLevel.Target"/> runs "write target should be
  /// reachable" alone. A failed effect means the probe itself couldn't run.
  /// </summary>
  FlowIO<BuiltinCheckRun> RunBuiltinChecks(InspectionLevel level, int sampleSize = 100);
}

/// <summary>Runs an item's built-in checks without knowing its type.</summary>
internal static class BuiltinCheckRuns
{
  /// <summary>
  /// <paramref name="item"/>'s built-in checks at <paramref name="level"/>;
  /// an item that reports none passes them.
  /// </summary>
  internal static FlowIO<BuiltinCheckRun> Of(
    object item,
    InspectionLevel level,
    int sampleSize = 100
  ) =>
    item is IHasBuiltinChecks reporting
      ? reporting.RunBuiltinChecks(level, sampleSize)
      : FlowIO.Pure(BuiltinCheckRun.Passed);

  /// <summary>The built-in checks <paramref name="item"/> declared; none for an item that reports none.</summary>
  internal static BuiltinCheckSet DeclaredBy(object item) =>
    item is IHasBuiltinChecks reporting ? reporting.Builtins : BuiltinCheckSet.Empty;

  /// <summary>
  /// The labels of the built-ins <paramref name="item"/> declared that run at
  /// one of <paramref name="timings"/>, given whether the run writes it.
  /// </summary>
  internal static IReadOnlyList<string> DeclaredAt(
    Catalog.IItem item,
    CheckAt timings,
    bool writtenByRun
  ) =>
    DeclaredBy(item)
      .At(
        timings,
        BuiltinChecks.RoleOf(
          item is Catalog.IHasBindingTraits bound
            ? bound.BindingTraits
            : Catalog.BindingTraits.Default,
          writtenByRun,
          configuration: item.StorageKind == CheckTimings.ConfigurationStorageKind
        )
      );
}
