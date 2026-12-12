using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Flowthru.Cli;

/// <summary>
/// Standalone entry point for running a Flowthru program from
/// <c>Main</c>. Hosts the DI container, parses flags, dispatches to
/// the requested flow, and renders <see cref="FlowResult"/> outcomes
/// to <see cref="Console.Out"/> / <see cref="Console.Error"/>.
/// </summary>
/// <remarks>
/// <para>
/// Per §1.4, the canonical end-user authoring shape is:
/// <code>
/// public static Task&lt;int&gt; Main(string[] args) =&gt;
///   FlowthruCli.RunStandaloneAsync(args, services =&gt;
///   {
///     services.AddFlowthru(b =&gt;
///     {
///       b.RegisterCatalog&lt;MyCatalog&gt;(_ =&gt; new MyCatalog());
///       b.RegisterFlow&lt;MyCatalog&gt;(catalog =&gt; FlowBuilder.CreateFlow("main", p =&gt; …));
///     });
///   });
/// </code>
/// </para>
/// <para>
/// Exit code semantics: <c>0</c> on flow success, <c>1</c> on a flow
/// failure, <c>2</c> on a usage error (unknown flag, missing flow
/// label, etc.). <c>flowthru check</c> exits with the number of checked
/// items marked invalid instead (<see cref="CheckExitCodes"/>).
/// </para>
/// </remarks>
public static class FlowthruCli
{
  /// <summary>
  /// Build a <see cref="ServiceCollection"/>, run
  /// <paramref name="configureServices"/> against it, parse
  /// <paramref name="args"/>, dispatch to the matching flow, and
  /// return a process exit code.
  /// </summary>
  public static Task<int> RunStandaloneAsync(
    string[] args,
    Action<IServiceCollection> configureServices,
    CancellationToken cancellationToken = default
  )
  {
    if (configureServices is null)
      throw new ArgumentNullException(nameof(configureServices));
    return RunStandaloneAsync(
      args,
      (services, _) => configureServices(services),
      cancellationToken
    );
  }

