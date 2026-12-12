using Flowthru.Flow;

namespace Flowthru.Cli;

/// <summary>
/// Parses the small set of flags <see cref="FlowthruCli"/> understands.
/// Deliberately scoped — the CLI is meant as the bare entry point, not a
/// full subcommand framework. End users with richer needs build their
/// own host on top of <see cref="IFlowthruService"/>.
/// </summary>
/// <remarks>
/// <para>
/// Supported flags:
/// <list type="bullet">
///   <item><c>--flow &lt;label&gt;</c> — name of the flow to run (slice to its declared outputs).</item>
///   <item><c>--from &lt;labels&gt;</c> — slice downstream from the given step/item labels (comma-separated; repeatable).</item>
///   <item><c>--to &lt;labels&gt;</c> — slice upstream to the given step/item labels (comma-separated; repeatable).</item>
///   <item><c>--only &lt;labels&gt;</c> — exactly the named steps / item producers (comma-separated; repeatable).</item>
///   <item><c>--exclude &lt;labels&gt;</c> — drop matching steps from the slice
///     (comma-separated; repeatable; supports the <c>flows:</c> prefix).</item>
///   <item><c>--dry-run</c> — pass <see cref="DryRunOption.On"/>.</item>
///   <item><c>--validation-depth &lt;none|hermetic|shallow|deep&gt;</c> — pass through.
///     Pair <c>--dry-run --validation-depth hermetic</c> for an offline smoke test
///     (validate structure + wiring with zero I/O, run nothing).</item>
///   <item><c>--stop-on-first-error</c> — set <see cref="ExecutionOptions.StopOnFirstError"/> = true:
///     start no step after the first failure. Without it, a failure stops only the steps
///     that depend on it.</item>
///   <item><c>--no-cache</c> — set <see cref="ExecutionOptions.BypassCacheReads"/> = true; skip the
///     pre-flight cache plan (every cacheable step runs) but still record post-run composites
///     for the next invocation.</item>
///   <item><c>--list</c> — print every registered flow label and exit.</item>
///   <item><c>--help</c>, <c>-h</c> — print usage and exit.</item>
///   <item><c>--env &lt;name&gt;</c> (or <c>--env=&lt;name&gt;</c>) — the environment
///     a multi-environment catalog binds its items in, parsed by
///     <c>FlowthruEnvironment.FromArgs</c> and recorded in
///     <see cref="CliArguments.Environment"/>. <see cref="FlowthruCli"/> resolves
///     it (with the environment variables) and passes the name to the host.</item>
///   <item><c>catalog list</c> — print every registered catalog's items with their
///     effective bindings in the environment; <c>catalog checks</c> — print the
///     check-timing matrix. Both take only <c>--env</c>.</item>
///   <item><c>check [--item &lt;labels&gt;] [--force]</c> — evaluate the <c>OnDemand</c>
///     checks against stored data; <c>--item</c> and <c>--force</c> are
///     accepted only after <c>check</c>.</item>
///   <item><c>migrate [--apply] [--catalog &lt;labels&gt; | --all]</c> — show, or with
///     <c>--apply</c> make, the upgrade of the durable state Flowthru recorded (each
///     catalog's recorded metadata, a version 3 cache manifest's invalid marks);
///     <c>--apply</c>, <c>--catalog</c> and <c>--all</c> are accepted only after
///     <c>migrate</c>.</item>
///   <item><c>clean [--apply] [--catalog &lt;labels&gt;]</c> — show, or with <c>--apply</c>
///     make, the drop of every table Flowthru created for the catalogs' items, then of each
///     namespace (a Postgres schema) they live in that Flowthru created or adopted and that is
///     empty once those tables are gone; <c>clean adopt &lt;items&gt;</c> records that
///     Flowthru owns the namespaces those items live in, and drops nothing.</item>
///   <item><c>unlock [&lt;holders&gt; | --all] [--apply [--force]]</c> — show who holds the
///     state lock of each recorded-metadata document, or with <c>--apply</c> remove the named
///     holders whose lease lapsed (or, with <c>--all</c>, every such holder and an unreadable
///     lock record); <c>--force</c> removes live holders too.</item>
///   <item><c>--wait &lt;timeout&gt;</c> — how long a run, <c>check</c>, <c>migrate --apply</c>
///     or <c>clean --apply</c> / <c>clean adopt</c> waits for the state lock while another
///     operation holds it (<c>30s</c>, <c>5m</c>, <c>1h</c>, <c>500ms</c>, or a
///     <see cref="TimeSpan"/>); by default it doesn't wait.</item>
///   <item><c>--lease &lt;timeout&gt;</c> — how long this command's state lock entries
///     last between renewals (default: the host's <c>ExecutionDefaults.StateLockLease</c>,
///     30 seconds); at least 3 seconds.</item>
/// </list>
/// </para>
/// <para>
/// <strong>Slice composition.</strong> Multiple slicing flags compose
/// via <see cref="FlowSliceStrategy.And"/> (intersection). A repeated
/// flag composes via <see cref="FlowSliceStrategy.Or"/> (union) within
/// its primitive — e.g.
/// <c>--from A --from B</c> ≡ <c>From(A, B)</c>;
/// <c>--from A --to Z</c> ≡ <c>And(From(A), To(Z))</c>.
/// Labels in any slicing flag may be step labels OR item labels and
/// may use glob wildcards (<c>*</c>, <c>?</c>).
/// </para>
/// <para>
/// <strong>Exclusions.</strong> <c>--exclude</c> drops matching steps
/// from the rest of the slice. It composes as
/// <c>And(rest, Not(Or(...)))</c>: every <c>--exclude</c> pattern
/// becomes one disjunct inside a single <see cref="FlowSliceStrategy.Not"/>.
/// With no other slice flag the implicit <em>rest</em> is
/// <see cref="FlowSliceStrategy.All"/>. Patterns can use the
/// <c>flows:Label</c> prefix to match by flow rather than by step/item
/// label — for example <c>--exclude flows:Ingest</c> drops every step
/// attributed to the <c>Ingest</c> flow.
/// </para>
/// <para>
/// <strong>Each command takes only its own flags.</strong> A flag another
/// command takes (<c>clean --apply --dry-run</c>, <c>check --only X</c>) is a
/// usage error naming the flag and the command, never silently ignored.
/// <c>--env</c> and <c>--help</c> apply to every command.
/// </para>
/// <para>
/// <strong>Flag mixing.</strong> <c>--flow</c> may not be combined with
/// <c>--from</c>/<c>--to</c>/<c>--only</c>/<c>--exclude</c> — the two
/// paths have different slicing semantics. The parser rejects the
/// combination at the boundary.
/// </para>
/// </remarks>
public sealed record CliArguments(
  string? FlowLabel,
  FlowSliceStrategy? Slice,
  ExecutionOptions Options,
  bool ListFlows,
  bool ShowHelp
)
{
  public static CliArguments Default { get; } =
    new(
      FlowLabel: null,
      Slice: null,
      Options: ExecutionOptions.Default,
      ListFlows: false,
      ShowHelp: false
    );

  /// <summary>The <c>--env</c> value, or <c>null</c> when none was given.</summary>
  public string? Environment { get; init; }

  /// <summary>
  /// <c>true</c> for <c>catalog list</c>: print every registered catalog's
  /// items with their effective bindings instead of running.
  /// </summary>
  public bool ListCatalog { get; init; }

  /// <summary>
  /// <c>true</c> for <c>catalog checks</c>: print the checks × timings matrix
  /// instead of running.
  /// </summary>
  public bool ListCatalogChecks { get; init; }

  /// <summary>
  /// <c>true</c> for <c>check</c>: evaluate the <c>OnDemand</c> checks against
  /// stored data instead of running.
  /// </summary>
  public bool RunChecks { get; init; }

  /// <summary>The <c>--item</c> labels of <c>check</c>; empty for every item.</summary>
  public IReadOnlyList<string> CheckItems { get; init; } = [];

  /// <summary><c>--force</c> on <c>check</c>: re-run every check, ignoring cached passes.</summary>
  public bool ForceChecks { get; init; }

  /// <summary><c>true</c> for <c>migrate</c>: plan, or apply, the upgrade of recorded state.</summary>
  public bool Migrate { get; init; }

  /// <summary><c>--apply</c> on <c>migrate</c>: write the plan instead of only showing it.</summary>
  public bool ApplyMigration { get; init; }

  /// <summary>The <c>--catalog</c> labels of <c>migrate</c>; empty when none were given.</summary>
  public IReadOnlyList<string> MigrateCatalogs { get; init; } = [];

  /// <summary><c>--all</c> on <c>migrate</c>: every catalog in the project.</summary>
  public bool MigrateAllCatalogs { get; init; }

  /// <summary>
  /// <c>true</c> for <c>clean</c>: plan, or apply, the drop of the tables and namespaces
  /// Flowthru owns.
  /// </summary>
  public bool Clean { get; init; }

  /// <summary><c>--apply</c> on <c>clean</c>: drop instead of only showing the plan.</summary>
  public bool ApplyClean { get; init; }

  /// <summary>The <c>--catalog</c> labels of <c>clean</c>; empty for every catalog.</summary>
  public IReadOnlyList<string> CleanCatalogs { get; init; } = [];

  /// <summary>
  /// The item labels of <c>clean adopt</c>, whose namespaces are recorded as
  /// Flowthru's; empty unless the command is <c>clean adopt</c>.
  /// </summary>
  public IReadOnlyList<string> AdoptItems { get; init; } = [];

  /// <summary><c>true</c> for <c>clean adopt</c>.</summary>
  public bool Adopt { get; init; }

  /// <summary>
  /// <c>--wait</c>: how long to wait for the state lock while another
  /// operation holds it; <see cref="TimeSpan.Zero"/> (the default) refuses at
  /// once. A run carries it in <see cref="ExecutionOptions.StateLockWait"/> too.
  /// </summary>
  public TimeSpan StateLockWait { get; init; }

  /// <summary>
  /// <c>--lease</c>: how long this command's state lock entries last between
  /// renewals; <c>null</c> keeps the host's
  /// <see cref="Flowthru.Flow.ExecutionDefaults.StateLockLease"/>.
  /// </summary>
  public TimeSpan? StateLockLease { get; init; }

  /// <summary><c>true</c> for <c>unlock</c>: show, or break, the state locks.</summary>
  public bool Unlock { get; init; }

  /// <summary>The holder ids <c>unlock</c> names; empty when none were given.</summary>
  public IReadOnlyList<string> UnlockHolders { get; init; } = [];

  /// <summary><c>--all</c> on <c>unlock</c>: every holder, and an unreadable lock record.</summary>
  public bool UnlockAll { get; init; }

  /// <summary><c>--apply</c> on <c>unlock</c>: remove the holders instead of only showing them.</summary>
  public bool ApplyUnlock { get; init; }

  /// <summary>
  /// <c>--force</c> on <c>unlock --apply</c>: remove holders whose lease is
  /// still live too, not only those whose lease lapsed.
  /// </summary>
  public bool ForceUnlock { get; init; }
}

