using Flowthru.Data.Catalog;
using Flowthru.Data.Schema;

namespace Flowthru.Data.Quality;

/// <summary>
/// The moments a check can run at. A check runs at a set of them,
/// declared with <c>at:</c>; without one it is <see cref="Auto"/> and the
/// engine derives the set from the item's role and binding.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="Auto"/> is a flag like the others, so it combines additively:
/// <c>CheckAt.Auto | CheckAt.OnDemand</c> runs at the derived timings and on
/// demand. A set without <see cref="Auto"/> is exactly the timings it names,
/// and an empty set (<c>0</c>) is no timing at all.
/// The derived timings never include <see cref="OnDemand"/>, for checks,
/// observations and built-in checks alike: <c>flowthru check</c> runs only
/// what asks for it.
/// </para>
/// <para>
/// Each member has a serialized name, so a single timing can be recorded
/// (an invalid mark's <see cref="Caching.MarkedFailure.Timing"/>). A
/// combination that isn't a member has none.
/// </para>
/// </remarks>
[Flags]
public enum CheckAt
{
  /// <summary>Pre-flight, on a sample of the stored rows (<c>--validation-depth shallow</c> and deeper).</summary>
  /// <remarks>
  /// Only the sample is read when the binding streams rows and the item is
  /// declared as <c>IEnumerable&lt;TRow&gt;</c>. An item declared as
  /// <c>List&lt;TRow&gt;</c>, <c>TRow[]</c> or <c>IReadOnlyList&lt;TRow&gt;</c>
  /// is loaded whole and the sample taken from it.
  /// </remarks>
  [SerializedEnum("pre-flight-sample")]
  PreFlightSample = 1 << 0,

  /// <summary>Pre-flight, on every stored row (<c>--validation-depth deep</c>).</summary>
  [SerializedEnum("pre-flight-full")]
  PreFlightFull = 1 << 1,

  /// <summary>The value a step returned, before anything is saved.</summary>
  [SerializedEnum("before-write")]
  BeforeWrite = 1 << 2,

  /// <summary>What the store holds after the save.</summary>
  [SerializedEnum("after-write")]
  AfterWrite = 1 << 3,

  /// <summary>What the store holds when a step loads it.</summary>
  [SerializedEnum("before-read")]
  BeforeRead = 1 << 4,

  /// <summary>Outside any run: <c>flowthru check</c>, run by cron or CI.</summary>
  [SerializedEnum("on-demand")]
  OnDemand = 1 << 5,

  /// <summary>
  /// The timings the engine derives from the item's role in the run and its
  /// binding's traits (<see cref="CheckTimings.Resolve"/>): what a check
  /// without <c>at:</c> runs at. Combine it with other timings to add them:
  /// <c>CheckAt.Auto | CheckAt.OnDemand</c>. It never derives
  /// <see cref="OnDemand"/>.
  /// </summary>
  [SerializedEnum("auto")]
  Auto = 1 << 6,

  /// <summary>Shorthand for <see cref="BeforeWrite"/> | <see cref="AfterWrite"/>.</summary>
  [SerializedEnum("promise")]
  Promise = BeforeWrite | AfterWrite,
}

/// <summary>What a check judges: one row, the whole dataset, or a single value.</summary>
public enum CheckKind
{
  /// <summary><c>.CheckEach(…)</c>: each row on its own.</summary>
  Row = 0,

  /// <summary><c>.Check(r =&gt; r.Metric()…)</c> on a row item: a fold over every row.</summary>
  Dataset = 1,

  /// <summary><c>.Check(value =&gt; …)</c> on a single-value item.</summary>
  Value = 2,

  /// <summary>
  /// A built-in check (<c>.CheckExists()</c> and the like), answered
  /// by the adapter's probes. Its timings depend on which built-in it is, so
  /// they resolve through <see cref="BuiltinChecks.Resolve(BuiltinCheckKind, CheckAt, ItemRole)"/>, not
  /// <see cref="CheckTimings.Resolve"/>.
  /// </summary>
  Builtin = 3,
}

/// <summary>
/// An item's role in a run, which decides the timings that can happen. A
/// closed sum: consume it with an exhaustive <c>switch</c> (FT0001) or
/// <see cref="Match{TResult}"/>, so a new role is a compile error at every
/// consumer rather than a runtime throw.
/// </summary>
public abstract record ItemRole
{
  private ItemRole() { }

  /// <summary>
  /// A value already loaded into <c>IConfiguration</c>: checked at pre-flight,
  /// from <c>Hermetic</c> depth up.
  /// </summary>
  public sealed record Configuration : ItemRole;

