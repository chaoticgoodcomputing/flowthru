namespace Flowthru.Validation.PreFlight;

/// <summary>
/// Closed sum of every way pre-flight validation can fail. Used as the error
/// type of <see cref="Validated{TError, TValue}"/> for pre-flight checks;
/// multiple cases can accumulate into a single Invalid result so the user
/// sees every problem at once instead of one per re-run.
/// </summary>
/// <remarks>
/// <para>
/// The hierarchy is closed via the private constructor — no derived case
/// can be added outside this file. Add new cases here when Core gains a new
/// pre-flight check; consumers pattern-match exhaustively.
/// </para>
/// <para>
/// PreFlightError covers the failure modes the system can detect <em>before
/// any pipeline logic runs</em>. Anything that can only be discovered during
/// step execution belongs in <see cref="Runtime.RuntimeError"/>.
/// </para>
/// <para>
/// Extensions add their own pre-flight failure shapes via the
/// <see cref="External"/> variant: an extension implements
/// <see cref="IExtensionPreFlightError"/> and Core's renderer / classifier
/// dispatches to it. Extensions do not add cases to this closed sum
/// directly — the closed sum is Core's responsibility, the open extension
/// point is the <see cref="External"/> variant.
/// </para>
/// </remarks>
public abstract record PreFlightError
{
  private PreFlightError() { }

  /// <summary>Human-readable description of the failure.</summary>
  public abstract string Message { get; }

  /// <summary>
  /// A catalog item is written to by more than one step. Flowthru's
  /// single-producer rule — a catalog item has at most one step that
  /// produces it — is mechanised here.
  /// </summary>
  public sealed record DuplicateProducer(string ItemId, IReadOnlyList<string> StepIds)
    : PreFlightError
  {
    public override string Message =>
      $"Catalog item '{ItemId}' has multiple producers: {string.Join(", ", StepIds)}";
  }

  /// <summary>
  /// The flow's DAG contains a cycle. <see cref="Cycle"/> lists the step IDs
  /// involved in dependency order so the user can see the loop.
  /// </summary>
  public sealed record CircularDependency(IReadOnlyList<string> Cycle) : PreFlightError
  {
    public override string Message => $"Circular dependency: {string.Join(" → ", Cycle)}";
  }

  /// <summary>
  /// Two registered flows share a flow label, two steps across the merged DAG
  /// share a step label, or two catalog items across the registered catalogs
  /// share an item label. Flowthru requires all three to be unique: flow
  /// labels key the per-flow slice, step labels key the merged DAG node set
  /// (§2.4), and item labels key the DAG's places, configuration overrides
  /// and recorded state. Detected while assembling the merged flow — a
  /// plan-build precondition, surfaced as data so a smoke test reports it
  /// rather than crashing. <see cref="Scope"/> distinguishes the three
  /// namespaces (<c>"flow"</c> / <c>"step"</c> / <c>"item"</c>).
  /// </summary>
  public sealed record DuplicateLabel(string Label, string Scope) : PreFlightError
  {
    /// <summary>The <see cref="Scope"/> of a duplicate item label.</summary>
    public const string ItemScope = "item";

    /// <summary>
    /// For an item label, every declaration that names it, as
    /// <c>Catalog.Property</c>; empty for flow and step labels.
    /// </summary>
    public IReadOnlyList<string> Declarations { get; init; } = [];

    public override string Message =>
      Scope switch
      {
        "flow" =>
          $"Duplicate flow label '{Label}': flow labels must be unique within a single FlowthruService.",
        ItemScope =>
          $"Duplicate item label '{Label}': declared by {string.Join(" and ", Declarations)}. "
            + "Item labels key the dependency graph, configuration overrides and recorded "
            + "state, so each must name one item; give each declaration its own label.",
        _ =>
          $"Duplicate {Scope} label '{Label}': {Scope} labels must be unique across the merged DAG (§2.4).",
      };
  }

  /// <summary>
  /// A required external input is not accessible. Detected by inspecting
  /// each external input's storage medium before any step runs — even if
  /// the input is consumed only by the last step in the flow.
  /// </summary>
  public sealed record MissingInput(string ItemId, string Source) : PreFlightError
  {
    public override string Message => $"Required input '{ItemId}' is not accessible at '{Source}'";
  }

