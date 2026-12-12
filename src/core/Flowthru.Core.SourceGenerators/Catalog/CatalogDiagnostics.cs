using Microsoft.CodeAnalysis;

namespace Flowthru.Core.SourceGenerators.Catalog;

/// <summary>
/// Diagnostic descriptors for catalog item declarations, in the
/// <c>FT14xx</c> range.
/// </summary>
public static class CatalogDiagnostics
{
  private const string Category = "Flowthru.Catalog";

  /// <summary>
  /// FT1401: a row item's <c>.Check</c> binds to the single-value form
  /// (<c>Func&lt;IEnumerable&lt;TRow&gt;, bool&gt;</c>) instead of building
  /// through the dataset metric builder.
  /// </summary>
  public static readonly DiagnosticDescriptor RowItemValueCheck =
    new(
      id: "FT1401",
      title: "Single-value Check on a row item",
      messageFormat: "This .Check on a row item of '{0}' receives every row at once. Check each row "
        + "with .CheckEach(condition: row => …), or the dataset through the metric builder "
        + "(condition: r => r.RowCount().MustBeGreaterThan(0)): dataset checks are folds, so they "
        + "can run on a stream.",
      category: Category,
      defaultSeverity: DiagnosticSeverity.Error,
      isEnabledByDefault: true,
      description: "Every dataset metric is a fold over rows, which keeps checks streamable, "
        + "exportable to ODCS and able to be pushed down to a store. C# binds a row item's "
        + ".Check(condition: rows => …) to the single-value overload, since no constraint can say "
        + "'T is not IEnumerable', so this analyzer rejects it."
    );

  /// <summary>
  /// FT1402: a dataset check asks to run on a pre-flight sample.
  /// </summary>
  public static readonly DiagnosticDescriptor SampledDatasetCheck =
    new(
      id: "FT1402",
      title: "Dataset check on a pre-flight sample",
      messageFormat: "Dataset check \"{0}\" asks for CheckAt.PreFlightSample, but a sample can show a "
        + "dataset metric failing, never passing (duplicates can hide outside the sample). Use "
        + "CheckAt.PreFlightFull.",
      category: Category,
      defaultSeverity: DiagnosticSeverity.Error,
      isEnabledByDefault: true,
      description: "An explicit at: never forces an impossible cell, and the engine reports "
        + "requests it can't honor. A dataset metric needs every row."
    );

  /// <summary>
  /// FT1403: a check asks to run before or after write on an item declared
  /// <c>.ReadOnly()</c>.
  /// </summary>
  public static readonly DiagnosticDescriptor WriteTimingOnReadOnlyItem =
    new(
      id: "FT1403",
      title: "Write timing on a read-only item",
      messageFormat: "Check \"{0}\" asks for {1}, but the item is declared .ReadOnly(), so "
        + "no step ever writes it. Check it at pre-flight or BeforeRead instead.",
      category: Category,
      defaultSeverity: DiagnosticSeverity.Error,
      isEnabledByDefault: true,
      description: "BeforeWrite and AfterWrite can't happen on an item that is never written."
    );

  /// <summary>
  /// FT1404: a resource check asks to run outside pre-flight and on-demand.
  /// </summary>
  public static readonly DiagnosticDescriptor ResourceCheckTiming =
    new(
      id: "FT1404",
      title: "Resource check outside pre-flight",
      messageFormat: "Resource check \"{0}\" asks for {1}. A resource check probes a shared "
        + "resource, not an item's data, so it runs only at PreFlightSample, PreFlightFull or "
        + "OnDemand.",
      category: Category,
      defaultSeverity: DiagnosticSeverity.Error,
      isEnabledByDefault: true,
      description: "A resource check at a non-pre-flight timing is reported, not ignored."
    );