  /// <summary>An item the run reads but no step writes (a raw input, a cached output).</summary>
  public sealed record Unwritten : ItemRole;

  /// <summary>An item a step in the run writes to a store.</summary>
  public sealed record Written : ItemRole;

  /// <summary>
  /// An item bound in memory: every timing after the write sees the same
  /// reference, so only <see cref="CheckAt.BeforeWrite"/> happens.
  /// </summary>
  public sealed record Memory : ItemRole;

  /// <summary>Terminal pattern match over the four roles.</summary>
  public TResult Match<TResult>(
    Func<TResult> onConfiguration,
    Func<TResult> onUnwritten,
    Func<TResult> onWritten,
    Func<TResult> onMemory
  ) =>
    this switch
    {
      Configuration => onConfiguration(),
      Unwritten => onUnwritten(),
      Written => onWritten(),
      Memory => onMemory(),
    };
}

/// <summary>
/// A check's resolved timings: the cells it runs at, and the explicitly
/// requested cells that can't happen for this item.
/// </summary>
/// <param name="At">The timings the check runs at.</param>
/// <param name="Unhonored">
/// Timings the check asked for with <c>at:</c> that the item's role or binding
/// rules out; <see cref="CheckTimings.None"/> when every request is
/// honored. Only explicit timings count: <see cref="CheckAt.Auto"/> derives
/// what can happen, so it is never unhonored. The engine reports these instead
/// of silently ignoring them.
/// </param>
public readonly record struct ResolvedTimings(CheckAt At, CheckAt Unhonored);

/// <summary>Resolves a check's <c>at:</c> against an item's role and binding.</summary>
public static class CheckTimings
{
  /// <summary>Both pre-flight tiers.</summary>
  public const CheckAt PreFlight = CheckAt.PreFlightSample | CheckAt.PreFlightFull;

  /// <summary>
  /// No timing: what a resolved set holds when nothing runs, and what
  /// <see cref="ResolvedTimings.Unhonored"/> holds when every request is honored.
  /// </summary>
  public const CheckAt None = 0;

  /// <summary>
  /// The timings a check runs at. The <see cref="CheckAt.Auto"/> flag adds
  /// the timings derived from the item's role and binding; the explicit flags
  /// beside it are narrowed to the cells the item's role and binding allow,
  /// and never widened.
  /// </summary>
  /// <param name="kind">What the check judges.</param>
  /// <param name="declared">The check's <c>at:</c>.</param>
  /// <param name="role">The item's role in the run.</param>
  /// <param name="traits">The item's binding traits in the selected environment.</param>
  public static ResolvedTimings Resolve(
    CheckKind kind,
    CheckAt declared,
    ItemRole role,
    BindingTraits traits
  )
  {
    ArgumentNullException.ThrowIfNull(traits);
    RejectBuiltin(kind);
    var derived = Derives(declared) ? Auto(kind, role, traits) : None;
    var requested = Explicit(declared);

    // What a memory binding holds after the write is the reference the step
    // returned, so its AfterWrite is its BeforeWrite. Only AfterWrite
    // collapses: an explicit BeforeRead stays a request the item
    // can't honor, and is reported like any other.
    if (role is ItemRole.Memory && (requested & CheckAt.AfterWrite) != 0)
      requested = (requested & ~CheckAt.AfterWrite) | CheckAt.BeforeWrite;

    var possible = Possible(kind, role);
    return new ResolvedTimings(derived | (requested & possible), requested & ~possible);
  }

  /// <summary><c>true</c> when <paramref name="declared"/> holds the <see cref="CheckAt.Auto"/> flag.</summary>
  public static bool Derives(CheckAt declared) => (declared & CheckAt.Auto) != 0;

  /// <summary>The timings <paramref name="declared"/> names explicitly: every flag but <see cref="CheckAt.Auto"/>.</summary>
  public static CheckAt Explicit(CheckAt declared) => declared & ~CheckAt.Auto;