/// <summary>
/// Static parser for <see cref="CliArguments"/>. Throws
/// <see cref="ArgumentException"/> on unrecognized or malformed flags
/// — the CLI catches the exception and renders the help text.
/// </summary>
public static class ArgumentParser
{
  /// <summary>Parse <paramref name="args"/> into a <see cref="CliArguments"/>.</summary>
  public static CliArguments Parse(IReadOnlyList<string> args)
  {
    if (args is null)
      throw new ArgumentNullException(nameof(args));

    string? flowLabel = null;
    var fromLabels = new List<string>();
    var toLabels = new List<string>();
    var onlyLabels = new List<string>();
    var excludePatterns = new List<string>();
    var dryRun = DryRunOption.Off;
    var depth = ValidationDepth.Shallow;
    var stopOnFirstError = false;
    var bypassCacheReads = false;
    var listFlows = false;
    var showHelp = false;
    // FlowthruEnvironment owns the --env rules (both spellings, last wins,
    // a value is required); the loop below only skips its tokens.
    var environment = FlowthruEnvironment.FromArgs(args);
    if (
      args.Count >= 1
      && args[0] == "catalog"
      && (args.Count < 2 || args[1] is not ("list" or "checks"))
    )
      throw new ArgumentException(
        "catalog takes a subcommand: `catalog list` (the items and their bindings) or "
          + "`catalog checks` (the check timings)."
      );
    var listCatalog = args.Count >= 2 && args[0] == "catalog" && args[1] == "list";
    var listCatalogChecks = args.Count >= 2 && args[0] == "catalog" && args[1] == "checks";
    var runChecks = args.Count >= 1 && args[0] == "check";
    var checkItems = new List<string>();
    var forceChecks = false;
    var migrate = args.Count >= 1 && args[0] == "migrate";
    var applyMigration = false;
    var migrateCatalogs = new List<string>();
    var migrateAll = false;
    var clean = args.Count >= 1 && args[0] == "clean";
    var adopt = clean && args.Count >= 2 && args[1] == "adopt";
    var applyClean = false;
    var cleanCatalogs = new List<string>();
    var adoptItems = new List<string>();
    var stateLockWait = TimeSpan.Zero;
    TimeSpan? stateLockLease = null;
    var unlock = args.Count >= 1 && args[0] == "unlock";
    var unlockHolders = new List<string>();
    var unlockAll = false;
    var applyUnlock = false;
    var forceUnlock = false;

    var command =
      listCatalog ? CatalogListCommand
      : listCatalogChecks ? CatalogChecksCommand
      : runChecks ? "check"
      : migrate ? "migrate"
      : adopt ? "clean adopt"
      : clean ? "clean"
      : unlock ? "unlock"
      : RunCommand;

    for (
      var i =
        listCatalog || listCatalogChecks || adopt ? 2
        : runChecks || migrate || clean || unlock ? 1
        : 0;
      i < args.Count;
      i++
    )
    {
      RejectForeignFlag(command, args[i]);
      switch (args[i])
      {
        case "--flow":
          if (i + 1 >= args.Count)
            throw new ArgumentException("--flow requires a value (the flow label).");
          flowLabel = args[++i];
          break;
        case "--from":
          if (i + 1 >= args.Count)
            throw new ArgumentException("--from requires a value (comma-separated label list).");
          fromLabels.AddRange(SplitLabels(args[++i]));
          break;
        case "--to":
          if (i + 1 >= args.Count)
            throw new ArgumentException("--to requires a value (comma-separated label list).");
          toLabels.AddRange(SplitLabels(args[++i]));
          break;
        case "--only":
          if (i + 1 >= args.Count)
            throw new ArgumentException("--only requires a value (comma-separated label list).");
          onlyLabels.AddRange(SplitLabels(args[++i]));
          break;
        case "--exclude":
          if (i + 1 >= args.Count)
            throw new ArgumentException(
              "--exclude requires a value (comma-separated label list). "
                + "Use the flows: prefix to match by flow label (e.g. --exclude flows:Ingest)."
            );
          excludePatterns.AddRange(SplitLabels(args[++i]));
          break;
        case "--dry-run":
          dryRun = DryRunOption.On;
          break;
        case "--validation-depth":
          if (i + 1 >= args.Count)
            throw new ArgumentException(
              "--validation-depth requires a value (none|hermetic|shallow|deep)."
            );
          depth = args[++i].ToLowerInvariant() switch
          {
            "none" => ValidationDepth.None,
            "hermetic" => ValidationDepth.Hermetic,
            "shallow" => ValidationDepth.Shallow,
            "deep" => ValidationDepth.Deep,
            var other => throw new ArgumentException(
              $"Unknown validation depth '{other}'. Expected one of: none, hermetic, shallow, deep."
            ),
          };
          break;
        case "--stop-on-first-error":
          stopOnFirstError = true;
          break;
        case "--continue-on-error":
          throw new ArgumentException(
            "--continue-on-error was removed: a failure now stops only the steps that depend on "
              + "it by default. Pass --stop-on-first-error to start no step after a failure."
          );
        case "--no-cache":
          bypassCacheReads = true;
          break;
        case "--item" when runChecks:
          if (i + 1 >= args.Count)
            throw new ArgumentException("--item requires a value (comma-separated item labels).");
          checkItems.AddRange(SplitLabels(args[++i]));
          break;
        case "--force" when runChecks:
          forceChecks = true;
          break;
        case "--apply" when migrate:
          applyMigration = true;
          break;
        case "--catalog" when migrate:
          if (i + 1 >= args.Count)
            throw new ArgumentException(
              "--catalog requires a value (comma-separated catalog labels)."
            );
          migrateCatalogs.AddRange(SplitLabels(args[++i]));
          break;
        case "--all" when migrate:
          migrateAll = true;
          break;
        case "--apply" when clean && !adopt:
          applyClean = true;
          break;
        case "--catalog" when clean && !adopt:
          if (i + 1 >= args.Count)
            throw new ArgumentException(
              "--catalog requires a value (comma-separated catalog labels)."
            );
          cleanCatalogs.AddRange(SplitLabels(args[++i]));
          break;
        case var item when adopt && !item.StartsWith('-'):
          adoptItems.AddRange(SplitLabels(item));
          break;
        case var holder when unlock && !holder.StartsWith('-'):
          unlockHolders.AddRange(SplitLabels(holder));
          break;
        case "--all" when unlock:
          unlockAll = true;
          break;
        case "--apply" when unlock:
          applyUnlock = true;
          break;
        case "--force" when unlock:
          forceUnlock = true;
          break;
        case "--wait":
          if (i + 1 >= args.Count)
            throw new ArgumentException(
              "--wait requires a value (a timeout such as 30s, 5m or 1h)."
            );
          stateLockWait = ParseTimeout(args[++i]);
          break;
        case "--lease":
          if (i + 1 >= args.Count)
            throw new ArgumentException(
              "--lease requires a value (a timeout such as 30s, 2m or 1h)."
            );
          stateLockLease = ParseTimeout(args[++i], "--lease");
          if (stateLockLease < ExecutionDefaults.MinimumStateLockLease)
            throw new ArgumentException("--lease must be at least 3s.");
          break;
        case "--list":
          listFlows = true;
          break;
        case "--help":
        case "-h":
          showHelp = true;
          break;
        case FlowthruEnvironment.Flag:
          i++;
          break;
        case var arg when arg.StartsWith(FlowthruEnvironment.Flag + "=", StringComparison.Ordinal):
          break;
        default:
          throw new ArgumentException($"Unknown argument '{args[i]}'.");
      }
    }

    if (unlockAll && unlockHolders.Count > 0)
      throw new ArgumentException("unlock takes holder ids or --all, not both.");
    if (forceUnlock && !applyUnlock)
      throw new ArgumentException("unlock --force only applies with --apply.");
    if (applyUnlock && !unlockAll && unlockHolders.Count == 0)
      throw new ArgumentException(
        "unlock --apply requires the ids of the holders to remove (from `unlock`), or --all."
      );
    if (migrateAll && migrateCatalogs.Count > 0)
      throw new ArgumentException("migrate takes --catalog or --all, not both.");
    if (adopt && adoptItems.Count == 0)
      throw new ArgumentException(
        "clean adopt requires the labels of the items whose namespaces Flowthru should own."
      );

    var slice = BuildSliceStrategy(fromLabels, toLabels, onlyLabels, excludePatterns);
    if (flowLabel is not null && slice is not null)
    {
      throw new ArgumentException(
        "--flow cannot be combined with --from / --to / --only / --exclude. "
          + "Use one or the other."
      );
    }

    return new CliArguments(
      flowLabel,
      slice,
      new ExecutionOptions
      {
        DryRun = dryRun,
        ValidationDepth = depth,
        StopOnFirstError = stopOnFirstError,
        BypassCacheReads = bypassCacheReads,
        StateLockWait = stateLockWait,
      },
      listFlows,
      showHelp
    )
    {
      Environment = environment,
      ListCatalog = listCatalog,
      ListCatalogChecks = listCatalogChecks,
      RunChecks = runChecks,
      CheckItems = checkItems,
      ForceChecks = forceChecks,
      Migrate = migrate,
      ApplyMigration = applyMigration,
      MigrateCatalogs = migrateCatalogs,
      MigrateAllCatalogs = migrateAll,
      Clean = clean,
      ApplyClean = applyClean,
      CleanCatalogs = cleanCatalogs,
      Adopt = adopt,
      AdoptItems = adoptItems,
      StateLockWait = stateLockWait,
      StateLockLease = stateLockLease,
      Unlock = unlock,
      UnlockHolders = unlockHolders,
      UnlockAll = unlockAll,
      ApplyUnlock = applyUnlock,
      ForceUnlock = forceUnlock,
    };
  }