  /// <summary>
  /// FT1407: a built-in check asks for a timing it can't run at, or a write
  /// target on an item declared <c>.ReadOnly()</c>
  /// (built-ins opt-in since 2026-11-30).
  /// </summary>
  public static readonly DiagnosticDescriptor BuiltinCheckTiming =
    new(
      id: "FT1407",
      title: "Built-in check at a timing it can't run at",
      messageFormat: "Built-in check \"{0}\" can't run as declared: {1}",
      category: Category,
      defaultSeverity: DiagnosticSeverity.Error,
      isEnabledByDefault: true,
      description: "An explicit at: never forces an impossible cell. Built-in checks probe "
        + "the store, so they run only at PreFlightSample, PreFlightFull or OnDemand; \"every row "
        + "should deserialize\" reads every row, so not on the sample; and an item declared "
        + ".ReadOnly() has no write target to probe."
    );

  /// <summary>
  /// FT1408: an observation asks for a timing it can't run at: a
  /// pre-flight sample, or a write timing on an item declared
  /// <c>.ReadOnly()</c>.
  /// </summary>
  public static readonly DiagnosticDescriptor ObservationTiming =
    new(
      id: "FT1408",
      title: "Observation at a timing it can't run at",
      messageFormat: "Observation \"{0}\" can't run as declared: {1}",
      category: Category,
      defaultSeverity: DiagnosticSeverity.Error,
      isEnabledByDefault: true,
      description: "An observation takes the same at: as a check and is narrowed like a "
        + "dataset check's. A pre-flight sample doesn't describe the stored data, and an item "
        + "declared .ReadOnly() is never written, so those timings would be dropped "
        + "silently."
    );

  /// <summary>
  /// FT1409: a check inside <c>CheckGroup(at: …)</c> declares its own
  /// <c>at:</c> that the group's can't narrow: the two share no timing, or
  /// only one holds <c>Auto</c> and the other names a timing outside it.
  /// </summary>
  public static readonly DiagnosticDescriptor GroupedCheckSharesNoTiming =
    new(
      id: "FT1409",
      title: "Grouped check's at: can't be narrowed by its group's",
      messageFormat: "Check \"{0}\" declares {1}, which can't be narrowed by its group's {2}: "
        + "{3}. Drop its at: to run at the group's timings, or move it out of the group.",
      category: Category,
      defaultSeverity: DiagnosticSeverity.Error,
      isEnabledByDefault: true,
      description: "A check in a group runs at the timings its own at: shares with the "
        + "group's, and an explicit set never widens. When the two share no timing, the check "
        + "would run nowhere; when only one holds Auto, the shared timings depend on the item's "
        + "role in each run. Either way the declaration throws when the catalog is first read; "
        + "this reports it at build time."
    );

  /// <summary>
  /// FT1405: a check or observation passes its label positionally.
  /// </summary>
  public static readonly DiagnosticDescriptor CheckLabelNotNamed =
    new(
      id: "FT1405",
      title: "Check label passed positionally",
      messageFormat: "Name the label of this .{0}: write label: \"…\", so the declaration reads as "
        + "the condition, then the sentence that names it",
      category: Category,
      defaultSeverity: DiagnosticSeverity.Error,
      isEnabledByDefault: true,
      description: "Every check argument is named at the call site (condition:, label:, "
        + "at:, ttl:, severity:, id:), and an analyzer enforces at least label:."
    );

  /// <summary>
  /// FT1406: an item label isn't a valid configuration key segment.
  /// </summary>
  public static readonly DiagnosticDescriptor ItemLabelNotConfigurationKey =
    new(
      id: "FT1406",
      title: "Item label is not a valid configuration key",
      messageFormat: "Item label \"{0}\" isn't a valid configuration key: {1}. Its overrides live "
        + "under Flowthru:Catalog:<Label>:<Key>, so no override could reach it.",
      category: Category,
      defaultSeverity: DiagnosticSeverity.Error,
      isEnabledByDefault: true,
      description: "Values resolve from IConfiguration keyed by label "
        + "(Flowthru:Catalog:<Label>:<Key>), so a label must be one configuration key segment: "
        + "not blank, no ':' (and no '__', which environment variables turn into ':'), and no "
        + "surrounding whitespace."
    );