  /// <summary>
  /// An external input's schema does not match the schema declared by the
  /// catalog item that consumes it.
  /// </summary>
  public sealed record SchemaDrift(string ItemId, string Expected, string Actual) : PreFlightError
  {
    public override string Message =>
      $"Schema drift on '{ItemId}': expected {Expected}, found {Actual}";
  }

  /// <summary>
  /// An adapter-internal inspection check failed for a reason that doesn't
  /// fit the other categories — a malformed file body, a database
  /// configuration mismatch, an unreachable healthcheck endpoint. The
  /// <see cref="Detail"/> carries the adapter-specific explanation.
  /// </summary>
  public sealed record InspectionFailed(string ItemId, string Detail) : PreFlightError
  {
    public override string Message => $"Inspection failed for '{ItemId}': {Detail}";
  }

  /// <summary>
  /// A registration-time validation hook reported a failure. Hooks
  /// run once per process at first <c>RunAsync</c> (or eagerly via
  /// <c>IFlowthruService.ValidateRegistrationAsync</c>) and surface
  /// failures as this closed-sum case. Distinct from per-flow checks
  /// (<see cref="DuplicateProducer"/>, <see cref="MissingInput"/>):
  /// these report on host wire-up state — bad connection strings,
  /// misconfigured DI services, schema drift catchable before any
  /// flow runs.
  /// </summary>
  /// <param name="HookId">Stable identifier of the hook that reported the failure.</param>
  /// <param name="CheckMessage">Human-readable description.</param>
  /// <param name="Details">Optional supplementary detail for diagnostic display.</param>
  public sealed record RegistrationCheckFailed(
    string HookId,
    string CheckMessage,
    string? Details = null
  ) : PreFlightError
  {
    public override string Message =>
      Details is null
        ? $"Registration check '{HookId}' failed: {CheckMessage}"
        : $"Registration check '{HookId}' failed: {CheckMessage} ({Details})";
  }

  /// <summary>
  /// A bulk transfer step has no executable rung: an in-place transfer's
  /// native path is unavailable, or the streaming
  /// fallback's requirements — a streaming-capable source and a
  /// sink-capable target — are unmet. Raised by pre-flight rung
  /// negotiation so an impossible (or unacceptably downgraded) transfer
  /// fails before any step runs.
  /// </summary>
  /// <param name="StepLabel">The transfer step whose negotiation failed.</param>
  /// <param name="Detail">Which requirement was unmet, and by which endpoint.</param>
  public sealed record BulkTransferRungUnavailable(string StepLabel, string Detail) : PreFlightError
  {
    public override string Message =>
      $"Bulk transfer '{StepLabel}' has no executable rung: {Detail}";
  }

  /// <summary>
  /// A staging item can't be published to its item: no publish rung can run
  /// the pair. Negotiated from the two bindings with no I/O, so it fails
  /// before any step runs, at every depth.
  /// </summary>
  /// <param name="StepLabel">The publish step Core added.</param>
  /// <param name="ItemLabel">The item the staging item publishes to.</param>
  /// <param name="Detail">Why no rung can run, and what to change.</param>
  public sealed record PublishRungUnavailable(string StepLabel, string ItemLabel, string Detail)
    : PreFlightError
  {
    public override string Message => $"{ItemLabel} can't be published ('{StepLabel}'): {Detail}";
  }

  /// <summary>
  /// An item declared <c>.Transient()</c> is written by the flow, but the
  /// delete its binding built declines here, so Core couldn't clear it after
  /// the run. The compiler already checked that every binding's medium half
  /// can delete (<see cref="Data.Catalog.IDeletableBinding"/>); this is the
  /// backstop for a delete that refuses in the selected environment. Found
  /// with no I/O, at every depth.
  /// </summary>
  /// <param name="ItemLabel">The transient item.</param>
  /// <param name="StoreName">The store whose delete declines.</param>
  public sealed record TransientItemUndeletable(string ItemLabel, string StoreName) : PreFlightError
  {
    public override string Message =>
      $"{ItemLabel} is declared .Transient(), so Core clears it after a run that succeeds, but "
      + $"its store ({StoreName}) declines to delete what it stores here. Catalog Developer: "
      + "bind it to a store that can delete in this environment, or drop .Transient().";
  }

