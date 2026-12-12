using Flowthru.Data.Catalog;
using Flowthru.Data.Schema;

namespace Flowthru.Data.Quality;

/// <summary>
/// The moments a check can run at. A check runs at a set of them,
/// declared with <c>at:</c>; without one it is <see cref="Auto"/> and the
/// engine derives the set from the item's role and binding.
/// </summary>
/// <remarks>
/// Each member has a serialized name, so a single timing can be recorded
/// (an invalid mark's <see cref="Caching.MarkedFailure.Timing"/>). A
/// combination that isn't a member has none.
/// </remarks>
[Flags]
public enum CheckAt
{
  /// <summary>
  /// No explicit set: the engine resolves the timings from the item's role in
  /// the run and its binding's traits (<see cref="CheckTimings.Resolve"/>).
  /// </summary>
  [SerializedEnum("auto")]
  Auto = 0,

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
/// rules out; <see cref="CheckAt.Auto"/> (no flags) when every request is
/// honored. The engine reports these instead of silently ignoring them.
/// </param>
public readonly record struct ResolvedTimings(CheckAt At, CheckAt Unhonored);

/// <summary>Resolves a check's <c>at:</c> against an item's role and binding.</summary>
public static class CheckTimings
{
  /// <summary>Both pre-flight tiers.</summary>
  public const CheckAt PreFlight = CheckAt.PreFlightSample | CheckAt.PreFlightFull;

  /// <summary>
  /// The timings a check runs at. <see cref="CheckAt.Auto"/> resolves from
  /// the item's role and binding; an explicit set is narrowed to the cells the item's
  /// role and binding allow, and never widened.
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
    if (declared == CheckAt.Auto)
      return new ResolvedTimings(Auto(kind, role, traits), CheckAt.Auto);

    // What a memory binding holds after the write is the reference the step
    // returned, so its AfterWrite is its BeforeWrite. Only AfterWrite
    // collapses: an explicit BeforeRead stays a request the item
    // can't honor, and is reported like any other.
    if (role is ItemRole.Memory && (declared & CheckAt.AfterWrite) != 0)
      declared = (declared & ~CheckAt.AfterWrite) | CheckAt.BeforeWrite;

    var possible = Possible(kind, role);
    return new ResolvedTimings(declared & possible, declared & ~possible);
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
