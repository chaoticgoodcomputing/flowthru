namespace Flowthru.Data.Quality;

/// <summary>
/// Which of the four built-in checks (ADR 0012) a check is. A closed sum:
/// each case carries its label, the pre-flight tiers it can run at, the tier
/// it picks by default, and the adapter probe that answers it, so consumers
/// read those from the case rather than switching on label strings. Consume
/// it with an exhaustive <c>switch</c> (FT0001) where a case needs behavior
/// of its own.
/// </summary>
/// <remarks>
/// The cases are listed in <see cref="All"/> in prerequisite-chain order:
/// exists, conforms, deserializes, write target. The singletons
/// (<see cref="Exists"/>, …) are the usual way to name one; a case is a
/// record without state, so a fresh instance equals its singleton.
/// </remarks>
public abstract record BuiltinCheckKind
{
  private BuiltinCheckKind(
    string label,
    int order,
    CheckAt preFlight,
    CheckAt autoPreFlight,
    BuiltinProbe probe
  )
  {
    Label = label;
    Order = order;
    PreFlight = preFlight;
    AutoPreFlight = autoPreFlight;
    Probe = probe;
  }

  /// <summary>The check's label, one of the <see cref="BuiltinChecks"/> constants.</summary>
  public string Label { get; }

  /// <summary>The check's id: its kebab-case label.</summary>
  public string Id => CheckIds.FromLabel(Label);

  /// <summary>The check's position in the prerequisite chain, from 0.</summary>
  public int Order { get; }

  /// <summary>The pre-flight tiers the check can run at.</summary>
  public CheckAt PreFlight { get; }

  /// <summary>The pre-flight tier <see cref="CheckAt.Auto"/> picks when pre-flight can happen.</summary>
  public CheckAt AutoPreFlight { get; }

  /// <summary>
  /// The adapter probe that answers the check on its own. Several read-side
  /// checks declared together share one read probe: every row when any of
  /// them needs <see cref="BuiltinProbe.AllRows"/>.
  /// </summary>
  public BuiltinProbe Probe { get; }

  /// <summary>True when the check judges the stored data (every case but the write target).</summary>
  public bool ReadsStoredData => Probe != BuiltinProbe.WriteTarget;

  /// <summary>The stored data is there to read.</summary>
  public sealed record ShouldExist()
    : BuiltinCheckKind(
      BuiltinChecks.ShouldExist,
      0,
      CheckTimings.PreFlight,
      CheckAt.PreFlightSample,
      BuiltinProbe.Sample
    );

  /// <summary>The stored data has the fields and format the item's schema declares.</summary>
  public sealed record ShouldConformToSchema()
    : BuiltinCheckKind(
      BuiltinChecks.ShouldConformToSchema,
      1,
      CheckTimings.PreFlight,
      CheckAt.PreFlightSample,
      BuiltinProbe.Sample
    );

  /// <summary>
  /// Every stored row reads into the item's row type. Only the full
  /// pre-flight tier: a sample can show a row that doesn't read, never that
  /// every row does.
  /// </summary>
  public sealed record EveryRowShouldDeserialize()
    : BuiltinCheckKind(
      BuiltinChecks.EveryRowShouldDeserialize,
      2,
      CheckAt.PreFlightFull,
      CheckAt.PreFlightFull,
      BuiltinProbe.AllRows
    );

  /// <summary>
  /// The item's storage can be written to. Its probe reads no rows, so it runs
  /// on the sample tier by default.
  /// </summary>
  public sealed record WriteTargetShouldBeReachable()
    : BuiltinCheckKind(
      BuiltinChecks.WriteTargetShouldBeReachable,
      3,
      CheckTimings.PreFlight,
      CheckAt.PreFlightSample,
      BuiltinProbe.WriteTarget
    );

  /// <summary>"Should exist".</summary>
  public static BuiltinCheckKind Exists { get; } = new ShouldExist();

  /// <summary>"Should conform to the schema".</summary>
  public static BuiltinCheckKind ConformsToSchema { get; } = new ShouldConformToSchema();

  /// <summary>"Every row should deserialize".</summary>
  public static BuiltinCheckKind EveryRowDeserializes { get; } = new EveryRowShouldDeserialize();

  /// <summary>"Write target should be reachable".</summary>
  public static BuiltinCheckKind WriteTargetReachable { get; } = new WriteTargetShouldBeReachable();

  /// <summary>Every built-in, in prerequisite-chain order.</summary>
  public static IReadOnlyList<BuiltinCheckKind> All { get; } =
    [Exists, ConformsToSchema, EveryRowDeserializes, WriteTargetReachable];

  /// <summary>The built-in labelled <paramref name="label"/>; <c>null</c> when none is.</summary>
  public static BuiltinCheckKind? FromLabel(string label) =>
    All.FirstOrDefault(k => string.Equals(k.Label, label, StringComparison.Ordinal));

  /// <summary>The built-in labelled <paramref name="label"/>.</summary>
  /// <exception cref="ArgumentException">No built-in is labelled <paramref name="label"/>.</exception>
  internal static BuiltinCheckKind Parse(string label, string paramName) =>
    FromLabel(label)
    ?? throw new ArgumentException($"\"{label}\" isn't a built-in check.", paramName);
}
