using Flowthru.Data.Storage;

namespace Flowthru.Data.Quality;

/// <summary>
/// The labels of the built-in checks (ADR 0012): structural checks a binding
/// answers through the adapter's probes. They're opt-in: an item runs only the
/// ones it declares (<c>.CheckExists()</c>, <c>.CheckConformsToSchema()</c>,
/// <c>.CheckEveryRowDeserializes()</c>, <c>.CheckWriteTarget()</c>), each at
/// its own timings. They're reported and asserted like declared checks:
/// <c>report[label: BuiltinChecks.ShouldConformToSchema]</c>.
/// </summary>
/// <remarks>
/// <para>
/// The declared ones form a prerequisite chain: resource checks, then
/// <see cref="ShouldExist"/>, then <see cref="ShouldConformToSchema"/>, then
/// <see cref="EveryRowShouldDeserialize"/>, then
/// <see cref="WriteTargetShouldBeReachable"/>, then the declared checks. A
/// failed link marks every later check <see cref="CheckOutcome.Skipped"/>.
/// </para>
/// <para>
/// Timings (<see cref="Resolve(BuiltinCheckKind, CheckAt, ItemRole)"/>): built-ins probe the store, so they run
/// only at pre-flight or on demand. Without <c>at:</c>, exists and conforms run
/// on the pre-flight sample, deserializes on the full pre-flight tier (a sample
/// can't show that every row reads), and the write target on the sample tier
/// (its probe reads no rows). On an item the run writes, the stored data isn't
/// there to judge before the run, so the read-side built-ins run on demand.
/// </para>
/// </remarks>
public static class BuiltinChecks
{
  /// <summary>The stored data is there to read.</summary>
  public const string ShouldExist = "should exist";

  /// <summary>The stored data has the fields and format the item's schema declares.</summary>
  public const string ShouldConformToSchema = "should conform to the schema";

  /// <summary>Every stored row reads into the item's row type.</summary>
  public const string EveryRowShouldDeserialize = "every row should deserialize";

  /// <summary>The item's storage can be written to.</summary>
  public const string WriteTargetShouldBeReachable = "write target should be reachable";

  /// <summary>The timings any built-in can run at: pre-flight and on demand.</summary>
  public const CheckAt Timings = CheckTimings.PreFlight | CheckAt.OnDemand;

  /// <summary>
  /// An item's role for its built-in checks. As <see cref="CheckTimings.RoleOf"/>,
  /// except that a memory-bound item the run doesn't write is
  /// <see cref="ItemRole.Unwritten"/>: whatever the host put there before the
  /// run is there to probe. A memory-bound item the run writes is
  /// <see cref="ItemRole.Memory"/>, with no store to probe.
  /// </summary>
  public static ItemRole RoleOf(
    Catalog.BindingTraits traits,
    bool writtenByRun,
    bool configuration = false
  )
  {
    var role = CheckTimings.RoleOf(traits, writtenByRun, configuration);
    return role is ItemRole.Memory && !writtenByRun ? new ItemRole.Unwritten() : role;
  }

  /// <summary>
  /// Every timing that can happen for the built-in <paramref name="label"/> on
  /// an item in <paramref name="role"/> (<see cref="RoleOf"/>).
  /// </summary>
  /// <exception cref="ArgumentException"><paramref name="label"/> isn't a built-in check.</exception>
  public static CheckAt Possible(string label, ItemRole role) =>
    Possible(BuiltinCheckKind.Parse(label, nameof(label)), role);