  /// <summary>
  /// A step stages some of its writes into a store that admits one writer at
  /// a time and writes others to it directly. The staged writes hold the
  /// store's write lock until they are published, so the direct writes would
  /// wait on them. Found from the bindings with no I/O, at every depth.
  /// </summary>
  /// <param name="StepLabel">The step that writes the items.</param>
  /// <param name="Store">The single-writer store's name (<c>SQLite database '/data/shop.db'</c>).</param>
  /// <param name="Staged">The items whose writes stage, in the step's order.</param>
  /// <param name="Unstaged">The items written directly, in the step's order.</param>
  public sealed record StagedWriteMix(
    string StepLabel,
    string Store,
    IReadOnlyList<string> Staged,
    IReadOnlyList<string> Unstaged
  ) : PreFlightError
  {
    public override string Message =>
      $"Step '{StepLabel}' stages {Labels(Staged)} and writes {Labels(Unstaged)} directly into "
      + $"{Store}, which admits one writer at a time, so the direct writes would wait on the "
      + "staged ones. Stage every write the step makes into it or none: give each of those "
      + "items an AfterWrite check (an item stages its write when it has one), or none; or "
      + "write them from separate steps; or keep them in separate databases.";

    private static string Labels(IReadOnlyList<string> labels) =>
      string.Join(", ", labels.Select(l => $"'{l}'"));
  }

  /// <summary>
  /// Provisioning what an item the flow writes needs (its namespace, its
  /// table) failed, before pre-flight's probes. Provisioning only adds, so
  /// nothing was dropped or changed.
  /// </summary>
  /// <param name="ItemLabel">The item being provisioned.</param>
  /// <param name="Detail">What failed.</param>
  public sealed record ProvisioningFailed(string ItemLabel, string Detail) : PreFlightError
  {
    public override string Message =>
      $"{ItemLabel}: creating what it needs before the run writes it failed: "
      + $"{Detail.TrimEnd('.')}. Check that the run's credentials may create schemas and "
      + "tables there, or create them before the run.";
  }

  /// <summary>
  /// A check declared on an input item failed with
  /// <c>CheckSeverity.Error</c>. Reads as a sentence:
  /// <c>Companies: ids should be unique (2 of 10 rows fail)</c>.
  /// </summary>
  /// <param name="ItemId">The item's catalog label.</param>
  /// <param name="CheckId">The check's id.</param>
  /// <param name="CheckLabel">The check's "should" label.</param>
  /// <param name="Detail">A short account of what failed.</param>
  public sealed record CheckFailed(string ItemId, string CheckId, string CheckLabel, string Detail)
    : PreFlightError
  {
    public override string Message => $"{ItemId}: {CheckLabel} ({Detail})";
  }

  /// <summary>
  /// A step uses an item as its declaration forbids: it writes an item
  /// declared <c>.ReadOnly()</c>, or reads one declared <c>.WriteOnly()</c>.
  /// Found from the declaration and the flow's shape, with no I/O, so it
  /// fails before any step runs at every depth. The analyzers report the
  /// same mistake at build time where they can read the declaration.
  /// </summary>
  /// <param name="ItemId">The item's catalog label.</param>
  /// <param name="Constraint">
  /// The constraint at issue, as an <see cref="Data.Catalog.ItemConstraints"/>
  /// member name (<c>"ReadOnly"</c> or <c>"WriteOnly"</c>).
  /// </param>
  /// <param name="Detail">What the flow does that the constraint forbids.</param>
  public sealed record ConstraintUnsatisfied(string ItemId, string Constraint, string Detail)
    : PreFlightError
  {
    public override string Message => $"{ItemId} is declared {Constraint}(), but {Detail}";
  }

  /// <summary>
  /// An item can't be bound in this host: a service its binding
  /// needs isn't registered, or a configured
  /// <c>Flowthru:Catalog:&lt;Label&gt;:&lt;Key&gt;</c> override is malformed.
  /// Found while the flows are assembled, with no I/O, so it fails before
  /// any step runs at every depth.
  /// </summary>
  /// <param name="ItemId">The item's catalog label.</param>
  /// <param name="Detail">What the binding couldn't resolve, and how to fix it.</param>
  public sealed record BindingFailed(string ItemId, string Detail) : PreFlightError
  {
    public override string Message => $"{ItemId} can't be bound: {Detail}";
  }