  /// <summary>
  /// FT1410: an item declared without <c>.Bind(…)</c> in a catalog in strict
  /// mode (<c>RequireExplicitBindings =&gt; true</c>).
  /// </summary>
  public static readonly DiagnosticDescriptor MissingBindInStrictCatalog =
    new(
      id: "FT1410",
      title: "Item declared without .Bind in a strict catalog",
      messageFormat: "Item \"{0}\" has no .Bind, but its catalog requires explicit bindings "
        + "(RequireExplicitBindings => true). Add .Bind(b => …) to choose where the item lives.",
      category: Category,
      defaultSeverity: DiagnosticSeverity.Error,
      isEnabledByDefault: true,
      description: "An item with no .Bind gets an in-memory binding, which only suits an "
        + "intermediate written and read within the run. A catalog in strict mode makes every "
        + "binding a deliberate choice, so a missing .Bind is a build error."
    );

  /// <summary>
  /// FT1411: a catalog item's doc comment isn't well-formed XML, so none of
  /// its metadata (description, custom properties) can be read.
  /// </summary>
  public static readonly DiagnosticDescriptor MalformedItemDocComment =
    new(
      id: "FT1411",
      title: "Catalog item doc comment is not well-formed XML",
      messageFormat: "The doc comment on catalog item '{0}' isn't well-formed XML ({1}), so its "
        + "description and custom properties are not registered",
      category: Category,
      defaultSeverity: DiagnosticSeverity.Warning,
      isEnabledByDefault: true,
      description: "An item's <summary> and custom doc elements (<grain>, …) become "
        + "its catalog metadata. A typo in a tag drops all of it; fix the XML."
    );

  /// <summary>
  /// FT1412: an environment case has no public parameterless constructor, so
  /// the host can't create it when it selects the environment by name.
  /// </summary>
  public static readonly DiagnosticDescriptor EnvironmentCaseWithoutParameterlessConstructor =
    new(
      id: "FT1412",
      title: "Environment case has no public parameterless constructor",
      messageFormat: "Environment case '{0}' of '{1}' needs a public parameterless constructor: "
        + "the host creates the case it selects by name, and environment cases carry no "
        + "dependencies",
      category: Category,
      defaultSeverity: DiagnosticSeverity.Error,
      isEnabledByDefault: true,
      description: "SelectEnvironment(name) finds the case of the closed environment "
        + "type with that name and creates it with its public parameterless constructor. A case "
        + "without one fails at startup; per-environment values belong in .Bind, not in the case."
    );

  /// <summary>
  /// FT1413: an environment case isn't sealed. It is still a case, but a
  /// type deriving from it elsewhere would match its arm while being a
  /// different environment.
  /// </summary>
  public static readonly DiagnosticDescriptor UnsealedEnvironmentCase =
    new(
      id: "FT1413",
      title: "Environment case is not sealed",
      messageFormat: "Environment case '{0}' of '{1}' should be sealed: each environment is "
        + "exactly one case",
      category: Category,
      defaultSeverity: DiagnosticSeverity.Warning,
      isEnabledByDefault: true,
      description: "Every non-abstract type nested in a closed environment type and deriving "
        + "from it is a case, sealed or not, and FT0001 requires every switch to handle it. "
        + "Sealing a case keeps the set of environments exactly the types declared in the "
        + "environment type."
    );

  /// <summary>
  /// FT1414: a capability view (<c>.AsStream()</c>, <c>.InPlace()</c>) on a
  /// catalog item whose declaration didn't opt into the capability the view,
  /// or the operation it's passed to, needs. The opt-in is what makes the
  /// compiler check that every binding has it.
  /// </summary>
  public static readonly DiagnosticDescriptor ViewWithoutOptIn =
    new(
      id: "FT1414",
      title: "Capability view on an item whose declaration doesn't opt in",
      messageFormat: "Item '{0}' is used through .{1}(), which needs {2}, but its declaration "
        + "doesn't opt in. Add {2} to the declaration, before .Bind, so the compiler checks "
        + "that every binding supports it.",
      category: Category,
      defaultSeverity: DiagnosticSeverity.Error,
      isEnabledByDefault: true,
      description: "A view such as .AsStream() or .InPlace() needs a capability from the item's "
        + "binding, and an operation the view is passed to may need a particular one (a bulk "
        + "transfer's source needs .BulkExportable()). The declaration's opt-in makes the "
        + "compiler check every Bind arm for it; without the opt-in the view would fail when "
        + "the flow is wired or the item is read."
    );