  /// <summary>
  /// As <see cref="RunStandaloneAsync(string[], Action{IServiceCollection}, CancellationToken)"/>,
  /// passing <paramref name="configureServices"/> the environment name the CLI
  /// resolved: <c>--env</c>, then <c>DOTNET_ENVIRONMENT</c>, then
  /// <c>ASPNETCORE_ENVIRONMENT</c>, then <c>Development</c>. The host selects
  /// it with <c>RegisterCatalog&lt;TCatalog&gt;().SelectEnvironment(environment)</c>
  /// and needn't parse <paramref name="args"/> itself, so <c>catalog list</c>,
  /// <c>catalog checks</c>, <c>check</c> and runs name the environment the
  /// catalog was bound in.
  /// </summary>
  /// <example>
  /// <code>
  /// public static Task&lt;int&gt; Main(string[] args) =&gt;
  ///   FlowthruCli.RunStandaloneAsync(args, (services, environment) =&gt;
  ///     services.AddFlowthru(b =&gt;
  ///       b.RegisterCatalog&lt;Catalog&gt;().SelectEnvironment(environment)));
  /// </code>
  /// </example>
  public static async Task<int> RunStandaloneAsync(
    string[] args,
    Action<IServiceCollection, string> configureServices,
    CancellationToken cancellationToken = default
  )
  {
    if (args is null)
      throw new ArgumentNullException(nameof(args));
    if (configureServices is null)
      throw new ArgumentNullException(nameof(configureServices));

    CliArguments parsed;
    try
    {
      parsed = ArgumentParser.Parse(args);
    }
    catch (ArgumentException ex)
    {
      await Console.Error.WriteLineAsync(ex.Message).ConfigureAwait(false);
      await Console.Error.WriteAsync(ArgumentParser.HelpText).ConfigureAwait(false);
      return args.Length > 0 && args[0] == "check" ? CheckExitCodes.CouldNotCheck : 2;
    }

    if (parsed.ShowHelp)
    {
      await Console.Out.WriteAsync(ArgumentParser.HelpText).ConfigureAwait(false);
      return 0;
    }

    var environment = FlowthruEnvironment.FromArgumentOrVariables(parsed.Environment);
    var services = new ServiceCollection();
    configureServices(services, environment);
    // --lease sets the host's lease for this command, after the host's own.
    if (parsed.StateLockLease is { } lease)
      services.Configure<ExecutionDefaults>(d => d.StateLockLease = lease);

    await using var provider = services.BuildServiceProvider();
    var flowthru =
      provider.GetService<IFlowthruService>()
      ?? throw new InvalidOperationException(
        "IFlowthruService is not registered. "
          + "Call services.AddFlowthru(b => …) inside the configureServices callback."
      );

    // An argument that would change nothing is a usage error, not a no-op
    // whose output claims it applied.
    if (UsageProblem(parsed, provider, flowthru) is { } problem)
    {
      await Console.Error.WriteLineAsync(problem).ConfigureAwait(false);
      return parsed.RunChecks ? CheckExitCodes.CouldNotCheck : 2;
    }

    if (parsed.ListCatalog)
    {
      return await ListCatalogAsync(provider).ConfigureAwait(false);
    }

    if (parsed.ListCatalogChecks)
    {
      IReadOnlyList<Flowthru.Data.Quality.CheckTimingRow> timings;
      try
      {
        timings = flowthru.ResolveCheckTimings();
      }
      catch (PreFlightFailedException ex)
      {
        // Printed as a run prints them, with each error's FT code.
        await Console
          .Error.WriteAsync(ConsoleErrorFormatter.FormatAll(ex.Errors))
          .ConfigureAwait(false);
        return 1;
      }
      catch (InvalidOperationException ex)
      {
        // The flows don't build (an unknown environment, a binding that
        // can't resolve, a structural error): report it, not a stack trace.
        await Console.Error.WriteLineAsync(ex.Message).ConfigureAwait(false);
        return 1;
      }
      await Console
        .Out.WriteLineAsync($"Check timings in environment '{environment}':")
        .ConfigureAwait(false);
      await Console
        .Out.WriteAsync(Flowthru.Data.Quality.CheckMatrix.Render(timings))
        .ConfigureAwait(false);
      return 0;
    }

    if (parsed.RunChecks)
    {
      return await RunChecksAsync(flowthru, parsed, environment, cancellationToken)
        .ConfigureAwait(false);
    }

    if (parsed.Migrate)
    {
      return await MigrateAsync(provider, parsed, cancellationToken).ConfigureAwait(false);
    }

    if (parsed.Clean)
    {
      return await CleanAsync(provider, parsed, cancellationToken).ConfigureAwait(false);
    }

    if (parsed.Unlock)
    {
      return await UnlockAsync(provider, parsed, cancellationToken).ConfigureAwait(false);
    }

    if (parsed.ListFlows)
    {
      foreach (var label in flowthru.RegisteredFlowLabels)
      {
        await Console.Out.WriteLineAsync(label).ConfigureAwait(false);
      }
      return 0;
    }

    // Per §2.4, all flows registered with the same FlowthruService
    // merge into a single DAG. Three dispatch paths, mutually exclusive
    // (the parser rejects ambiguous combinations):
    //   • --from/--to/--only → service.RunAsync(strategy, …) — the new
    //     FlowSliceStrategy algebra with composition and glob wildcards.
    //   • --flow <label>     → service.RunAsync(flowLabel, …) — the
    //     legacy "slice to flow's declared outputs" path.
    //   • neither            → service.RunAsync((string?)null, …) —
    //     full merged DAG.
    // The parser has no --parallelism flag, so parsed.Options always
    // carries the record default (1). Seed it from the host's
    // ExecutionDefaults so a ConfigureExecution(...) / appsettings value
    // takes effect on the CLI path; the other flags (dry-run, depth, …)
    // pass through untouched. Resolving IOptions here also triggers the
    // Parallelism validator before the run starts.
    var defaults = provider.GetService<IOptions<ExecutionDefaults>>()?.Value;
    var options = defaults is null
      ? parsed.Options
      : parsed.Options with
      {
        Parallelism = defaults.Parallelism,
      };

    var result = parsed.Slice is not null
      ? await flowthru.RunAsync(parsed.Slice, options, cancellationToken).ConfigureAwait(false)
      : await flowthru.RunAsync(parsed.FlowLabel, options, cancellationToken).ConfigureAwait(false);

    return await RenderResult(result).ConfigureAwait(false);
  }