  /// <summary>
  /// A configured <c>Flowthru:Roots:&lt;Name&gt;</c> names no root the host
  /// binds, an item of a registered catalog is on, or Flowthru's state uses.
  /// The directory would move nothing, and the items stay where the host
  /// bound them. Found from the declarations and configuration alone, so it
  /// fails before any step runs at every depth.
  /// </summary>
  /// <param name="Key">The configuration key (<c>Flowthru:Roots:Rw</c>).</param>
  /// <param name="Root">The root name it configures.</param>
  /// <param name="RootsInUse">The names of the roots in use.</param>
  /// <param name="Suggestion">The closest root in use, when one is close; <c>null</c> otherwise.</param>
  public sealed record RootOverrideReachesNothing(
    string Key,
    string Root,
    IReadOnlyList<string> RootsInUse,
    string? Suggestion
  ) : PreFlightError
  {
    public override string Message =>
      $"{Key} reaches nothing: no item, state store or BindRoot uses a root named '{Root}'"
      + (RootsInUse.Count == 0 ? "." : $" (roots in use: {string.Join(", ", RootsInUse)}).")
      + (Suggestion is null ? "" : $" Did you mean '{Suggestion}'?");
  }

  /// <summary>
  /// Local bindings name a root (<c>.OnLocal(root).At(…)</c>) that the host
  /// never bound (<c>BindRoot</c>) and configuration doesn't set
  /// (<c>Flowthru:Roots:&lt;Name&gt;</c>). One error per root, naming every
  /// item on it the run binds: Flowthru never falls back to the current
  /// directory.
  /// </summary>
  /// <param name="Root">The root's name.</param>
  /// <param name="ItemIds">The labels of the items on it, in the order they bound.</param>
  public sealed record RootUnbound(string Root, IReadOnlyList<string> ItemIds) : PreFlightError
  {
    public override string Message =>
      $"Root '{Root}' isn't bound, and {(ItemIds.Count == 1 ? "item" : "items")} "
      + $"{string.Join(", ", ItemIds)} {(ItemIds.Count == 1 ? "is" : "are")} on it. Bind it "
      + $"with flowthru.BindRoot(…, directory), or set its directory under "
      + $"{Data.Catalog.LocalRoot.ConfigurationSection}:{Root}.";
  }

  /// <summary>
  /// The environment selected for a catalog
  /// (<c>RegisterCatalog&lt;TCatalog&gt;().SelectEnvironment(name)</c>) matches
  /// none of its environment type's cases. Found from the
  /// registration alone, before any flow is built, so it fails before any
  /// step runs at every depth.
  /// </summary>
  /// <param name="Catalog">The catalog type's name.</param>
  /// <param name="Name">The environment name that was selected.</param>
  /// <param name="ValidNames">The case names the catalog accepts, in declaration order.</param>
  public sealed record UnknownEnvironment(
    string Catalog,
    string Name,
    IReadOnlyList<string> ValidNames
  ) : PreFlightError
  {
    public override string Message =>
      $"{Catalog}: environment '{Name}' matches no case. "
      + $"Valid environments: {string.Join(", ", ValidNames)}.";
  }