  /// <summary>
  /// FT1415: a step's <c>inputs:</c> argument names a catalog item whose
  /// declaration is <c>.WriteOnly()</c>. The mirror of FT1102 for outputs.
  /// </summary>
  public static readonly DiagnosticDescriptor WriteOnlyItemInInputPosition =
    new(
      id: "FT1415",
      title: "Write-only catalog item used as step input",
      messageFormat: "Item '{0}' is declared .WriteOnly(), so no step may read it, but this step "
        + "takes it as an input. Read another item, or drop .WriteOnly() from its declaration.",
      category: Category,
      defaultSeverity: DiagnosticSeverity.Error,
      isEnabledByDefault: true,
      description: "A .WriteOnly() item refuses Load, and hermetic pre-flight fails a flow that "
        + "reads it (FT3010). Where the analyzer can read the item's declaration (in this "
        + "project, or from the attribute Flowthru generates on another project's catalog), it "
        + "reports the read at build time instead."
    );

  /// <summary>
  /// FT1416: a declaration still calls <c>.Constrain(…)</c>, which is removed.
  /// Reported so <c>dotnet format analyzers</c> can migrate it: the code fix
  /// rewrites the trait assignments it understands into constraints and
  /// opt-ins.
  /// </summary>
  public static readonly DiagnosticDescriptor ConstrainRemoved =
    new(
      id: "FT1416",
      title: ".Constrain(…) is replaced by constraints and opt-ins",
      messageFormat: "Item '{0}' calls .Constrain(…), which is removed. {1}.",
      category: Category,
      defaultSeverity: DiagnosticSeverity.Error,
      isEnabledByDefault: true,
      description: "An item's constraints are declared values now. CanWrite = false is "
        + ".ReadOnly(), CanRead = false is .WriteOnly(), WriteCapacity = n is .MaxWriters(n), "
        + "ReadCapacity = n is .MaxReaders(n), IsPersistent = true is the .Persistent() opt-in "
        + "and CanStream = true is .Streamable(). CanAppend and IsTransactional have no "
        + "replacement: the write mode belongs to the binding, and a binding whose halves "
        + "stage already writes all-or-nothing (.Staged() keeps a write out of sight until its "
        + "checks pass)."
    );

  /// <summary>
  /// FT1417: an item declaration calls a capability opt-in
  /// (<c>.Transient()</c>, <c>.Streamable()</c>, <c>.Staged()</c>, …) after
  /// <c>.Bind(…)</c>. The opt-in has to come first, so the compiler checks
  /// every binding for the capability; after <c>.Bind</c> it throws when the
  /// catalog is built. The code fix moves it before <c>.Bind</c>.
  /// </summary>
  public static readonly DiagnosticDescriptor OptInAfterBind =
    new(
      id: "FT1417",
      title: "Capability opt-in declared after .Bind(…)",
      messageFormat: "Item '{0}' declares .{1}() after .Bind(…). Declare it before .Bind(…), so "
        + "the compiler checks every binding for it.",
      category: Category,
      defaultSeverity: DiagnosticSeverity.Error,
      isEnabledByDefault: true,
      description: "An opt-in narrows what .Bind(…) accepts: each binding, in every environment, "
        + "must have the capability, and a binding that doesn't is a compile error on that arm. "
        + "Declared after .Bind(…), there is nothing left to check, so building the catalog "
        + "throws. The code fix moves the opt-in to just before .Bind(…)."
    );

  /// <summary>
  /// FT1426: an item declaration calls <c>.Bind(…)</c> on a chain that is
  /// already bound. The second binding would replace the first, so building
  /// the catalog throws; this reports it at build time.
  /// </summary>
  public static readonly DiagnosticDescriptor BindTwice =
    new(
      id: "FT1426",
      title: "Item declaration binds twice",
      messageFormat: "Item '{0}' calls .Bind(…) twice. Bind it once; to choose a binding by "
        + "environment, bind per environment with .Bind((env, b) => …).",
      category: Category,
      defaultSeverity: DiagnosticSeverity.Error,
      isEnabledByDefault: true,
      description: "An item has one binding: a second .Bind(…) would silently replace the "
        + "first, so building the catalog throws. Remove one of them, or bind per environment."
    );