  /// <summary>
  /// Every timing that can happen for the built-in <paramref name="kind"/> on
  /// an item in <paramref name="role"/> (<see cref="RoleOf"/>).
  /// </summary>
  public static CheckAt Possible(BuiltinCheckKind kind, ItemRole role)
  {
    ArgumentNullException.ThrowIfNull(kind);
    ArgumentNullException.ThrowIfNull(role);
    var writeTarget = !kind.ReadsStoredData;
    return role switch
    {
      // What a step writes to memory has no store to probe.
      ItemRole.Memory => CheckAt.Auto,
      // Configuration is never written.
      ItemRole.Configuration => writeTarget ? CheckAt.Auto : kind.PreFlight | CheckAt.OnDemand,
      ItemRole.Unwritten => kind.PreFlight | CheckAt.OnDemand,
      // Before the run, what a step will write isn't stored yet.
      ItemRole.Written => writeTarget ? kind.PreFlight | CheckAt.OnDemand : CheckAt.OnDemand,
    };
  }

  /// <summary>
  /// The timings the built-in <paramref name="label"/>, declared with
  /// <paramref name="declared"/>, runs at on an item in <paramref name="role"/>
  /// (see <see cref="Resolve(BuiltinCheckKind, CheckAt, ItemRole)"/>).
  /// </summary>
  /// <exception cref="ArgumentException"><paramref name="label"/> isn't a built-in check.</exception>
  public static ResolvedTimings Resolve(string label, CheckAt declared, ItemRole role) =>
    Resolve(BuiltinCheckKind.Parse(label, nameof(label)), declared, role);

  /// <summary>
  /// The timings the built-in <paramref name="kind"/>, declared with
  /// <paramref name="declared"/>, runs at on an item in <paramref name="role"/>.
  /// <see cref="CheckAt.Auto"/> picks the kind's
  /// <see cref="BuiltinCheckKind.AutoPreFlight"/> tier (the sample for exists,
  /// conforms and the write target; the full tier for deserializes), or on
  /// demand where pre-flight can't happen. An explicit set is narrowed to
  /// <see cref="Possible(BuiltinCheckKind, ItemRole)"/>, and the rest is
  /// reported unhonored.
  /// </summary>
  public static ResolvedTimings Resolve(BuiltinCheckKind kind, CheckAt declared, ItemRole role)
  {
    var possible = Possible(kind, role);
    if (declared != CheckAt.Auto)
      return new ResolvedTimings(declared & possible, declared & ~possible);
    var auto =
      (kind.AutoPreFlight & possible) != 0 ? kind.AutoPreFlight : possible & CheckAt.OnDemand;
    return new ResolvedTimings(auto, CheckAt.Auto);
  }

  /// <summary>
  /// Which built-in check an error <paramref name="probe"/> found belongs
  /// to. Bindings contribute the built-in checks as
  /// <see cref="StructuralChecks{T}"/>, answered by the adapter's probes
  /// (<c>ProbeSample</c>, <c>ProbeAllRows</c>, <c>ProbeWriteTarget</c>).
  /// </summary>
  internal static BuiltinCheckKind Classify(ValidationErrorType error, BuiltinProbe probe) =>
    (probe, error) switch
    {
      (BuiltinProbe.WriteTarget, _) => BuiltinCheckKind.WriteTargetReachable,
      (_, ValidationErrorType.NotFound) => BuiltinCheckKind.Exists,
      (BuiltinProbe.Sample, _) => BuiltinCheckKind.ConformsToSchema,
      (
        _,
        ValidationErrorType.SchemaMismatch
          or ValidationErrorType.TypeMismatch
          or ValidationErrorType.InvalidFormat
          or ValidationErrorType.EmptyDataset
      ) => BuiltinCheckKind.ConformsToSchema,
      _ => BuiltinCheckKind.EveryRowDeserializes,
    };