  /// <summary>
  /// A selector of the steps to run matches nothing: a slice pattern
  /// (<c>--from</c>, <c>--to</c>, <c>--only</c>, <c>--exclude</c>) that
  /// names no step or item, a <c>flows:</c> pattern that names no step's
  /// flow, or a <c>--flow</c> label no flow is registered under. A typo would
  /// otherwise run fewer steps than asked, or none, and report success. Found
  /// from the merged flow alone, so it fails before any step runs at every
  /// depth.
  /// </summary>
  /// <param name="Selector">
  /// What the pattern selects with: <c>From</c>, <c>To</c>, <c>Only</c>,
  /// <c>Flows</c> (a <see cref="Flow.FlowSliceStrategy"/> primitive),
  /// <c>Exclude</c> (a label pattern inside a <c>Not</c>, as
  /// <c>--exclude</c> builds) or <c>Flow</c> (a registered flow label).
  /// </param>
  /// <param name="Pattern">The pattern as given.</param>
  /// <param name="Suggestion">The closest label, when one is close; <c>null</c> otherwise.</param>
  /// <param name="Flows">
  /// The flow labels there are, for <c>Flow</c> and <c>Flows</c>; empty for
  /// step and item patterns, which can be many.
  /// </param>
  public sealed record SliceMatchesNothing(
    string Selector,
    string Pattern,
    string? Suggestion,
    IReadOnlyList<string> Flows
  ) : PreFlightError
  {
    public override string Message =>
      Selector switch
      {
        "Flow" => $"No flow is registered with label '{Pattern}'.",
        "Flows" => $"Flows pattern '{Pattern}' matches no step's flow.",
        _ => $"{Selector} pattern '{Pattern}' matches no step or item label.",
      }
      + (Suggestion is null ? "" : $" Did you mean '{Suggestion}'?")
      + (Flows.Count == 0 ? "" : $" Flows: {string.Join(", ", Flows)}.");
  }

  /// <summary>
  /// A configuration override under <c>Flowthru:Catalog</c> reaches nothing:
  /// its label matches no item of a registered catalog, or its key isn't one
  /// the item's binding in the selected environment reads
  /// (<see cref="Data.Catalog.IBinding{T}.AcceptedKeys"/>). The override
  /// would otherwise be ignored and the item read or written where the code
  /// says. Found from the declarations and configuration alone, so it fails
  /// before any step runs at every depth.
  /// </summary>
  /// <param name="Key">
  /// The configuration key that reaches nothing: a section
  /// (<c>Flowthru:Catalog:Compnies</c>) for an unknown label, or a key
  /// (<c>Flowthru:Catalog:Orders:Path</c>; a list once, by its bare key).
  /// </param>
  /// <param name="ItemId">The item the label names; <c>null</c> when it names none.</param>
  /// <param name="Binding">How the item is bound (<c>csv on s3</c>); <c>null</c> when the label names no item.</param>
  /// <param name="AcceptedKeys">The keys the item's binding reads; empty when the label names no item.</param>
  /// <param name="Suggestion">The closest item label or accepted key, when one is close; <c>null</c> otherwise.</param>
  public sealed record OverrideReachesNothing(
    string Key,
    string? ItemId,
    string? Binding,
    IReadOnlyList<string> AcceptedKeys,
    string? Suggestion
  ) : PreFlightError
  {
    public override string Message =>
      (
        ItemId is null
          ? $"{Key} reaches nothing: no item of a registered catalog is labelled "
            + $"'{Key[(Key.LastIndexOf(':') + 1)..]}'."
          : $"{Key} reaches nothing: item '{ItemId}' is bound to {Binding}, which "
            + (
              AcceptedKeys.Count == 0
                ? "reads no configuration keys."
                : $"reads {string.Join(", ", AcceptedKeys)}."
            )
      ) + (Suggestion is null ? "" : $" Did you mean '{Suggestion}'?");
  }

  /// <summary>
  /// A step writes an item whose binding its Catalog Developer made
  /// read-only (<see cref="Data.Catalog.BindingTraits.ReadOnlyReason"/>): an
  /// EF Core table filtered with <c>WithQuery</c>, say, whose save would
  /// replace the rows the filter hides. Found from the declared traits, with
  /// no I/O, so it fails before any step runs at every depth.
  /// </summary>
  /// <param name="ItemId">The item's catalog label.</param>
  /// <param name="StepLabel">The step that writes it.</param>
  /// <param name="Reason">Why the binding is read-only, as the binding states it.</param>
  public sealed record ReadOnlyItemWritten(string ItemId, string StepLabel, string Reason)
    : PreFlightError
  {
    public override string Message =>
      $"{ItemId} is read-only, but step '{StepLabel}' writes it. Its Catalog Developer "
      + $"bound it read-only: {Reason}. Write the step's result to another item, or ask "
      + $"for a binding of {ItemId} that can be written.";
  }