  /// <summary>
  /// Why <paramref name="parsed"/> asks for something this host can't do:
  /// an <c>--env</c> no registered catalog selects, or a <c>--flow</c> no
  /// flow is registered under; <c>null</c> when it can.
  /// </summary>
  private static string? UsageProblem(
    CliArguments parsed,
    IServiceProvider provider,
    IFlowthruService flowthru
  )
  {
    if (
      parsed.Environment is { } environment
      && provider.GetService<FlowthruServiceBuilder>() is { } registry
      && !registry.SelectedEnvironments.Contains(environment, StringComparer.OrdinalIgnoreCase)
    )
    {
      var selected = registry.SelectedEnvironments;
      return $"--env {environment} would change nothing: "
        + (
          selected.Count == 0
            ? "no registered catalog selects an environment. Select one with "
              + "RegisterCatalog<TCatalog>().SelectEnvironment(environment), passing the "
              + "environment RunStandaloneAsync hands to configureServices."
            : $"the registered catalogs select {string.Join(", ", selected.Distinct())}."
        );
    }
    if (parsed.FlowLabel is { } flowLabel && RegisteredFlows(flowthru) is { } registered)
    {
      if (!registered.Contains(flowLabel, StringComparer.Ordinal))
        return $"--flow {flowLabel}: no flow is registered with that label. Registered flows: "
          + $"{string.Join(", ", registered)}.";
    }
    return null;
  }

  /// <summary>
  /// The registered flow labels; <c>null</c> when the flows don't build, which
  /// the run then reports with each error's FT code.
  /// </summary>
  private static IReadOnlyList<string>? RegisteredFlows(IFlowthruService flowthru)
  {
    try
    {
      return flowthru.RegisteredFlowLabels;
    }
    catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
    {
      return null;
    }
  }

  /// <summary>
  /// <c>flowthru catalog list</c>: print every registered catalog's items with
  /// their effective bindings, secrets redacted. Exits <c>0</c> when every
  /// item is listed, and <c>1</c> when a catalog selects an unknown environment
  /// or an item can't be bound (the rest are still listed).
  /// </summary>
  private static async Task<int> ListCatalogAsync(IServiceProvider provider)
  {
    var inspector =
      provider.GetService<Flowthru.Data.Catalog.CatalogInspector>()
      ?? throw new InvalidOperationException(
        "CatalogInspector is not registered. Call services.AddFlowthru(b => …) inside the "
          + "configureServices callback."
      );
    IReadOnlyList<Flowthru.Data.Catalog.CatalogListing> catalogs;
    try
    {
      catalogs = inspector.List();
    }
    catch (PreFlightFailedException ex)
    {
      await Console
        .Error.WriteAsync(ConsoleErrorFormatter.FormatAll(ex.Errors))
        .ConfigureAwait(false);
      return 1;
    }
    await Console
      .Out.WriteAsync(CatalogListText.Render(catalogs, inspector.UnknownLabels()))
      .ConfigureAwait(false);
    var unbound =
      catalogs.Count(c => c.Problem is not null)
      + catalogs.Sum(c => c.Items.Count(i => i.Problem is not null));
    if (unbound == 0)
      return 0;
    await Console
      .Error.WriteLineAsync(
        unbound == 1
          ? "1 catalog or item couldn't be bound; it's marked ✗ above."
          : $"{unbound} catalogs or items couldn't be bound; they're marked ✗ above."
      )
      .ConfigureAwait(false);
    return 1;
  }

