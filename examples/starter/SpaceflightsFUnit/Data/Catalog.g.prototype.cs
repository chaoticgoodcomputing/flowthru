// PROTOTYPE — ILLUSTRATIVE GENERATOR OUTPUT. Not real source; never compiled.
//
// This is roughly what the Catalog source generator would emit for this
// example, written out by hand so the surface can be reviewed. The guard keeps
// it out of any build.
#if FLOWTHRU_PROTOTYPE_ILLUSTRATION

namespace SpaceflightsFUnit.Data
{
  // ── 1. (No binding profile base) ────────────────────────────────────────
  //
  // An earlier draft generated an abstract CatalogBindings class here, one
  // member per item, for binding profiles to override. Bindings now live on
  // the items themselves (`.Bind(…)`), so nothing is generated for them.

  // ── 2. (No check constants) ─────────────────────────────────────────────
  //
  // An earlier draft generated Checks.<Item>.<PascalCaseMessage> constants
  // here. They're gone: tests name checks by their exact message, Gherkin-style
  // ([Fails(label: "ids should be unique")]). See "Item tests" in PROTOTYPE.md.
  //
  // What the generator still derives from each literal message is the
  // kebab-case id used by reports and ODCS export (ids-should-be-unique).
  //
  // Analyzer checks on messages (planned):
  //   - must be a literal, unique within its item;
  //   - should contain "should" (info-level, like Rust's style guidance);
  //   - must not repeat the item's own name ("companies ids should…");
  //   - every message named in [Fails]/[Passes]/[Skips] must exist on the
  //     test class's item, with a "did you mean" code fix;
  //   - every declared check should appear in at least one [Fails].
}

namespace Flowthru.Data.Quality
{
  // ── 3. Built-in checks (ship in Core, not generated) ─────────────────────
  //
  // What used to be InspectShallow / InspectDeep / InspectTarget, now reported
  // as checks alongside the user's. A binding contributes them; the user
  // doesn't declare them. Dependencies make later checks Skipped (not Failed)
  // when an earlier one fails:
  //
  //   exists ─▶ schema-conforms ─▶ deserializes ─▶ every declared check
  //
  //   target-reachable   (outputs only; replaces InspectTarget)
  //
  // Their constants keep short hand-picked names (framework API) and are
  // `const string`, so they can appear in [Fails(label: …)] / [Skips(label: …)]. Their
  // messages follow the same "should" style as user checks, so a report reads
  // uniformly: "Companies: should conform to the schema (missing column
  // iata_approved)".
  public static class BuiltinChecks
  {
    public const string Exists = "should exist";                               // Shallow
    public const string SchemaConforms = "should conform to the schema";       // Shallow: header / file schema ⊇ declared fields
    public const string Deserializes = "every row should deserialize";         // Shallow on a sample, Deep on every row
    public const string TargetReachable = "write target should be reachable";  // Shallow, write targets only
  }
}

namespace Flowthru.Data.Quality
{
  // ── 4. Check timings (ship in Core, not generated) ──────────────────────
  //
  // Each check runs at a *set* of timings. A check's set is its row in the
  // checks × timings matrix (see "Checks × timings" in PROTOTYPE.md).
  //
  // Streaming and caching aren't timings:
  //   - Streaming is a mode of BeforeWrite / BeforeRead when a transfer
  //     streams. Row checks run per row; dataset checks are folds that settle
  //     at end of stream.
  //   - The check cache makes a check selected at several timings run once per
  //     item fingerprint.
  // Testing isn't a timing either: FUnit evaluates every check against the
  // fixture regardless of `at`.
  [Flags]
  public enum CheckAt
  {
    /// No explicit set; the engine picks (see below). The default for `at:`.
    Auto = 0,

    PreFlightSample = 1 << 0, // pre-flight on a sample (was Shallow); row checks only
    PreFlightFull   = 1 << 1, // pre-flight on every row (was Deep)
    BeforeWrite     = 1 << 2, // the value a step returned, before Save
    AfterWrite      = 1 << 3, // what the store holds after Save (a gate if the binding can stage writes)
    BeforeRead      = 1 << 4, // what the store holds when a step loads it
    OnDemand        = 1 << 5, // `flowthru check --env …`, run by cron / CI