  /// <summary>
  /// A check asks explicitly (<c>at:</c>) for a timing that a step's use of
  /// its item can't honor (<see cref="Data.Quality.CheckHonoring"/>): a
  /// dataset check at <c>BeforeRead</c>, say, on an item the step reads with
  /// <c>.AsStream()</c> while some output of the step doesn't stage its
  /// write, so the verdict at the end of the stream couldn't undo the writes;
  /// or a check at <c>BeforeWrite</c> on an item an engine writes in place
  /// when its binding can't stage that write. Found from the flow's shape,
  /// with no I/O.
  /// </summary>
  /// <param name="ItemId">The item's catalog label.</param>
  /// <param name="CheckLabel">The check's "should" label.</param>
  /// <param name="StepLabel">The step whose use can't honor the timing.</param>
  /// <param name="Timing">The timing asked for.</param>
  /// <param name="Reason">Why the use can't honor it.</param>
  /// <param name="Path">
  /// How the step uses the item; <c>null</c> for a streamed read.
  /// </param>
  public sealed record CheckUnhonorable(
    string ItemId,
    string CheckLabel,
    string StepLabel,
    Data.Quality.CheckAt Timing,
    string Reason,
    Data.Quality.AccessPath? Path = null
  ) : PreFlightError
  {
    public override string Message =>
      Path is Data.Quality.AccessPath.InPlace
        ? $"{ItemId}'s check '{CheckLabel}' asks for {Timing}, but step '{StepLabel}' writes it "
          + $"in place, engine-side, which can't honor that: {Reason}. Catalog Developer: drop "
          + $"{Timing} from the check's at:, leave it Auto, which runs it where it can be "
          + $"honored, or bind {ItemId} to a binding that stages the engine's write. Flow "
          + $"Developer: write {ItemId} through an ordinary step."
        : $"{ItemId}'s check '{CheckLabel}' asks for {Timing}, but step '{StepLabel}' reads it "
          + $"streamed (.AsStream()), which can't honor that: {Reason}. Catalog Developer: drop "
          + $"{Timing} from the check's at:, or leave it Auto, which runs it where it can be "
          + $"honored. Flow Developer: read {ItemId} whole, or bind every output of "
          + $"'{StepLabel}' to a binding that stages its writes.";
  }

  /// <summary>
  /// The cache manifest can't be used: a newer Flowthru wrote it, or it can't
  /// be read. It is left as it is: an older Flowthru must not replace a newer
  /// one's cache, and a corrupt one may be worth inspecting. Found when the run
  /// loads the manifest, before any step runs.
  /// </summary>
  /// <param name="Location">Where the manifest is stored: its file path, URI or label.</param>
  /// <param name="FoundVersion">Its schema version; <c>null</c> when that can't be read.</param>
  /// <param name="Detail">Why it's refused and what to do, as a sentence.</param>
  public sealed record CacheManifestRefused(string Location, int? FoundVersion, string Detail)
    : PreFlightError
  {
    public override string Message =>
      $"The cache manifest at {Location} can't be used: "
      + (
        FoundVersion is { } found
          ? $"it's at schema version {found}"
          : "its schema version can't be read"
      )
      + $", and this Flowthru understands version {Caching.CacheManifestSchema.CurrentVersion}. "
      + $"{Detail} It has been left as it is. Deleting it lets runs go ahead; the next "
      + "run re-runs every step and re-checks every item.";
  }

  /// <summary>
  /// Durable state Flowthru recorded is at an older schema version, and
  /// <c>flowthru migrate</c> must upgrade it before a run can use it: recorded
  /// metadata, or a version 3 cache manifest still holding invalid-item marks.
  /// It is left as it is. Found when the run loads it, before any step runs.
  /// </summary>
  /// <param name="Document">What the document is, as a phrase: "recorded metadata", "the cache manifest".</param>
  /// <param name="Location">Where it's stored: its file path, URI or label.</param>
  /// <param name="FoundVersion">Its schema version.</param>
  /// <param name="CurrentVersion">The schema version this Flowthru reads.</param>
  public sealed record StateNeedsMigration(
    string Document,
    string Location,
    int FoundVersion,
    int CurrentVersion
  ) : PreFlightError
  {
    public override string Message =>
      $"The {Document} at {Location} is at schema version {FoundVersion}, and this Flowthru "
      + $"reads version {CurrentVersion}. It holds state no run can regenerate, so it has "
      + "been left as it is. Run `flowthru migrate` to see the upgrade, then "
      + "`flowthru migrate --apply` to make it.";
  }