  /// <summary>
  /// Run the built-ins <paramref name="labels"/> names on
  /// <paramref name="item"/>, in chain order: one read probe (every row when
  /// "every row should deserialize" is among them, otherwise a sample of
  /// <paramref name="sampleSize"/> rows), then the write-target probe. A probe
  /// error fails the built-in it belongs to or, when that one isn't among
  /// <paramref name="labels"/>, the next one of the chain that is; errors past
  /// the last one are dropped, except a probe that threw, which fails the
  /// first declared one. Every check after the first failure is
  /// skipped. An item that reports no built-in checks passes them.
  /// </summary>
  internal static async Task<BuiltinOutcome> RunAsync(
    object item,
    IReadOnlyCollection<string> labels,
    int sampleSize,
    CancellationToken ct
  )
  {
    var results = new List<CheckResult>();
    CheckResult? failed = null;
    IReadOnlyList<ValidationError> failedErrors = [];

    var declared = BuiltinCheckKind.All.Where(k => labels.Contains(k.Label)).ToArray();
    var read = declared.Where(k => k.ReadsStoredData).ToArray();
    if (read.Length > 0)
    {
      var probe = read.Any(k => k.Probe == BuiltinProbe.AllRows)
        ? BuiltinProbe.AllRows
        : BuiltinProbe.Sample;
      var run = await BuiltinCheckRuns.Of(item, probe, sampleSize).Run(ct).ConfigureAwait(false);
      if (run is EffResult<BuiltinCheckRun>.Failure readFailure)
        return BuiltinOutcome.ProbeFailed(readFailure.Error.Message);
      var readRun = ((EffResult<BuiltinCheckRun>.Success)run).Value;
      var errors = readRun.Probe.Errors;
      foreach (var kind in read)
        Settle(kind, errors.Where(e => Owner(e, probe, read) == kind).ToArray());
      // The binding's read warnings (StructuralChecks.WithReadWarning) report
      // beside the read-side built-ins that ran the probe.
      results.AddRange(readRun.Warnings);
    }

    if (declared.FirstOrDefault(k => !k.ReadsStoredData) is { } writeTarget)
    {
      if (failed is not null)
      {
        Settle(writeTarget, []);
      }
      else
      {
        var run = await BuiltinCheckRuns
          .Of(item, BuiltinProbe.WriteTarget)
          .Run(ct)
          .ConfigureAwait(false);
        if (run is EffResult<BuiltinCheckRun>.Failure targetFailure)
          return BuiltinOutcome.ProbeFailed(targetFailure.Error.Message);
        var target = ((EffResult<BuiltinCheckRun>.Success)run).Value;
        Settle(writeTarget, target.Probe.Errors.ToArray());
        results.AddRange(target.Warnings);
      }
    }
    return new BuiltinOutcome(results, failed, failedErrors, null);

    void Settle(BuiltinCheckKind kind, ValidationError[] errors)
    {
      var label = kind.Label;
      if (failed is not null)
      {
        results.Add(Prerequisites.Skip(Result(label, CheckOutcome.Skipped, null), failed));
        return;
      }
      var result =
        errors.Length == 0
          ? Result(label, CheckOutcome.Passed, null)
          : Result(label, CheckOutcome.Failed, string.Join("; ", errors.Select(e => e.Message)));
      if (result.Failed)
      {
        failed = result;
        failedErrors = errors;
      }
      results.Add(result);
    }
  }

  /// <summary>
  /// The read-side built-in among <paramref name="declared"/> that owns
  /// <paramref name="error"/>: the one it classifies as, or the next one of the
  /// chain after it; <c>null</c> when it falls past the last. An unclassified
  /// error (<see cref="ValidationErrorType.InspectionFailure"/>: the probe
  /// threw) says nothing about which link broke, so the first declared one owns it.
  /// </summary>
  private static BuiltinCheckKind? Owner(
    ValidationError error,
    BuiltinProbe probe,
    BuiltinCheckKind[] declared
  )
  {
    if (error.ErrorType == ValidationErrorType.InspectionFailure)
      return declared.FirstOrDefault();
    var position = Classify(error.ErrorType, probe).Order;
    return declared.FirstOrDefault(kind => kind.Order >= position);
  }