  /// <summary>
  /// <c>flowthru migrate</c>: print the plan for upgrading recorded state, and
  /// write it with <c>--apply</c>. Exits <c>0</c> when the plan is shown or
  /// applied, <c>1</c> when a document is blocked or a write fails, and
  /// <c>2</c> when the catalogs to migrate aren't clear.
  /// </summary>
  private static async Task<int> MigrateAsync(
    IServiceProvider provider,
    CliArguments parsed,
    CancellationToken cancellationToken
  )
  {
    var migrator =
      provider.GetService<Flowthru.State.StateMigrator>()
      ?? throw new InvalidOperationException(
        "StateMigrator is not registered. Call services.AddFlowthru(b => …) inside the "
          + "configureServices callback."
      );
    Flowthru.State.MigrationScope scope;
    if (parsed.MigrateAllCatalogs)
      scope = Flowthru.State.MigrationScope.All;
    else if (parsed.MigrateCatalogs.Count > 0)
      scope = new Flowthru.State.MigrationScope.Catalogs(parsed.MigrateCatalogs);
    else if (migrator.CatalogLabels.Count <= 1)
      scope = Flowthru.State.MigrationScope.All;
    else
    {
      await Console
        .Error.WriteLineAsync(
          "This project registers several catalogs: "
            + string.Join(", ", migrator.CatalogLabels)
            + ". Name the ones to migrate with --catalog <labels>, or migrate them all with --all."
        )
        .ConfigureAwait(false);
      return 2;
    }

    Flowthru.State.MigrationPlan plan;
    try
    {
      plan = parsed.ApplyMigration
        ? await migrator
          .ApplyAsync(scope, parsed.StateLockWait, cancellationToken)
          .ConfigureAwait(false)
        : await migrator.PlanAsync(scope, cancellationToken).ConfigureAwait(false);
    }
    catch (PreFlightFailedException ex)
    {
      // The state lock is held, or can't be taken.
      await Console
        .Error.WriteAsync(ConsoleErrorFormatter.FormatAll(ex.Errors))
        .ConfigureAwait(false);
      return 1;
    }
    catch (ArgumentException ex)
    {
      await Console.Error.WriteLineAsync(ex.Message).ConfigureAwait(false);
      return 2;
    }
    catch (InvalidOperationException ex)
    {
      await Console.Error.WriteLineAsync(ex.Message).ConfigureAwait(false);
      return 1;
    }

    var output = new System.Text.StringBuilder();
    if (plan.IsEmpty)
      output.AppendLine("Nothing to migrate: the recorded state is at this Flowthru's versions.");
    foreach (var document in plan.Documents)
    {
      output.AppendLine(
        $"{document.Document} at {document.Location}: "
          + $"{document.FromVersion?.ToString() ?? "new"} → {document.ToVersion}"
      );
      foreach (var step in document.Steps)
        output.AppendLine($"  - {step}");
    }
    foreach (var blocked in plan.Blocked)
      output.AppendLine($"✗ {blocked.Document} at {blocked.Location}: {blocked.Reason}");
    foreach (var note in plan.Notes)
      output.AppendLine($"Note: {note}");
    if (plan.Blocked.Count > 0)
      output.AppendLine("Nothing was written: fix the blocked documents, then run migrate again.");
    else if (plan.Documents.Count > 0)
      output.AppendLine(
        parsed.ApplyMigration ? "Migrated." : "Nothing was written. Run with --apply to migrate."
      );
    await Console.Out.WriteAsync(output.ToString()).ConfigureAwait(false);
    return plan.Blocked.Count > 0 ? 1 : 0;
  }

  /// <summary>One line of <c>flowthru clean</c>'s plan or outcome: a table or a schema.</summary>
  private static string CleanLine(
    Flowthru.State.CleanAction action,
    bool applied,
    bool done,
    string? failure,
    string what,
    string items,
    string reason
  ) =>
    (action, applied, done, failure) switch
    {
      (_, _, _, { } failed) => $"✗ {what} ({items}): {failed}.",
      (Flowthru.State.CleanAction.Drop, true, true, _) => $"⌫ dropped {what} ({items}): {reason}.",
      (Flowthru.State.CleanAction.Drop, _, _, _) => $"⌫ drop {what} ({items}): {reason}.",
      (Flowthru.State.CleanAction.Forget, _, _, _) => $"– {what} ({items}): {reason}.",
      (Flowthru.State.CleanAction.Keep, _, _, _) => $"• keep {what} ({items}): {reason}.",
      _ => $"✗ keep {what} ({items}): {reason}.",
    };