  /// <summary>
  /// A catalog's recorded metadata can't be used: a newer Flowthru wrote it,
  /// or it can't be read. It is left as it is, since no run can regenerate
  /// what it holds. Found when the run loads it, before any step runs.
  /// </summary>
  /// <param name="Location">Where it's stored: its file path, URI or label.</param>
  /// <param name="FoundVersion">Its schema version; <c>null</c> when that can't be read.</param>
  /// <param name="Detail">Why it's refused and what to do, as a sentence.</param>
  public sealed record RecordedMetadataRefused(string Location, int? FoundVersion, string Detail)
    : PreFlightError
  {
    public override string Message =>
      $"The recorded metadata at {Location} can't be used: "
      + (
        FoundVersion is { } found
          ? $"it's at schema version {found}"
          : "its schema version can't be read"
      )
      + $", and this Flowthru reads version {State.RecordedMetadataSchema.CurrentVersion}. "
      + $"{Detail} It has been left as it is. It holds invalid-item marks: deleting it reads "
      + "every item marked invalid as valid again.";
  }

  /// <summary>
  /// The state lock of a recorded-metadata document is held by another
  /// operation, so this one can't take it: a run is refused while
  /// <c>flowthru check</c>, <c>migrate --apply</c> or <c>clean --apply</c>
  /// holds it, and those are refused while anything does. Found before any
  /// state is read, after waiting as long as asked.
  /// </summary>
  /// <param name="Location">Where the lock record lives: the document's path or URI with <c>.lock</c>.</param>
  /// <param name="Holders">The holders this operation can't share the lock with.</param>
  /// <param name="Waited">How long this operation waited for the lock before giving up.</param>
  public sealed record StateLocked(
    string Location,
    IReadOnlyList<State.StateLockHolder> Holders,
    TimeSpan Waited
  ) : PreFlightError
  {
    public override string Message =>
      $"The recorded metadata's lock at {Location} is held by "
      + string.Join("; ", Holders.Select(h => h.Describe()))
      + (Waited > TimeSpan.Zero ? $", still after waiting {Waited}" : "")
      + ". Its state can't be written by two operations at once. Wait for it with "
      + "--wait <timeout>; or, if that process is gone, break the lock with "
      + $"`flowthru unlock {string.Join(",", Holders.Select(h => h.Id))} --apply --force` "
      + "(a lock nobody renews frees itself when it expires).";
  }

  /// <summary>
  /// A recorded-metadata document is bound to a store that can't hold a state
  /// lock (it doesn't implement <c>ISupportsStateLock</c>), so a run and
  /// <c>flowthru check</c> could overwrite each other's state. Found from the
  /// binding, with no I/O.
  /// </summary>
  /// <param name="Location">Where the document is stored: its file path, URI or label.</param>
  public sealed record StateStoreCannotLock(string Location) : PreFlightError
  {
    public override string Message =>
      $"The recorded metadata at {Location} is bound to a store that can't hold a state "
      + "lock, so runs and `flowthru check` could overwrite each other's state. Bind it to a "
      + "local file, an S3 object or an EF Core document, or to a store whose binding "
      + "implements ISupportsStateLock.";
  }

  /// <summary>
  /// The host's recorded metadata is a catalog item that isn't declared
  /// <c>.Persistent()</c>, so nothing makes its store keep the document past
  /// the run (it may be bound in memory). Recorded metadata holds what no run
  /// can regenerate, such as invalid marks and ownership records. Found from
  /// the declaration, with no I/O.
  /// </summary>
  /// <param name="Location">Where the document is stored: its file path, URI or label.</param>
  /// <param name="Label">The recorded-metadata item's label.</param>
  public sealed record RecordedMetadataNotPersistent(string Location, string Label) : PreFlightError
  {
    public override string Message =>
      (
        Location == Label
          ? $"The recorded metadata '{Label}' isn't declared .Persistent(), so "
          : $"The recorded metadata '{Label}' at {Location} isn't declared .Persistent(), so "
      )
      + "nothing keeps it past the run: its invalid marks and ownership records could be "
      + "lost with the process. Declare the item .Persistent() before .Bind, so every arm "
      + "must bind a store that keeps its data (a local file, an S3 object, an EF Core "
      + "document).";
  }