  /// <summary>
  /// The built-ins <paramref name="labels"/> names when the probe couldn't run
  /// at all: the first fails with <paramref name="why"/>, and the rest are
  /// skipped behind it. No labels, no failure.
  /// </summary>
  internal static BuiltinOutcome Unprobed(IReadOnlyList<string> labels, string why)
  {
    if (labels.Count == 0)
      return new BuiltinOutcome([], null, [], null);
    var failed = Result(labels[0], CheckOutcome.Failed, why);
    var rest = labels
      .Skip(1)
      .Select(l => Prerequisites.Skip(Result(l, CheckOutcome.Skipped, null), failed));
    return new BuiltinOutcome([failed, .. rest], failed, [], null);
  }

  /// <summary>
  /// The built-ins <paramref name="labels"/> names, every one skipped because
  /// <paramref name="prerequisite"/> (a resource check) failed.
  /// </summary>
  internal static IReadOnlyList<CheckResult> Skipped(
    IEnumerable<string> labels,
    CheckResult prerequisite
  ) =>
    labels
      .Select(label => Prerequisites.Skip(Result(label, CheckOutcome.Skipped, null), prerequisite))
      .ToArray();

  private static CheckResult Result(string label, CheckOutcome outcome, string? detail) =>
    new(
      CheckIds.FromLabel(label),
      label,
      CheckSeverity.Error,
      outcome,
      detail,
      ConditionSource: string.Empty,
      OffendingValues: []
    );
}

/// <summary>What running an item's declared built-in checks found.</summary>
/// <param name="Results">
/// Each built-in's result in chain order, the binding's read warnings after the
/// read-side ones and its write-target warnings after the write target.
/// </param>
/// <param name="Failed">The first built-in that failed; <c>null</c> when none did.</param>
/// <param name="FailedErrors">The probe errors that failed <paramref name="Failed"/>.</param>
/// <param name="ProbeFailure">
/// Why a probe couldn't run at all; <c>null</c> when every probe ran. When set,
/// <paramref name="Results"/> is empty.
/// </param>
internal sealed record BuiltinOutcome(
  IReadOnlyList<CheckResult> Results,
  CheckResult? Failed,
  IReadOnlyList<ValidationError> FailedErrors,
  string? ProbeFailure
)
{
  internal static BuiltinOutcome ProbeFailed(string message) => new([], null, [], message);
}

/// <summary>
/// A built-in check an item declared (ADR 0012; opt-in since 2026-11-30), with
/// the timings it asked for.
/// </summary>
/// <param name="Kind">Which of the four built-ins it is.</param>
/// <param name="At">
/// Its <c>at:</c>; <see cref="CheckAt.Auto"/> resolves per
/// <see cref="BuiltinChecks.Resolve(BuiltinCheckKind, CheckAt, ItemRole)"/>.
/// </param>
public sealed record BuiltinCheck(BuiltinCheckKind Kind, CheckAt At)
{
  /// <summary>The built-in labelled <paramref name="label"/>, declared with <paramref name="at"/>.</summary>
  /// <exception cref="ArgumentException"><paramref name="label"/> isn't a built-in check.</exception>
  public BuiltinCheck(string label, CheckAt at)
    : this(BuiltinCheckKind.Parse(label, nameof(label)), at) { }

  /// <summary>One of the <see cref="BuiltinChecks"/> labels.</summary>
  public string Label => Kind.Label;

  /// <summary>The check's id: its kebab-case label.</summary>
  public string Id => CheckIds.FromLabel(Label);

  /// <summary>The timings it runs at on an item in <paramref name="role"/>.</summary>
  public ResolvedTimings Resolve(ItemRole role) => BuiltinChecks.Resolve(Kind, At, role);