  private const string RunCommand = "run";
  private const string CatalogListCommand = "catalog list";
  private const string CatalogChecksCommand = "catalog checks";

  /// <summary>
  /// The flags each command takes. A flag another command takes is refused
  /// by name, so one that would do nothing (<c>clean --apply --dry-run</c>)
  /// never passes silently.
  /// </summary>
  private static readonly IReadOnlyDictionary<string, string[]> FlagsOf = new Dictionary<
    string,
    string[]
  >(StringComparer.Ordinal)
  {
    [RunCommand] =
    [
      "--flow",
      "--from",
      "--to",
      "--only",
      "--exclude",
      "--dry-run",
      "--validation-depth",
      "--stop-on-first-error",
      "--continue-on-error",
      "--no-cache",
      "--list",
      "--wait",
      "--lease",
    ],
    [CatalogListCommand] = [],
    [CatalogChecksCommand] = [],
    ["check"] = ["--item", "--force", "--wait", "--lease"],
    ["migrate"] = ["--apply", "--catalog", "--all", "--wait", "--lease"],
    ["clean"] = ["--apply", "--catalog", "--wait", "--lease"],
    ["clean adopt"] = ["--wait", "--lease"],
    ["unlock"] = ["--all", "--apply", "--force"],
  };

  /// <summary>Flags every command takes.</summary>
  private static readonly string[] CommonFlags = [FlowthruEnvironment.Flag, "--help", "-h"];