  /// <summary>
  /// The store Flowthru's state is bound to says it can't keep that state in
  /// this host (<c>ISupportsStateStoreCheck</c>): an EF Core context whose
  /// model doesn't map the state table, or a provider that keeps nothing past
  /// the process. Found from the store's configuration, with no I/O.
  /// </summary>
  /// <param name="Label">The state item's label: the recorded metadata's or the cache manifest's.</param>
  /// <param name="Detail">What the store says is wrong and what to do, as a sentence.</param>
  public sealed record StateStoreUnusable(string Label, string Detail) : PreFlightError
  {
    public override string Message =>
      $"Flowthru's state '{Label}' can't be kept in the store it is bound to: {Detail}";
  }

  /// <summary>
  /// The state lock of a recorded-metadata document couldn't be read or
  /// written: its store couldn't be reached, or the lock record can't be
  /// read (a newer Flowthru wrote it, or it is corrupt).
  /// </summary>
  /// <param name="Location">Where the lock record lives.</param>
  /// <param name="Detail">What went wrong and what to do, as a sentence.</param>
  public sealed record StateLockFailed(string Location, string Detail) : PreFlightError
  {
    public override string Message =>
      $"The recorded metadata's lock at {Location} couldn't be taken: {Detail}";
  }

  /// <summary>
  /// The store holding a recorded-metadata document's lock record wrote it
  /// when a conditional write's precondition didn't hold, so the lock
  /// couldn't keep two operations apart. Found by a probe when the lock is
  /// first taken: a write expecting a version the record isn't at, and a
  /// create over a record that exists, must both change nothing.
  /// </summary>
  /// <param name="Location">Where the lock record lives.</param>
  /// <param name="Detail">Which precondition the store ignored.</param>
  public sealed record StateLockUnsafe(string Location, string Detail) : PreFlightError
  {
    public override string Message =>
      $"The recorded metadata's lock at {Location} can't keep operations apart: the store "
      + $"{Detail}. Two runs, or a run and `flowthru check`, could then both hold the lock and "
      + "overwrite each other's state. Bind the recorded metadata to a store that applies "
      + "conditional writes (AWS S3, MinIO, a local disk, an EF Core database).";
  }

  /// <summary>
  /// An extension-defined pre-flight failure. The wrapped
  /// <see cref="IExtensionPreFlightError"/> carries the extension's
  /// rendering data; Core's classifier and formatter dispatch to it
  /// generically. Extensions speak Core's error language by satisfying
  /// the interface, not by extending the closed sum.
  /// </summary>
  public sealed record External(IExtensionPreFlightError Cause) : PreFlightError
  {
    public override string Message => Cause.Message;
  }
}

/// <summary>
/// Open extension point for extension-defined pre-flight failures. An
/// extension implements this interface to surface its domain-specific
/// pre-flight failures through Core's standard error pipeline.
/// </summary>
/// <remarks>
/// <para>
/// Implementations live in
/// <c>Flowthru.Validation.PreFlight.&lt;ExtensionName&gt;</c> sub-namespaces
/// per the namespace convention from the FP-rewrite spec. The
/// <see cref="Category"/> discriminator lets Core's classifier route
/// renderings without knowing the concrete extension type; the
/// <see cref="DiagnosticCode"/> carries the FT3xxx-range identifier
/// for documentation cross-reference.
/// </para>
/// </remarks>
public interface IExtensionPreFlightError
{
  /// <summary>Human-readable description of the failure.</summary>
  string Message { get; }

  /// <summary>
  /// Stable category discriminator the extension uses. Core's classifier
  /// uses this to route the failure through the appropriate rendering
  /// pipeline without coupling to the concrete extension type.
  /// </summary>
  string Category { get; }

  /// <summary>
  /// FT3xxx-range diagnostic code for documentation cross-reference. Each
  /// extension reserves a sub-range of FT3xxx for its categories; see the
  /// diagnostics docs for the allocation.
  /// </summary>
  string DiagnosticCode { get; }
}