  /// <summary>
  /// <c>flowthru clean</c>: print each table and schema Flowthru owns that it
  /// would drop, and drop them with <c>--apply</c>; <c>clean adopt</c>
  /// records that Flowthru owns existing schemas. Exits <c>0</c> when the plan is
  /// shown or applied, <c>1</c> when something is refused, a drop or adoption
  /// fails, or the recorded metadata can't be used, and <c>2</c> when a
  /// catalog or item label is unknown.
  /// </summary>
  private static async Task<int> CleanAsync(
    IServiceProvider provider,
    CliArguments parsed,
    CancellationToken cancellationToken
  )
  {
    var cleaner =
      provider.GetService<Flowthru.State.NamespaceCleaner>()
      ?? throw new InvalidOperationException(
        "NamespaceCleaner is not registered. Call services.AddFlowthru(b => …) inside the "
          + "configureServices callback."
      );
    var output = new System.Text.StringBuilder();
    try
    {
      if (parsed.Adopt)
      {
        var adoptions = await cleaner
          .AdoptAsync(parsed.AdoptItems, parsed.StateLockWait, cancellationToken)
          .ConfigureAwait(false);
        foreach (var adoption in adoptions)
        {
          var mark = adoption.Succeeded ? "✓" : "✗";
          var where = adoption.Namespace is { } ns ? $" ({ns.Display})" : "";
          output.AppendLine($"{mark} {adoption.Item}{where}: {adoption.Detail}.");
        }
        await Console.Out.WriteAsync(output.ToString()).ConfigureAwait(false);
        if (adoptions.Any(a => a.Outcome == Flowthru.State.AdoptionOutcome.UnknownItem))
          return 2;
        return adoptions.All(a => a.Succeeded) ? 0 : 1;
      }

      var plan = parsed.ApplyClean
        ? await cleaner
          .ApplyAsync(parsed.CleanCatalogs, parsed.StateLockWait, cancellationToken)
          .ConfigureAwait(false)
        : await cleaner.PlanAsync(parsed.CleanCatalogs, cancellationToken).ConfigureAwait(false);
      if (plan.Tables.Count == 0 && plan.Namespaces.Count == 0)
        output.AppendLine("Flowthru owns no table or schema the catalogs' items use.");
      foreach (var entry in plan.Tables)
        output.AppendLine(
          CleanLine(
            entry.Action,
            parsed.ApplyClean,
            entry.Done,
            entry.Failure,
            entry.Table.Display,
            entry.Item,
            entry.Reason
          )
        );
      foreach (var entry in plan.Namespaces)
        output.AppendLine(
          CleanLine(
            entry.Action,
            parsed.ApplyClean,
            entry.Done,
            entry.Failure,
            entry.Namespace.Display,
            string.Join(", ", entry.Items),
            entry.Reason
          )
        );
      if (!parsed.ApplyClean && plan.ChangesAnything)
        output.AppendLine("Nothing was dropped. Run with --apply to clean.");
      await Console.Out.WriteAsync(output.ToString()).ConfigureAwait(false);
      return plan.HasProblems ? 1 : 0;
    }
    catch (PreFlightFailedException ex)
    {
      // The state lock is held, or can't be taken.
      await Console
        .Error.WriteAsync(ConsoleErrorFormatter.FormatAll(ex.Errors))
        .ConfigureAwait(false);
      return 1;
    }
    catch (ArgumentException ex)
    {
      await Console.Error.WriteLineAsync(ex.Message).ConfigureAwait(false);
      return 2;
    }
    catch (InvalidOperationException ex)
    {
      await Console.Error.WriteLineAsync(ex.Message).ConfigureAwait(false);
      return 1;
    }
  }