  /// <summary>
  /// Throw when <paramref name="token"/> is a flag that some command takes
  /// but <paramref name="command"/> doesn't; an unknown flag falls through to
  /// the parser's own "Unknown argument".
  /// </summary>
  private static void RejectForeignFlag(string command, string token)
  {
    if (!token.StartsWith('-'))
      return;
    var flag = token.Split('=', 2)[0];
    if (CommonFlags.Contains(flag) || FlagsOf[command].Contains(flag))
      return;
    var owners = FlagsOf.Where(c => c.Value.Contains(flag)).Select(c => Describe(c.Key)).ToList();
    if (owners.Count == 0)
      return;
    var takes = FlagsOf[command].Concat(CommonFlags.Take(2)).ToList();
    throw new ArgumentException(
      $"{flag} doesn't apply to {Describe(command)}: it's an option of "
        + $"{string.Join(" and ", owners)}. {Capitalize(Describe(command))} takes "
        + $"{string.Join(", ", takes)}."
    );
  }

  private static string Describe(string command) =>
    command == RunCommand ? "a run" : $"`{command}`";

  private static string Capitalize(string text) =>
    text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];

  /// <summary>
  /// A <c>--wait</c> (or <c>--lease</c>) value: a number with a unit
  /// (<c>500ms</c>, <c>30s</c>, <c>5m</c>, <c>1h</c>), or a
  /// <see cref="TimeSpan"/> (<c>00:01:30</c>).
  /// </summary>
  internal static TimeSpan ParseTimeout(string raw, string flag = "--wait")
  {
    var match = System.Text.RegularExpressions.Regex.Match(
      raw.Trim(),
      @"^(?<n>\d+(\.\d+)?)(?<unit>ms|s|m|h)$"
    );
    TimeSpan value;
    if (match.Success)
    {
      var n = double.Parse(
        match.Groups["n"].Value,
        System.Globalization.CultureInfo.InvariantCulture
      );
      value = match.Groups["unit"].Value switch
      {
        "ms" => TimeSpan.FromMilliseconds(n),
        "s" => TimeSpan.FromSeconds(n),
        "m" => TimeSpan.FromMinutes(n),
        _ => TimeSpan.FromHours(n),
      };
    }
    else if (!TimeSpan.TryParse(raw, System.Globalization.CultureInfo.InvariantCulture, out value))
      throw new ArgumentException(
        $"{flag} takes a timeout such as 30s, 5m, 1h or 00:01:30, not '{raw}'."
      );
    if (value < TimeSpan.Zero)
      throw new ArgumentException($"{flag} can't be negative.");
    return value;
  }

  /// <summary>
  /// Build a slice strategy from the collected From/To/Only/Exclude
  /// labels. Each primitive (when populated) becomes a
  /// <see cref="FlowSliceStrategy.From"/> /
  /// <see cref="FlowSliceStrategy.To"/> /
  /// <see cref="FlowSliceStrategy.Only"/>; when more than one primitive
  /// is populated they compose via <see cref="FlowSliceStrategy.And"/>
  /// (intersection). Exclusions wrap the rest in
  /// <c>And(rest, Not(Or(...)))</c>: every <c>--exclude</c> pattern is
  /// a sub-strategy folded into a single <see cref="FlowSliceStrategy.Not"/>.
  /// With no other slice flags, the implicit <em>rest</em> is
  /// <see cref="FlowSliceStrategy.All"/>. All-empty returns <c>null</c>
  /// — the caller treats that as "no slice".
  /// </summary>
  private static FlowSliceStrategy? BuildSliceStrategy(
    IReadOnlyList<string> from,
    IReadOnlyList<string> to,
    IReadOnlyList<string> only,
    IReadOnlyList<string> excludes
  )
  {
    var primitives = new List<FlowSliceStrategy>();
    if (from.Count > 0)
    {
      primitives.Add(new FlowSliceStrategy.From(from.ToHashSet(StringComparer.Ordinal)));
    }
    if (to.Count > 0)
    {
      primitives.Add(new FlowSliceStrategy.To(to.ToHashSet(StringComparer.Ordinal)));
    }
    if (only.Count > 0)
    {
      primitives.Add(new FlowSliceStrategy.Only(only.ToHashSet(StringComparer.Ordinal)));
    }
    var rest = primitives.Count switch
    {
      0 => null,
      1 => primitives[0],
      _ => primitives.Aggregate((acc, next) => new FlowSliceStrategy.And(acc, next)),
    };

    if (excludes.Count == 0)
    {
      return rest;
    }

    // Build a sub-strategy per exclude pattern, then fold into a single
    // Not via Or composition. The rest-side defaults to All when no
    // other slice flag is present so the user can write
    // `--exclude flows:Ingest` without --from/--to/--only.
    var excludeStrategies = excludes.Select(ResolveExcludePattern).ToList();
    var excludeUnion =
      excludeStrategies.Count == 1
        ? excludeStrategies[0]
        : excludeStrategies.Aggregate((acc, next) => new FlowSliceStrategy.Or(acc, next));
    var negation = new FlowSliceStrategy.Not(excludeUnion);
    return new FlowSliceStrategy.And(rest ?? new FlowSliceStrategy.All(), negation);
  }

  /// <summary>
  /// Map a single <c>--exclude</c> pattern to the matching
  /// <see cref="FlowSliceStrategy"/> sub-strategy. A bare pattern
  /// resolves to <see cref="FlowSliceStrategy.Only"/> (label glob).
  /// The <c>flows:</c> prefix dispatches to
  /// <see cref="FlowSliceStrategy.Flows"/> instead, matching by flow
  /// label rather than step/item label.
  /// </summary>
  private static FlowSliceStrategy ResolveExcludePattern(string pattern)
  {
    if (pattern.StartsWith(FlowsPrefix, StringComparison.Ordinal))
    {
      var stripped = pattern.Substring(FlowsPrefix.Length);
      return new FlowSliceStrategy.Flows(
        new HashSet<string>(new[] { stripped }, StringComparer.Ordinal)
      );
    }
    return new FlowSliceStrategy.Only(
      new HashSet<string>(new[] { pattern }, StringComparer.Ordinal)
    );
  }

  private const string FlowsPrefix = "flows:";

  private static IEnumerable<string> SplitLabels(string raw) =>
    raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

  /// <summary>The <c>--help</c> output as a single string.</summary>
  public const string HelpText =
    "Usage: <program> [options]\n"
    + "       <program> catalog list [--env <name>]\n"
    + "       <program> catalog checks [--env <name>]\n"
    + "       <program> check [--env <name>] [--item <labels>] [--force]\n"
    + "       <program> migrate [--apply] [--catalog <labels> | --all]\n"
    + "       <program> clean [--apply] [--catalog <labels>]\n"
    + "       <program> clean adopt <items>\n"
    + "       <program> unlock [<holders> | --all] [--apply [--force]]\n"
    + "\n"
    + "Commands:\n"
    + "  catalog list                     Print every registered catalog's items: type, binding\n"
    + "                                   in the environment (values from configuration named,\n"
    + "                                   secrets redacted), constraints, description; runs nothing\n"
    + "  catalog checks                   Print each item check's resolved timings (where it\n"
    + "                                   runs, can run, or can't) in the environment; runs nothing\n"
    + "  check                            Evaluate the OnDemand checks against stored data;\n"
    + "                                   exits with the number of checked items marked invalid\n"
    + "                                   (0-125, capped), or 255 when it couldn't check\n"
    + "    --item <labels>                Only these items (comma-separated; repeatable)\n"
    + "    --force                        Re-run every check, ignoring cached passes (after\n"
    + "                                   editing code a condition calls)\n"
    + "  migrate                          Show how the state Flowthru recorded (invalid-item\n"
    + "                                   marks) is upgraded to this version; writes nothing\n"
    + "    --apply                        Make the upgrade (safe to repeat)\n"
    + "    --catalog <labels>             Only these catalogs (comma-separated; repeatable)\n"
    + "    --all                          Every catalog in the project (the default when\n"
    + "                                   there is only one)\n"
    + "  clean                            Show each table Flowthru created for the catalogs'\n"
    + "                                   items, and each schema it created or adopted, that\n"
    + "                                   it would drop; drops nothing. Runs never drop\n"
    + "                                   anything\n"
    + "    --apply                        Drop those tables, then each of those schemas left\n"
    + "                                   empty (never CASCADE: what Flowthru didn't create\n"
    + "                                   stays, and keeps its schema), only while their\n"
    + "                                   object IDs still match\n"
    + "    --catalog <labels>             Only these catalogs (comma-separated; repeatable)\n"
    + "  clean adopt <items>              Record that Flowthru owns the schemas these items\n"
    + "                                   live in, so clean may drop them once they are empty;\n"
    + "                                   adopts no table and drops nothing\n"
    + "  unlock                           Show who holds the state lock of each recorded-\n"
    + "                                   metadata document; changes nothing\n"
    + "    <holders>                      The holder ids to remove (comma-separated)\n"
    + "    --all                          Every holder, and an unreadable lock record\n"
    + "    --apply                        Remove those whose lease lapsed (a lock nobody\n"
    + "                                   renews also frees itself when it expires)\n"
    + "    --force                        With --apply, remove live holders too; each one\n"
    + "                                   reports that it lost the lock (FT4011)\n"
    + "\n"
    + "Options of a run (the commands above take only their own, plus --env and --help):\n"
    + "  --flow <label>                   Name of the flow to run (slice to its outputs)\n"
    + "  --from <labels>                  Slice downstream from steps/items (comma-separated)\n"
    + "  --to <labels>                    Slice upstream to steps/items (comma-separated)\n"
    + "  --only <labels>                  Exactly these steps / item producers (comma-separated)\n"
    + "  --exclude <labels>               Drop matching steps from the slice (comma-separated;\n"
    + "                                   repeatable). Use the flows: prefix to match by flow\n"
    + "                                   label, e.g. --exclude flows:Ingest\n"
    + "  --list                           List every registered flow and exit\n"
    + "  --dry-run                        Skip transform execution; validate only\n"
    + "  --validation-depth <level>       none | hermetic | shallow (default) | deep\n"
    + "                                   hermetic = validate structure + wiring, zero I/O;\n"
    + "                                   pair with --dry-run for an offline smoke test\n"
    + "  --stop-on-first-error            Start no step after a failure (by default a\n"
    + "                                   failure stops only the steps that depend on it)\n"
    + "  --no-cache                       Skip the cache plan (every cacheable step runs);\n"
    + "                                   the manifest is still updated post-run\n"
    + "  --wait <timeout>                 Wait this long for the state lock while another\n"
    + "                                   operation holds it (30s, 5m, 1h); runs, check,\n"
    + "                                   migrate --apply and clean. By default: refuse at once\n"
    + "  --lease <timeout>                How long this command's state lock entries last\n"
    + "                                   between renewals (default 30s, at least 3s); longer\n"
    + "                                   than 1.5x the clock difference between hosts\n"
    + "  --env <name>                     Environment to bind catalog items in\n"
    + "                                   (default: DOTNET_ENVIRONMENT, then\n"
    + "                                   ASPNETCORE_ENVIRONMENT, then Development)\n"
    + "  --help, -h                       Show this message\n"
    + "\n"
    + "Slice flags accept step labels OR item labels and may use glob wildcards (*, ?).\n"
    + "Multiple slice flags compose via intersection; repeated flags via union.\n"
    + "--exclude composes against the rest of the slice as And(rest, Not(union-of-excludes));\n"
    + "with no other slice flag, the implicit rest is the full DAG.\n"
    + "--flow cannot be combined with --from / --to / --only / --exclude.\n";
}