  /// <summary>
  /// FT1427: an item declares <c>.CheckExists()</c> at <c>Auto</c>, which
  /// every item runs without declaring it. The code fix removes the call; run
  /// it over a solution with <c>dotnet format analyzers --diagnostics FT1427</c>.
  /// </summary>
  public static readonly DiagnosticDescriptor RedundantCheckExists =
    new(
      id: "FT1427",
      title: ".CheckExists() is on by default",
      messageFormat: "Item '{0}' declares .CheckExists(), which every item runs without "
        + "declaring it. Remove it; declare it only to give it other timings.",
      category: Category,
      defaultSeverity: DiagnosticSeverity.Warning,
      isEnabledByDefault: true,
      description: "\"should exist\" is on by default: an item the run reads without writing "
        + "it fails pre-flight when it isn't there. Declaring .CheckExists() without at: (or "
        + "with at: CheckAt.Auto) restates the default. Opt out with .WithoutCheckExists()."
    );

  /// <summary>
  /// FT1428: an explicit <c>at:</c> on an item declared <c>.ReadOnly()</c>
  /// spells out every timing <c>Auto</c> derives there, plus maybe others.
  /// The code fix writes <c>CheckAt.Auto | …</c> for the rest, or drops
  /// <c>at:</c> when nothing is left.
  /// </summary>
  public static readonly DiagnosticDescriptor RestatedAutoTimings =
    new(
      id: "FT1428",
      title: "Explicit at: restates the Auto timings",
      messageFormat: "\"{0}\" declares {1}, which spells out what Auto derives on an item "
        + "declared .ReadOnly() ({2}). Write {3}.",
      category: Category,
      defaultSeverity: DiagnosticSeverity.Info,
      isEnabledByDefault: true,
      description: "CheckAt.Auto combines with other timings: CheckAt.Auto | CheckAt.OnDemand "
        + "runs at the derived timings and on demand. Restating the derived ones by hand repeats "
        + "the engine's rules in the catalog, and they stop matching if the rules change."
    );

  /// <summary>
  /// FT1419: the catalog item handed to <c>UseRecordedMetadataStorage(sp =&gt; …)</c>
  /// isn't declared <c>.Persistent()</c>. Recorded metadata holds what no run
  /// can regenerate, so every binding of it must persist; the opt-in makes the
  /// compiler check each one. Pre-flight refuses what the analyzer can't see
  /// (FT3033).
  /// </summary>
  public static readonly DiagnosticDescriptor RecordedMetadataNotPersistent =
    new(
      id: "FT1419",
      title: "Recorded metadata item isn't declared .Persistent()",
      messageFormat: "Item '{0}' holds the host's recorded metadata, but its declaration isn't "
        + ".Persistent(). Add .Persistent() before .Bind, so the compiler checks that every "
        + "binding keeps its data past the run.",
      category: Category,
      defaultSeverity: DiagnosticSeverity.Error,
      isEnabledByDefault: true,
      description: "Recorded metadata holds invalid marks and ownership records, which no run can "
        + "regenerate: kept in memory, they would be lost with the process. The binding "
        + "overloads demand a persistent medium in their type; an item handed to the item "
        + "overload carries that promise only when it is declared .Persistent(). Where the "
        + "analyzer can't read the declaration, pre-flight refuses the item instead (FT3033)."
    );

  /// <summary>
  /// FT1420: an override of <c>CatalogAbstract.BindRecordedMetadata</c> still
  /// returns <c>IBinding&lt;RecordedMetadata&gt;?</c>. The hook now returns a
  /// binding whose medium half persists, so a memory binding doesn't compile
  /// there. The code fix changes the return type.
  /// </summary>
  public static readonly DiagnosticDescriptor RecordedMetadataBindingUntyped =
    new(
      id: "FT1420",
      title: "BindRecordedMetadata override returns an untyped binding",
      messageFormat: "'{0}.BindRecordedMetadata' returns IBinding<RecordedMetadata>?. It returns "
        + "IBinding<RecordedMetadata, object, IPersistentMedium>? now, so the compiler checks "
        + "that the binding persists.",
      category: Category,
      defaultSeverity: DiagnosticSeverity.Error,
      isEnabledByDefault: true,
      description: "A catalog's recorded metadata must persist, so the hook's return type names "
        + "a persistent medium half: a file, an S3 object or an EF Core document converts to "
        + "it, and b.Memory() doesn't. The code fix rewrites the override's return type; run "
        + "`dotnet format analyzers --diagnostics FT1420` to migrate a solution."
    );