    Promise = BeforeWrite | AfterWrite,
  }

  // Auto resolves from facts the engine already has:
  //   - Configuration items:       pre-flight.
  //   - Items no flow writes:      PreFlightSample (row checks) or
  //                                PreFlightFull (dataset checks), plus BeforeRead.
  //   - Items a flow writes:       BeforeWrite, plus AfterWrite when the binding
  //                                is lossy or appends/merges (binding traits).
  //   - Memory-bound items:        BeforeWrite only; AfterWrite and BeforeRead
  //                                see the same (immutable) reference.
  //
  // An explicit set narrows; it never forces an impossible cell. The engine
  // drops cells that can't happen and reports explicit requests it can't honor:
  //   - BeforeWrite/AfterWrite on an item constrained CanWrite = false  → analyzer
  //   - PreFlightSample on a dataset check                              → analyzer
  //   - a streamed transfer of an item with a non-streamable check      → hermetic pre-flight
  //     (none exist while dataset checks are limited to the builder's folds)
  //   - AfterWrite on a Memory binding                                  → silently collapses into BeforeWrite
  //
  // Anchor type: one type, ItemAnchor<T, TEnv>, so chaining never loses the
  // environment (found in the compile spike). `Item.Of<T>` gives
  // TEnv = SingleEnvironment; inside a CatalogAbstract<TEnv>, a protected
  // static `Item` property shadows it and gives the catalog's TEnv. Every
  // check, observe, and bind method returns the same anchor type.
  //
  // Builder surface (item anchor):
  //   .Check(condition, string label, CheckAt at = CheckAt.Auto, TimeSpan? ttl = null,
  //          CheckSeverity severity = CheckSeverity.Error, string? id = null)
  //   .CheckEach(…same parameters…)
  //
  // CheckSeverity: Error (fails per the timing rules), Warn (reports, continues),
  // Info (recorded, never surfaced as a problem). `id:` pins the check's id for
  // ODCS export and result history; without it the id derives from the label.
  //   .Checks(CheckAt at, Func<CheckGroup<T>, CheckGroup<T>> group)  // every check inside shares `at`
  //
  // Call sites name every argument: `condition:`, `label:`, `at:`, `ttl:`,
  // and `group:`. The prototype does this by convention; a Flowthru analyzer
  // with a code fix would enforce at least `label:` later.
  //
  // `ttl:` re-evaluates a cached pass after the given time even if the item's
  // fingerprint hasn't changed, for checks whose result depends on more than
  // the data (e.g. `c => c.LaunchDate <= today`).
}

namespace Flowthru.Data.Quality
{
  // ── 5. Dataset check vocabulary (ship in Core, not generated) ──────────
  //
  // A dataset check's condition receives a builder, not the rows. Its metrics
  // and operators use ODCS's terminology, so checks map 1:1 onto ODCS quality
  // rules on export. Every metric is incremental (a fold), which keeps every
  // dataset check runnable on a stream and pushable down to a store later.
  //
  //   Flowthru                                          ODCS quality rule
  //   r.RowCount()                                      metric: rowCount
  //   r.NullValues(c => c.Prop)                         metric: nullValues      (property)
  //   r.MissingValues(c => c.Prop, missingValues: […])  metric: missingValues   (property)
  //   r.InvalidValues(c => c.Prop, validValues: […])    metric: invalidValues   (property; or pattern:)
  //   r.DuplicateValues(c => c.Prop)                    metric: duplicateValues (property; or several)
  //
  //   .MustBe(x)  .MustNotBe(x)
  //   .MustBeGreaterThan(x)  .MustBeGreaterOrEqualTo(x)
  //   .MustBeLessThan(x)     .MustBeLessOrEqualTo(x)
  //   .MustBeBetween(a, b)   .MustNotBeBetween(a, b)
  //
  // Thresholds count rows unless given `unit: CheckUnit.Percent`.
  // `CheckEach` conditions are arbitrary row predicates, exported as
  // `type: custom`.
}

#endif