  /// <summary>
  /// This check declared inside a <c>CheckGroup(at: …)</c>: its own set
  /// narrowed by the group's, as for a declared check.
  /// </summary>
  /// <exception cref="ArgumentException">The two sets share no timing.</exception>
  internal BuiltinCheck InGroup(CheckAt group)
  {
    var narrowed =
      At == CheckAt.Auto ? group
      : group == CheckAt.Auto ? At
      : At & group;
    if (At != CheckAt.Auto && group != CheckAt.Auto && narrowed == CheckAt.Auto)
      throw new ArgumentException(
        $"Built-in check '{Label}' declares at: {At}, which shares no timing with its group's "
          + $"at: {group}; it would run nowhere. Drop one of the two sets or move the check out "
          + "of the group.",
        nameof(group)
      );
    return this with { At = narrowed };
  }
}

/// <summary>
/// The built-in checks one item declared, in chain order. Immutable: adding
/// one returns a new set. Carried by the item anchor through every chain
/// method and onto the declared item.
/// </summary>
public sealed class BuiltinCheckSet : IReadOnlyList<BuiltinCheck>
{
  private readonly BuiltinCheck[] _checks;

  private BuiltinCheckSet(BuiltinCheck[] checks)
  {
    _checks = checks;
  }

  /// <summary>No built-in checks: what an item runs unless it declares some.</summary>
  public static BuiltinCheckSet Empty { get; } = new([]);

  /// <inheritdoc/>
  public int Count => _checks.Length;

  /// <inheritdoc/>
  public BuiltinCheck this[int index] => _checks[index];

  /// <summary>The declared built-in labelled <paramref name="label"/>, or <c>null</c>.</summary>
  public BuiltinCheck? Find(string label) => _checks.FirstOrDefault(c => c.Label == label);

  /// <summary>This set with <paramref name="check"/> added, kept in chain order.</summary>
  /// <exception cref="ArgumentException">The item already declares <paramref name="check"/>'s kind.</exception>
  internal BuiltinCheckSet Add(BuiltinCheck check)
  {
    ArgumentNullException.ThrowIfNull(check);
    if (Find(check.Label) is not null)
      throw new ArgumentException(
        $"The item already declares the built-in check \"{check.Label}\"; declare it once, "
          + "with every timing it needs in at:.",
        nameof(check)
      );
    return new([.. _checks.Append(check).OrderBy(c => c.Kind.Order)]);
  }

  /// <summary>
  /// The labels of the declared built-ins that run at one of
  /// <paramref name="timings"/> on an item in <paramref name="role"/>, in chain order.
  /// </summary>
  internal IReadOnlyList<string> At(CheckAt timings, ItemRole role) =>
    _checks.Where(c => (c.Resolve(role).At & timings) != 0).Select(c => c.Label).ToArray();

  /// <inheritdoc/>
  public IEnumerator<BuiltinCheck> GetEnumerator() =>
    ((IEnumerable<BuiltinCheck>)_checks).GetEnumerator();

  System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
}

/// <summary>The prerequisite chain's skip rule.</summary>
internal static class Prerequisites
{
  /// <summary>
  /// <paramref name="check"/> marked <see cref="CheckOutcome.Skipped"/>
  /// because <paramref name="prerequisite"/> failed.
  /// </summary>
  internal static CheckResult Skip(CheckResult check, CheckResult prerequisite) =>
    check with
    {
      Outcome = CheckOutcome.Skipped,
      Detail = Because(prerequisite.Label),
      OffendingValues = [],
    };

  /// <summary>The detail a skipped check reports.</summary>
  internal static string Because(string failedLabel) => $"skipped: \"{failedLabel}\" failed";

  /// <summary>
  /// True when a failure of <paramref name="result"/> should skip the checks
  /// after it. Only <see cref="CheckSeverity.Error"/> failures do: a
  /// <see cref="CheckSeverity.Warn"/> failure lets the run continue, so the
  /// later checks still have something to judge.
  /// </summary>
  internal static bool Blocks(CheckResult result) =>
    result.Failed && result.Severity == CheckSeverity.Error;
}