  /// <summary>
  /// FT1425: a <c>FlowBuilder.AddStep</c> call passes, as one of its
  /// <c>outputs:</c>, a catalog item whose binding can only be read in at
  /// least one environment: its format half isn't an <c>IWritableFormat</c>
  /// (Excel), its medium half isn't an <c>IWritableMedium</c> (HTTP), or its
  /// store is neither (a GraphQL query). Judged once the whole compilation is
  /// read, since the catalog and the flow are usually in different files.
  /// </summary>
  public static readonly DiagnosticDescriptor UnwritableItemInOutputPosition =
    new(
      id: "FT1425",
      title: "Step output whose binding can only be read",
      messageFormat: "Item '{0}' is a step output, but {1}, so the write would fail. Bind it to "
        + "a writable format and medium in every environment, or read it instead of writing it.",
      category: Category,
      defaultSeverity: DiagnosticSeverity.Error,
      isEnabledByDefault: true,
      description: "A binding can be written when its format half is an IWritableFormat and its "
        + "medium half an IWritableMedium; a store fills both. Excel files, HTTP resources and "
        + "GraphQL queries (without WithMutation) can only be read. Where the analyzer can read "
        + "the item's declaration (in this project, or from the attribute Flowthru generates on "
        + "another project's catalog), it reports the write at build time; otherwise hermetic "
        + "pre-flight refuses it (FT3013).",
      customTags: WellKnownDiagnosticTags.CompilationEnd
    );

  /// <summary>
  /// FT1421: <c>.AtPath("…")</c> is given a relative path literal. A local
  /// binding names the root its path is under (<c>.OnLocal(root).At(path)</c>);
  /// <c>AtPath</c> keeps only absolute paths.
  /// </summary>
  public static readonly DiagnosticDescriptor RelativeAtPath =
    new(
      id: "FT1421",
      title: "AtPath given a relative path",
      messageFormat: "AtPath(\"{0}\") is relative, so it would depend on the current directory. "
        + "Name the root it's under: .OnLocal(LocalRoot.Data).At(\"{0}\"), or a root the "
        + "catalog declares.",
      category: Category,
      defaultSeverity: DiagnosticSeverity.Error,
      isEnabledByDefault: true,
      description: "A local binding names the directory its path is under, as an S3 binding "
        + "names its bucket: b.Csv().OnLocal(Roots.Data).At(\"companies.csv\"), with the host "
        + "binding the root (flowthru.BindRoot(Roots.Data, directory)). AtPath takes only an "
        + "absolute path, for a one-off file outside every root. The code fix moves the path "
        + "onto Core's well-known root LocalRoot.Data; run `dotnet format analyzers "
        + "--diagnostics FT1421` to migrate a solution."
    );

  /// <summary>
  /// FT1422: the host-wide data root is removed: <c>UseDataRoot(…)</c> on the
  /// builder, or <c>dataRoot:</c> on a <c>BindingContext</c>.
  /// </summary>
  public static readonly DiagnosticDescriptor DataRootRemoved =
    new(
      id: "FT1422",
      title: "The data root is replaced by named roots",
      messageFormat: "{0} is removed: local bindings name their root. Use {1}.",
      category: Category,
      defaultSeverity: DiagnosticSeverity.Error,
      isEnabledByDefault: true,
      description: "One host-wide data root linked every relative path to a directory set "
        + "elsewhere. A local binding now names its root (.OnLocal(root).At(path)) and the host "
        + "binds each root: flowthru.BindRoot(LocalRoot.Data, directory), or "
        + "new BindingContext().WithRoot(LocalRoot.Data, directory) for a catalog built outside "
        + "a host. The code fix rewrites both onto LocalRoot.Data; run `dotnet format analyzers "
        + "--diagnostics FT1422` to migrate a solution."
    );
}