  /// <summary>
  /// <c>flowthru check</c>: evaluate the <c>OnDemand</c> checks, print each
  /// outcome and each observed value, and exit with the number of checked
  /// items marked invalid, or <see cref="CheckExitCodes.CouldNotCheck"/>
  /// (<see cref="CheckExitCodes"/>).
  /// </summary>
  private static async Task<int> RunChecksAsync(
    IFlowthruService flowthru,
    CliArguments parsed,
    string environment,
    CancellationToken cancellationToken
  )
  {
    Flowthru.Data.Quality.OnDemandReport report;
    try
    {
      report = await flowthru
        .CheckAsync(parsed.CheckItems, parsed.ForceChecks, parsed.StateLockWait, cancellationToken)
        .ConfigureAwait(false);
    }
    catch (PreFlightFailedException ex)
    {
      // The flows don't build (e.g. an unknown environment), the recorded
      // state is refused, or the state lock is held: report it with each
      // error's FT code, as a run does.
      await Console
        .Error.WriteAsync(ConsoleErrorFormatter.FormatAll(ex.Errors))
        .ConfigureAwait(false);
      return CheckExitCodes.CouldNotCheck;
    }
    catch (InvalidOperationException ex)
    {
      // Any other reason the flows don't build: report it.
      await Console.Error.WriteLineAsync(ex.Message).ConfigureAwait(false);
      return CheckExitCodes.CouldNotCheck;
    }
    if (report.UnknownItems.Count > 0)
    {
      await Console
        .Error.WriteLineAsync(
          $"No registered flow uses item(s): {string.Join(", ", report.UnknownItems)}."
        )
        .ConfigureAwait(false);
      return CheckExitCodes.CouldNotCheck;
    }

    await Console
      .Out.WriteLineAsync($"On-demand checks in environment '{environment}':")
      .ConfigureAwait(false);
    var reports = report
      .Resources.Select(r => new Flowthru.Data.Quality.ItemReport(
        r.Resource.DisplayName,
        r.Results
      ))
      .Concat(report.Items);
    var any = false;
    foreach (var item in reports)
    {
      if (item.LoadError is { } loadError)
      {
        any = true;
        await Console
          .Error.WriteLineAsync(
            $"✗ {item.ItemLabel}: couldn't load the stored data ({loadError.Message})"
          )
          .ConfigureAwait(false);
      }
      foreach (var result in item.Results)
      {
        any = true;
        var line = result.Outcome switch
        {
          Flowthru.Data.Quality.CheckOutcome.Passed => $"✓ {item.ItemLabel}: {result.Label}"
            + (result.Reused ? " (cached)" : ""),
          Flowthru.Data.Quality.CheckOutcome.Skipped =>
            $"– {item.ItemLabel}: {result.Label} ({result.Detail})",
          _ when result.Severity == Flowthru.Data.Quality.CheckSeverity.Error =>
            $"✗ {item.ItemLabel}: {result.Label} ({result.Detail})",
          _ => $"⚠ {item.ItemLabel}: {result.Label} ({result.Detail})",
        };
        var writer =
          result.Failed && result.Severity == Flowthru.Data.Quality.CheckSeverity.Error
            ? Console.Error
            : Console.Out;
        await writer.WriteLineAsync(line).ConfigureAwait(false);
      }
      // Observations are values, not outcomes: printed, never gating.
      foreach (var observation in item.Observations)
      {
        any = true;
        await Console
          .Out.WriteLineAsync(
            $"◆ {item.ItemLabel}: {observation.Label} = {observation.Display}"
              + (observation.Reused ? " (cached)" : "")
          )
          .ConfigureAwait(false);
      }
    }
    foreach (var label in report.InvalidItems)
    {
      await Console
        .Out.WriteLineAsync(
          $"⊘ {label}: marked invalid; readers refuse it until a step rewrites it"
        )
        .ConfigureAwait(false);
    }
    if (!any)
    {
      await Console
        .Out.WriteLineAsync(
          "No check runs on demand (add CheckAt.OnDemand to a check's at:, as in at: CheckAt.Auto | CheckAt.OnDemand)."
        )
        .ConfigureAwait(false);
    }
    if (report.StateLockLost is { } lost)
    {
      var classified = RuntimeErrorClassifier.Classify(lost);
      await Console
        .Error.WriteLineAsync($"✗ state lock: {ConsoleErrorFormatter.Format(classified)}")
        .ConfigureAwait(false);
    }
    return CheckExitCodes.For(report);
  }