  /// <summary>
  /// The set a check declared as <paramref name="own"/> inside a
  /// <c>CheckGroup(at: <paramref name="group"/>)</c> runs at: the timings both
  /// sets resolve to. A side that is exactly <see cref="CheckAt.Auto"/> leaves
  /// the other alone; two sets that both hold <see cref="CheckAt.Auto"/> share
  /// it and the explicit timings they have in common.
  /// </summary>
  /// <exception cref="ArgumentException">
  /// The two sets share no timing, so the check would run nowhere; or only one
  /// of them holds <see cref="CheckAt.Auto"/> and the other names a timing
  /// outside its explicit ones, so the intersection depends on the item's role
  /// in each run and can't be declared.
  /// </exception>
  internal static CheckAt WithinGroup(CheckAt own, CheckAt group, string label)
  {
    if (own == CheckAt.Auto)
      return group;
    if (group == CheckAt.Auto)
      return own;
    var ownExplicit = Explicit(own);
    var groupExplicit = Explicit(group);
    if (Derives(own) && Derives(group))
      return CheckAt.Auto | (ownExplicit & groupExplicit);
    if (!Derives(own) && !Derives(group))
    {
      if ((ownExplicit & groupExplicit) == None)
        throw new ArgumentException(
          $"Check '{label}' declares at: {own}, which shares no timing with its group's at: "
            + $"{group}; it would run nowhere. Drop one of the two sets or move the check out "
            + "of the group.",
          nameof(group)
        );
      return ownExplicit & groupExplicit;
    }
    // One side derives, the other names timings: they meet exactly when the
    // named ones are among the deriving side's explicit ones.
    var (named, beside) = Derives(own)
      ? (groupExplicit, ownExplicit)
      : (ownExplicit, groupExplicit);
    if ((named & ~beside) == None)
      return named;
    throw new ArgumentException(
      $"Check '{label}' declares at: {own} inside a group with at: {group}. Whether Auto "
        + "includes the timings only one side names depends on the item's role in the run, so "
        + "the set can't be declared this way. Name the timings on both sides, or put Auto on "
        + "both.",
      nameof(group)
    );
  }

  /// <summary>
  /// The storage kind (<c>IItem.StorageKind</c>) of an item bound to
  /// <c>IConfiguration</c>.
  /// </summary>
  public const string ConfigurationStorageKind = "configuration";

  /// <summary>
  /// The role of an item: <see cref="ItemRole.Configuration"/> for a value
  /// bound to configuration, <see cref="ItemRole.Memory"/> when its binding
  /// keeps it in memory, otherwise whether the run writes it.
  /// </summary>
  public static ItemRole RoleOf(BindingTraits traits, bool writtenByRun, bool configuration = false)
  {
    ArgumentNullException.ThrowIfNull(traits);
    if (configuration)
      return new ItemRole.Configuration();
    if (traits.InMemory)
      return new ItemRole.Memory();
    return writtenByRun ? new ItemRole.Written() : new ItemRole.Unwritten();
  }

  /// <summary>Every timing that can happen for a check of <paramref name="kind"/> on an item in <paramref name="role"/>.</summary>
  /// <exception cref="ArgumentException">
  /// <paramref name="kind"/> is <see cref="CheckKind.Builtin"/>; use <see cref="BuiltinChecks.Possible(BuiltinCheckKind, ItemRole)"/>.
  /// </exception>
  public static CheckAt Possible(CheckKind kind, ItemRole role)
  {
    RejectBuiltin(kind);
    // A sample can show that duplicates exist, never that none do.
    var preFlight = kind == CheckKind.Dataset ? CheckAt.PreFlightFull : PreFlight;
    return role switch
    {
      ItemRole.Configuration => preFlight | CheckAt.BeforeRead | CheckAt.OnDemand,
      ItemRole.Unwritten => preFlight | CheckAt.BeforeRead | CheckAt.OnDemand,
      ItemRole.Written => CheckAt.BeforeWrite
        | CheckAt.AfterWrite
        | CheckAt.BeforeRead
        | CheckAt.OnDemand,
      ItemRole.Memory => CheckAt.BeforeWrite,
    };
  }

  private static void RejectBuiltin(CheckKind kind)
  {
    if (kind == CheckKind.Builtin)
      throw new ArgumentException(
        "A built-in check's timings depend on which built-in it is; resolve them with "
          + "BuiltinChecks.Resolve(label, at, role).",
        nameof(kind)
      );
  }

  /// <summary>The timings <see cref="CheckAt.Auto"/> derives for a check of <paramref name="kind"/>.</summary>
  private static CheckAt Auto(CheckKind kind, ItemRole role, BindingTraits traits)
  {
    var preFlight = kind == CheckKind.Dataset ? CheckAt.PreFlightFull : CheckAt.PreFlightSample;
    return role switch
    {
      ItemRole.Configuration => preFlight,
      ItemRole.Unwritten => preFlight | CheckAt.BeforeRead,
      ItemRole.Written => traits.WriteMode != WriteMode.Overwrite || traits.LossyRoundTrip
        ? CheckAt.Promise
        : CheckAt.BeforeWrite,
      ItemRole.Memory => CheckAt.BeforeWrite,
    };
  }
}