  /// <summary>
  /// <c>flowthru unlock</c>: show who holds each recorded-metadata document's
  /// state lock, and with <c>--apply</c> remove the named holders (or, with
  /// <c>--all</c>, reset every lock record). Exits <c>0</c> when shown or
  /// applied, <c>1</c> when a lock record can't be read or written, and
  /// <c>2</c> when a named holder holds no lock.
  /// </summary>
  private static async Task<int> UnlockAsync(
    IServiceProvider provider,
    CliArguments parsed,
    CancellationToken cancellationToken
  )
  {
    var locks =
      provider.GetService<Flowthru.State.StateLocks>()
      ?? throw new InvalidOperationException(
        "StateLocks is not registered. Call services.AddFlowthru(b => …) inside the "
          + "configureServices callback."
      );
    IReadOnlyList<Flowthru.State.StateLockStatus> statuses;
    try
    {
      statuses = parsed.ApplyUnlock
        ? await locks
          .BreakAsync(parsed.UnlockHolders, parsed.UnlockAll, parsed.ForceUnlock, cancellationToken)
          .ConfigureAwait(false)
        : await locks.ListAsync(cancellationToken).ConfigureAwait(false);
    }
    catch (InvalidOperationException ex)
    {
      await Console.Error.WriteLineAsync(ex.Message).ConfigureAwait(false);
      return 1;
    }

    var now = DateTimeOffset.UtcNow;
    var output = new System.Text.StringBuilder();
    var named = parsed.UnlockHolders.ToHashSet(StringComparer.Ordinal);
    var refused = 0;
    var found = new HashSet<string>(StringComparer.Ordinal);
    foreach (var status in statuses)
    {
      if (!status.CanLock)
      {
        output.AppendLine($"✗ {status.Location}: its store can't hold a state lock (FT3031).");
        continue;
      }
      if (status.Problem is { } problem)
        output.AppendLine($"✗ {status.Location}: {problem}.");
      else if (status.Holders.Count == 0 && status.Removed.Count == 0)
        output.AppendLine($"• {status.Location}: not locked.");
      else
        output.AppendLine($"• {status.Location}:");
      foreach (var removed in status.Removed)
      {
        found.Add(removed.Id);
        output.AppendLine($"  ⌫ removed {removed.Describe()}");
      }
      var refusedIds = status.Refused.Select(h => h.Id).ToHashSet(StringComparer.Ordinal);
      foreach (var holder in status.Holders)
      {
        if (named.Contains(holder.Id))
          found.Add(holder.Id);
        var live = holder.ExpiresAt > now;
        var expired = live ? "" : " — expired; the next operation drops it";
        if (refusedIds.Contains(holder.Id))
        {
          refused++;
          output.AppendLine(
            $"  ✗ kept {holder.Describe()}: its lease is live, so it is still {Doing(holder)}"
          );
          continue;
        }
        var removing = !parsed.ApplyUnlock && (parsed.UnlockAll || named.Contains(holder.Id));
        var line = (removing, live) switch
        {
          (true, true) =>
            $"⌫ would remove {holder.Describe()} — live: still {Doing(holder)}; needs --force",
          (true, false) => $"⌫ would remove {holder.Describe()}{expired}",
          _ => $"- {holder.Describe()}{expired}",
        };
        output.AppendLine($"  {line}");
      }
      if (status.Writer is { } writer && writer.ExpiresAt > now)
        output.AppendLine($"  ✎ {writer.Id} is saving the document");
    }
    var unknown = named.Where(id => !found.Contains(id)).ToList();
    foreach (var id in unknown)
      output.AppendLine($"✗ No state lock is held by {id}.");
    if (refused > 0)
      output.AppendLine(
        "Nothing live was removed. Removing a live holder lets other operations in while it "
          + "works, and it then fails with FT4011; let it finish, or run with --apply --force."
      );
    if (!parsed.ApplyUnlock && (parsed.UnlockAll || named.Count > 0) && unknown.Count < named.Count)
      output.AppendLine("Nothing was removed. Run with --apply to remove them.");
    await Console.Out.WriteAsync(output.ToString()).ConfigureAwait(false);
    if (statuses.Any(s => s.Problem is not null && !(parsed.ApplyUnlock && parsed.UnlockAll)))
      return 1;
    if (unknown.Count > 0)
      return 2;
    return refused > 0 ? 1 : 0;
  }

  /// <summary>What a live holder of <paramref name="holder"/>'s kind is in the middle of.</summary>
  private static string Doing(Flowthru.State.StateLockHolder holder) =>
    holder.Operation switch
    {
      "run" => "running and may yet save its invalid marks",
      "check" => "checking stored data and will save the marks it finds",
      "migrate" => "rewriting the recorded metadata (exclusive)",
      "clean" => "dropping what Flowthru owns and rewriting ownership records (exclusive)",
      "adopt" => "recording which namespaces Flowthru owns (exclusive)",
      var other => $"running `{other}`",
    };

  internal static async Task<int> RenderResult(FlowResult result)
  {
    foreach (var stepResult in result.StepResults)
    {
      switch (stepResult)
      {
        case StepResult.Succeeded s:
          // A step the cache plan short-circuited didn't run: say so.
          var reason = s.Reason is { } r ? $" ({r})" : "";
          await Console.Out.WriteLineAsync($"✓ {s.StepLabel}{reason}").ConfigureAwait(false);
          break;
        case StepResult.Skipped sk:
          await Console
            .Out.WriteLineAsync($"- {sk.StepLabel} (skipped: {sk.Reason})")
            .ConfigureAwait(false);
          break;
        case StepResult.Failed f:
          var report = RuntimeErrorClassifier.Classify(f.Error);
          await Console
            .Error.WriteLineAsync($"✗ {f.StepLabel}: {ConsoleErrorFormatter.Format(report)}")
            .ConfigureAwait(false);
          break;
      }
    }
    return result.IsSuccess ? 0 : 1;
  }
}
