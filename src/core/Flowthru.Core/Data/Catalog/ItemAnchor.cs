using System.Runtime.CompilerServices;
using Flowthru.Data.Quality;
using Flowthru.Data.Storage;

namespace Flowthru.Data.Catalog;

/// <summary>
/// The environment type of a catalog that runs in one environment. The static
/// <see cref="Item.Of{T}(string)"/> entry point gives anchors this environment;
/// single-environment catalogs derive from plain <see cref="CatalogAbstract"/>.
/// </summary>
/// <remarks>
/// It is deliberately not a closed sum of environments, so the
/// environment-switching <c>Bind((env, b) => …)</c> overload doesn't apply to it.
/// </remarks>
public sealed record SingleEnvironment
{
  private SingleEnvironment() { }

  /// <summary>The one value of the single environment.</summary>
  public static SingleEnvironment Instance { get; } = new();
}

/// <summary>
/// What every item declaration has, whatever capabilities it opted into: its
/// label, container type <typeparamref name="T"/>, environment type
/// <typeparamref name="TEnv"/>, checks, observations, constraints and binding.
/// The chain methods return <typeparamref name="TAnchor"/>, the concrete
/// anchor, so checks can be declared before or after an opt-in or a
/// <c>Bind</c> without losing either.
/// </summary>
/// <remarks>
/// Anchors are immutable: each chain method returns a new anchor. The two
/// concrete anchors are <see cref="ItemAnchor{T, TEnv}"/> (no opt-ins; any
/// binding) and <see cref="ItemAnchor{T, TEnv, TFormat, TMedium}"/> (after an
/// opt-in such as <c>.Streamable()</c>; every binding must have the
/// capabilities). An anchor with no binding is bound in memory when declared.
/// </remarks>
/// <typeparam name="T">The item's container type.</typeparam>
/// <typeparam name="TEnv">
/// The catalog's environment type; <see cref="SingleEnvironment"/> for
/// single-environment catalogs.
/// </typeparam>
/// <typeparam name="TAnchor">The concrete anchor type.</typeparam>
public abstract class ItemAnchorBase<T, TEnv, TAnchor>
  where T : notnull
  where TAnchor : ItemAnchorBase<T, TEnv, TAnchor>
{
  private protected ItemAnchorBase(
    string label,
    IBinding<T>? binding,
    Func<TEnv, BindingBuilder<T>, IBinding<T>>? environmentBinding,
    ItemChecks<T>? checks,
    ItemConstraints? constraints,
    ItemObservations<T>? observations,
    BuiltinCheckSet? builtins,
    DeclaredTraits<T>? traits
  )
  {
    Traits = traits ?? DeclaredTraits<T>.None;
    Observations = observations ?? ItemObservations<T>.Empty;
    Builtins = builtins ?? BuiltinCheckSet.Defaults;
    Label = label ?? throw new ArgumentNullException(nameof(label));
    Binding = binding;
    EnvironmentBinding = environmentBinding;
    Checks = checks ?? ItemChecks<T>.Empty;
    Constraints = constraints ?? ItemConstraints.Empty;
  }

  /// <summary>
  /// A copy of this anchor, binding unchanged, with the given checks,
  /// constraints, observations and built-ins.
  /// </summary>
  private protected abstract TAnchor With(
    ItemChecks<T> checks,
    ItemConstraints constraints,
    ItemObservations<T> observations,
    BuiltinCheckSet builtins
  );

  /// <summary>
  /// A copy of this anchor, everything else unchanged, with
  /// <paramref name="traits"/>.
  /// </summary>
  private protected abstract TAnchor WithTraits(DeclaredTraits<T> traits);

  /// <summary>Whether the item has a staging item and whether it's transient.</summary>
  internal DeclaredTraits<T> Traits { get; }

  /// <summary>
  /// The capabilities this declaration opted into, in opt-in order; empty
  /// without opt-ins.
  /// </summary>
  public virtual IReadOnlyList<string> Capabilities =>
    Traits.Staging is StagingDeclaration<T>.Explicit
      ? new[] { ItemCapability.Staged }
      : Array.Empty<string>();

  /// <summary>
  /// <c>true</c> when the item is declared <c>.Transient()</c>: Core
  /// clears it after a run that succeeds.
  /// </summary>
  public bool IsTransient => Traits.Transient;

  /// <summary>
  /// Give the item a staging item bound to <paramref name="staging"/>: a step
  /// that writes the item writes its staging item instead, the item's checks
  /// audit what landed there, and Core publishes it to the item only when they
  /// pass. Read it in a flow with <c>catalog.Orders.Staging()</c>. Use it
  /// when the item's binding can't derive a staging binding itself
  /// (<c>.Staged()</c>), or to stage somewhere else.
  /// </summary>
  /// <remarks>
  /// Bind the staging item so a write replaces what it holds; Core publishes it
  /// with the item's own write mode. Declare it before <c>.Bind(…)</c>.
  /// </remarks>
  /// <example>
  /// <code>
  /// .Staged(b =&gt; b.Csv().OnS3("staging-bucket").At("orders.csv"))
  /// .Bind(b =&gt; b.Csv().OnS3("warehouse").At("orders.csv"))
  /// </code>
  /// </example>
  /// <param name="staging">Starts the staging item's binding, as in <c>.Bind(b =&gt; …)</c>.</param>
  public TAnchor Staged(Func<BindingBuilder<T>, IBinding<T>> staging)
  {
    ArgumentNullException.ThrowIfNull(staging);
    RequireUnstaged();
    if (Binding is not null || BindsPerEnvironment)
      throw new InvalidOperationException($"Item '{Label}': declare .Staged(…) before .Bind(…).");
    return WithTraits(Traits with { Staging = new StagingDeclaration<T>.Explicit(staging) });
  }

  /// <summary>
  /// Throws when the declaration is already bound: a second <c>.Bind(…)</c>
  /// would silently replace the first.
  /// </summary>
  internal void RequireUnbound()
  {
    if (Binding is not null || BindsPerEnvironment)
      throw new InvalidOperationException(
        $"Item '{Label}': .Bind(…) is declared twice; declare it once (bind per environment "
          + "with .Bind((env, b) => …) to choose a binding by environment)."
      );
  }

  /// <summary>Throws when the declaration already has a staging item.</summary>
  private protected void RequireUnstaged()
  {
    if (Traits.Staging is not null)
      throw new InvalidOperationException(
        $"Item '{Label}': .Staged(…) is declared twice; declare it once."
      );
  }

  /// <summary>
  /// Resolve <paramref name="declared"/> against <paramref name="context"/>
  /// (configuration overrides) and collect the capability evidence
  /// the opt-ins project from it.
  /// </summary>
  internal virtual (IBinding<T> Resolved, IReadOnlyList<CapabilityEvidence> Evidence) Resolve(
    BindingContext context,
    IBinding<T> declared
  ) => (context.Resolve(Label, declared), []);

  /// <summary>
  /// The capability evidence this declaration's opt-ins find on
  /// <paramref name="staging"/>, the staging item's resolved binding, when it
  /// has the halves they need: so a staging item has the views (such as
  /// <c>.InPlace()</c>) its item has. Empty without opt-ins.
  /// </summary>
  internal virtual IReadOnlyList<CapabilityEvidence> StagingEvidence(IBinding<T> staging) => [];

  /// <summary>Catalog label for this item.</summary>
  public string Label { get; }

  /// <summary>
  /// The binding description this item declared with <c>Bind</c>, or
  /// <c>null</c> when it declared none (an implicit in-memory binding) or
  /// binds per environment (<see cref="BindsPerEnvironment"/>).
  /// </summary>
  public IBinding<T>? Binding { get; }

  /// <summary>
  /// The checks declared on this item, in declaration order.
  /// They don't vary by environment.
  /// </summary>
  public ItemChecks<T> Checks { get; }

  /// <summary>
  /// Check the item's value: on a single-value item, <paramref name="condition"/>
  /// receives the value. Row items check each row with <c>.CheckEach</c>.
  /// </summary>
  /// <param name="condition">True when the value is right.</param>
  /// <param name="label">
  /// What should be true, as a sentence: <c>"r2 score should be at most 1"</c>.
  /// </param>
  /// <param name="at">
  /// The timings the check runs at; <see cref="CheckAt.Auto"/> lets the engine
  /// derive them from the item's role and binding.
  /// </param>
  /// <param name="severity">What a failure does; <see cref="CheckSeverity.Error"/> by default.</param>
  /// <param name="id">
  /// Pins the check's id; by default it's the kebab-case <paramref name="label"/>.
  /// </param>
  /// <param name="ttl">
  /// How long a cached pass stays good when the data is unchanged; by default,
  /// for as long as the data is unchanged.
  /// </param>
  /// <param name="conditionSource">Filled in by the compiler.</param>
  public TAnchor Check(
    Func<T, bool> condition,
    string label,
    CheckAt at = CheckAt.Auto,
    CheckSeverity severity = CheckSeverity.Error,
    string? id = null,
    TimeSpan? ttl = null,
    [CallerArgumentExpression(nameof(condition))] string conditionSource = ""
  ) =>
    WithCheck(new ValueCheck<T>(condition, label, id, severity, conditionSource, at).WithTtl(ttl));

  /// <summary>
  /// Declare several checks that run at the same timings, so each is written
  /// once. Every check <paramref name="group"/> declares runs at
  /// <paramref name="at"/>; one that declares its own <c>at:</c> runs at the
  /// timings both sets share, and declaring one that shares none throws
  /// (an explicit set never widens).
  /// </summary>
  /// <example>
  /// <code>
  /// .CheckGroup(at: CheckAt.PreFlightFull | CheckAt.BeforeRead | CheckAt.OnDemand, group: g =&gt; g
  ///   .Check(condition: r =&gt; r.DuplicateValues(c =&gt; c.Id).MustBe(0), label: "ids should be unique")
  ///   .Check(condition: r =&gt; r.RowCount().MustBeGreaterThan(0), label: "should not be empty"))
  /// </code>
  /// </example>
  /// <param name="at">The timings every check in the group runs at.</param>
  /// <param name="group">
  /// Declares the group's checks on <c>g</c> with the usual check methods.
  /// Only the checks it adds are kept: an observation, constraint, binding,
  /// staging or transient trait declared on it throws.
  /// </param>
  public TAnchor CheckGroup(
    CheckAt at,
    Func<ItemAnchor<T, SingleEnvironment>, ItemAnchor<T, SingleEnvironment>> group
  )
  {
    ArgumentNullException.ThrowIfNull(group);
    // The group anchor's environment is irrelevant: checks never vary by
    // environment, and only the checks it declares are kept.
    var declared =
      group(new ItemAnchor<T, SingleEnvironment>(Label, builtins: BuiltinCheckSet.Empty))
      ?? throw new InvalidOperationException(
        $"Item '{Label}': the CheckGroup delegate returned null; return the group anchor."
      );
    var dropped = new List<string>();
    if (declared.Observations.Count > 0)
      dropped.Add($"Observe(label: \"{declared.Observations[0].Label}\")");
    if (declared.Builtins.OptedOut.Contains(BuiltinCheckKind.Exists))
      dropped.Add("WithoutCheckExists()");
    if (declared.Constraints.ReadOnly)
      dropped.Add("ReadOnly()");
    if (declared.Constraints.WriteOnly)
      dropped.Add("WriteOnly()");
    if (declared.Constraints.MaxWriters is { } writers)
      dropped.Add($"MaxWriters({writers})");
    if (declared.Constraints.MaxReaders is { } readers)
      dropped.Add($"MaxReaders({readers})");
    if (declared.Binding is not null || declared.BindsPerEnvironment)
      dropped.Add("Bind(…)");
    if (declared.Traits.Staging is not null)
      dropped.Add("Staged(…)");
    if (dropped.Count > 0)
      throw new InvalidOperationException(
        $"Item '{Label}': CheckGroup keeps only checks, but its group declares "
          + $"{string.Join(", ", dropped)}. "
          + "Declare these on the item, outside the group."
      );
    var anchor = (TAnchor)this;
    foreach (var builtin in declared.Builtins)
      anchor = anchor.WithBuiltin(builtin.InGroup(at));
    foreach (var check in declared.Checks)
      anchor = anchor.WithCheck(check.InGroup(at));
    return anchor;
  }

  /// <summary>A copy of this anchor with <paramref name="check"/> added.</summary>
  internal TAnchor WithCheck(ItemCheck<T> check) =>
    With(Checks.Add(check), Constraints, Observations, Builtins);

  /// <summary>
  /// The built-in checks this item runs, in chain order: "should exist", which
  /// is on by default (<see cref="BuiltinCheckSet.Defaults"/>) unless the item
  /// opts out with <see cref="WithoutCheckExists"/>, and the ones it declared.
  /// Each runs at its resolved timings
  /// (<see cref="BuiltinChecks.Resolve(BuiltinCheckKind, CheckAt, ItemRole)"/>). They don't vary by environment.
  /// </summary>
  public BuiltinCheckSet Builtins { get; }

  /// <summary>
  /// Check that the stored data is there to read:
  /// <see cref="BuiltinChecks.ShouldExist"/>. Every item runs this check
  /// without declaring it, at <see cref="CheckAt.Auto"/>: on the pre-flight
  /// sample of an item the run reads without writing it. Declare it only to
  /// give it other timings, such as <c>CheckAt.Auto | CheckAt.OnDemand</c>.
  /// </summary>
  /// <param name="at">
  /// The timings it runs at, within pre-flight and on demand;
  /// <see cref="CheckAt.Auto"/> derives them (<see cref="BuiltinChecks.Resolve(BuiltinCheckKind, CheckAt, ItemRole)"/>).
  /// </param>
  /// <exception cref="ArgumentException">
  /// The item already declares it, or opts out of it with <see cref="WithoutCheckExists"/>.
  /// </exception>
  public TAnchor CheckExists(CheckAt at = CheckAt.Auto) =>
    WithBuiltin(new BuiltinCheck(BuiltinCheckKind.Exists, at));

  /// <summary>
  /// Don't run <see cref="BuiltinChecks.ShouldExist"/>, which every item runs
  /// by default. For an input that is legitimately absent at pre-flight, such
  /// as one another system writes after the run has started, or whose probe
  /// shouldn't run before every run. A missing input then fails the step that
  /// reads it, at run time.
  /// </summary>
  /// <exception cref="ArgumentException">The item declares <see cref="CheckExists"/>.</exception>
  public TAnchor WithoutCheckExists() =>
    With(Checks, Constraints, Observations, Builtins.Without(BuiltinCheckKind.Exists));

  /// <summary>
  /// Check that the stored data has the fields and format the item's schema
  /// declares, on a sample of its rows:
  /// <see cref="BuiltinChecks.ShouldConformToSchema"/>. Without
  /// <paramref name="at"/>, it runs on the pre-flight sample of an item the
  /// run reads.
  /// </summary>
  /// <param name="at">
  /// The timings it runs at, within pre-flight and on demand;
  /// <see cref="CheckAt.Auto"/> derives them (<see cref="BuiltinChecks.Resolve(BuiltinCheckKind, CheckAt, ItemRole)"/>).
  /// </param>
  public TAnchor CheckConformsToSchema(CheckAt at = CheckAt.Auto) =>
    WithBuiltin(new BuiltinCheck(BuiltinCheckKind.ConformsToSchema, at));

  /// <summary>
  /// Check that every stored row reads into the item's type:
  /// <see cref="BuiltinChecks.EveryRowShouldDeserialize"/>. It reads every row,
  /// so it runs at <see cref="CheckAt.PreFlightFull"/> (<c>--validation-depth deep</c>) or
  /// on demand, never on the sample.
  /// </summary>
  /// <param name="at">
  /// The timings it runs at: <see cref="CheckAt.PreFlightFull"/> and
  /// <see cref="CheckAt.OnDemand"/> are possible; <see cref="CheckAt.Auto"/>
  /// derives them (<see cref="BuiltinChecks.Resolve(BuiltinCheckKind, CheckAt, ItemRole)"/>).
  /// </param>
  public TAnchor CheckEveryRowDeserializes(CheckAt at = CheckAt.Auto) =>
    WithBuiltin(new BuiltinCheck(BuiltinCheckKind.EveryRowDeserializes, at));

  /// <summary>
  /// Check that the item's storage can be written to:
  /// <see cref="BuiltinChecks.WriteTargetShouldBeReachable"/>. The probe has
  /// side effects (a sentinel file, an S3 PUT and DELETE), so it runs only on
  /// items that declare it. Without <paramref name="at"/>, it runs on the
  /// pre-flight sample tier (<c>--validation-depth shallow</c> and deeper).
  /// </summary>
  /// <param name="at">
  /// The timings it runs at, within pre-flight and on demand;
  /// <see cref="CheckAt.Auto"/> derives them (<see cref="BuiltinChecks.Resolve(BuiltinCheckKind, CheckAt, ItemRole)"/>).
  /// </param>
  public TAnchor CheckWriteTarget(CheckAt at = CheckAt.Auto) =>
    WithBuiltin(new BuiltinCheck(BuiltinCheckKind.WriteTargetReachable, at));

  /// <summary>
  /// A copy of this anchor with the built-in <paramref name="check"/> declared,
  /// replacing a default of its kind.
  /// </summary>
  internal TAnchor WithBuiltin(BuiltinCheck check) =>
    With(Checks, Constraints, Observations, Builtins.Add(check));

  /// <summary>
  /// The observations declared on this item, in declaration order.
  /// They don't vary by environment.
  /// </summary>
  public ItemObservations<T> Observations { get; }

  /// <summary>
  /// Observe a value about the item every time it runs: plain LINQ over the
  /// rows (or over the value, for a single-value item), recorded and
  /// reported, never passing, failing or blocking anything.
  /// </summary>
  /// <example>
  /// <code>
  /// .Observe(metric: rows =&gt; rows.Average(c =&gt; c.CompanyRating), label: "mean rating")
  /// </code>
  /// </example>
  /// <param name="metric">Computes the value from the loaded snapshot.</param>
  /// <param name="label">What the value is: <c>"mean rating"</c>. Unique per item.</param>
  /// <param name="at">
  /// The timings it runs at; <see cref="CheckAt.Auto"/> runs it where the
  /// value describes stored data (<see cref="ObservationTimings.Resolve"/>).
  /// </param>
  /// <param name="metricSource">Filled in by the compiler.</param>
  /// <typeparam name="TValue">The observed value's type.</typeparam>
  public TAnchor Observe<TValue>(
    Func<T, TValue> metric,
    string label,
    CheckAt at = CheckAt.Auto,
    [CallerArgumentExpression(nameof(metric))] string metricSource = ""
  )
  {
    ArgumentNullException.ThrowIfNull(metric);
    var observation = new ItemObservation<T>(value => metric(value), label, at, metricSource);
    return With(Checks, Constraints, Observations.Add(observation), Builtins);
  }

  /// <summary>
  /// How the declaration constrains what flows do with the item:
  /// <see cref="ReadOnly"/>, <see cref="WriteOnly"/>,
  /// <see cref="MaxWriters"/> and <see cref="MaxReaders"/>. They don't vary
  /// by environment.
  /// </summary>
  public ItemConstraints Constraints { get; }

  /// <summary>
  /// No step may write the item: a raw input, reference data, a table another
  /// system owns. Passing it as a step's output is a build error (FT1102), or
  /// fails hermetic pre-flight (FT3010) where the analyzer can't see the
  /// declaration, and the item refuses <c>Save</c>.
  /// </summary>
  /// <exception cref="InvalidOperationException">The item is already <see cref="WriteOnly"/>.</exception>
  public TAnchor ReadOnly() =>
    With(Checks, Constraints.WithReadOnly(Label), Observations, Builtins);

  /// <summary>
  /// No step may read the item: an export or a feed that flows only write.
  /// Passing it as a step's input is a build error (FT1415), or fails
  /// hermetic pre-flight (FT3010) where the analyzer can't see the
  /// declaration, and the item refuses <c>Load</c>.
  /// </summary>
  /// <exception cref="InvalidOperationException">The item is already <see cref="ReadOnly"/>.</exception>
  public TAnchor WriteOnly() =>
    With(Checks, Constraints.WithWriteOnly(Label), Observations, Builtins);

  /// <summary>
  /// At most <paramref name="writers"/> steps write the item's store at once:
  /// the scheduler serializes the rest. A ceiling on the binding's own limit,
  /// so it can only lower it; declared twice, the lower one holds.
  /// </summary>
  /// <param name="writers">The most concurrent writers; at least 1.</param>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="writers"/> is below 1.</exception>
  public TAnchor MaxWriters(int writers) =>
    With(Checks, Constraints.WithMaxWriters(writers), Observations, Builtins);

  /// <summary>
  /// At most <paramref name="readers"/> steps read the item's store at once.
  /// A ceiling, like <see cref="MaxWriters"/>.
  /// </summary>
  /// <param name="readers">The most concurrent readers; at least 1.</param>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="readers"/> is below 1.</exception>
  public TAnchor MaxReaders(int readers) =>
    With(Checks, Constraints.WithMaxReaders(readers), Observations, Builtins);

  /// <summary>
  /// The per-environment binding declared with
  /// <c>Bind((env, b) =&gt; …)</c>, if any.
  /// </summary>
  internal Func<TEnv, BindingBuilder<T>, IBinding<T>>? EnvironmentBinding { get; }

  /// <summary>
  /// <c>true</c> when the item declared its binding per environment with
  /// <c>Bind((env, b) =&gt; env switch { … })</c>.
  /// </summary>
  public bool BindsPerEnvironment => EnvironmentBinding is not null;

  /// <summary>
  /// The binding description this item has in <paramref name="environment"/>:
  /// the matching arm of a per-environment binding, otherwise
  /// <see cref="Binding"/>. Evaluating an arm performs no I/O and resolves no
  /// services, so every environment can be inspected without a host.
  /// </summary>
  /// <exception cref="InvalidOperationException">
  /// The per-environment binding has no arm for <paramref name="environment"/>
  /// or returned <c>null</c>.
  /// </exception>
  public IBinding<T>? BindingFor(TEnv environment)
  {
    ArgumentNullException.ThrowIfNull(environment);
    if (EnvironmentBinding is null)
      return Binding;
    IBinding<T>? binding;
    try
    {
      binding = EnvironmentBinding(environment, BindingBuilder<T>.Instance);
    }
    catch (System.Runtime.CompilerServices.SwitchExpressionException ex)
    {
      throw new InvalidOperationException(
        $"Item '{Label}': the Bind switch has no arm for environment "
          + $"'{environment.GetType().Name}'.",
        ex
      );
    }
    return binding
      ?? throw new InvalidOperationException(
        $"Item '{Label}': the Bind delegate returned null for environment "
          + $"'{environment.GetType().Name}'; return a binding description."
      );
  }

  /// <summary>
  /// Every environment's binding description, in the order the environment
  /// type declares its cases: one arm per case of a per-environment binding,
  /// or the one binding every environment shares. Evaluating them performs no
  /// I/O and resolves no services. An arm that can't be evaluated (a case
  /// with no arm, or without a public parameterless constructor) is left out:
  /// the build reports those (FT0001, FT1412), and the selected environment's
  /// binding fails when the item binds. An anchor with no <c>.Bind</c> has none.
  /// </summary>
  internal IReadOnlyList<BindingArm> Arms()
  {
    if (EnvironmentBinding is null)
      return Binding is null ? [] : [BindingArm.Of(null, Binding)];
    var arms = new List<BindingArm>();
    foreach (var @case in EnvironmentCases.Of(typeof(TEnv)))
    {
      if (@case.GetConstructor(Type.EmptyTypes) is null)
        continue;
      IBinding<T>? binding;
      try
      {
        binding = EnvironmentBinding(
          (TEnv)Activator.CreateInstance(@case)!,
          BindingBuilder<T>.Instance
        );
      }
      catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
      {
        continue;
      }
      if (binding is not null)
        arms.Add(BindingArm.Of(@case.Name, binding));
    }
    return arms;
  }
}

/// <summary>
/// Typed item declaration returned by <see cref="Item.Of{T}(string)"/>: the
/// item's label, its container type <typeparamref name="T"/>, its environment
/// type <typeparamref name="TEnv"/>, and its binding. A catalog turns the
/// finished anchor into an <see cref="IItem{T}"/> with
/// <see cref="CatalogAbstract.Declare{T, TEnv}"/>.
/// </summary>
/// <remarks>
/// <para>
/// This anchor has opted into no capability, so its <see cref="Bind"/> takes
/// any binding description. An opt-in (<c>.Streamable()</c>, <c>.Staged()</c>,
/// …) gives an <see cref="ItemAnchor{T, TEnv, TFormat, TMedium}"/>, whose
/// <c>Bind</c> accepts only bindings with the capabilities; declare opt-ins
/// before <c>Bind</c>.
/// </para>
/// <para>
/// An anchor with no <see cref="ItemAnchorBase{T, TEnv, TAnchor}.Binding"/> is
/// bound in memory when declared.
/// </para>
/// </remarks>
/// <typeparam name="T">The item's container type.</typeparam>
/// <typeparam name="TEnv">
/// The catalog's environment type; <see cref="SingleEnvironment"/> for
/// single-environment catalogs.
/// </typeparam>
public sealed class ItemAnchor<T, TEnv> : ItemAnchorBase<T, TEnv, ItemAnchor<T, TEnv>>
  where T : notnull
{
  internal ItemAnchor(
    string label,
    IBinding<T>? binding = null,
    Func<TEnv, BindingBuilder<T>, IBinding<T>>? environmentBinding = null,
    ItemChecks<T>? checks = null,
    ItemConstraints? constraints = null,
    ItemObservations<T>? observations = null,
    BuiltinCheckSet? builtins = null,
    DeclaredTraits<T>? traits = null
  )
    : base(label, binding, environmentBinding, checks, constraints, observations, builtins, traits)
  { }

  private protected override ItemAnchor<T, TEnv> With(
    ItemChecks<T> checks,
    ItemConstraints constraints,
    ItemObservations<T> observations,
    BuiltinCheckSet builtins
  ) => new(Label, Binding, EnvironmentBinding, checks, constraints, observations, builtins, Traits);

  private protected override ItemAnchor<T, TEnv> WithTraits(DeclaredTraits<T> traits) =>
    new(Label, Binding, EnvironmentBinding, Checks, Constraints, Observations, Builtins, traits);

  /// <summary>
  /// Bind the item in every environment. The builder's members return
  /// binding descriptions (<c>b.Memory()</c>, <c>b.Json().OnLocal(…).At(…)</c>);
  /// nothing here performs I/O or resolves services.
  /// </summary>
  public ItemAnchor<T, TEnv> Bind(Func<BindingBuilder<T>, IBinding<T>> bind)
  {
    if (bind is null)
      throw new ArgumentNullException(nameof(bind));
    RequireUnbound();
    var binding =
      bind(BindingBuilder<T>.Instance)
      ?? throw new InvalidOperationException(
        $"Item '{Label}': the Bind delegate returned null; return a binding description."
      );
    // Carry every piece of anchor state forward, or a check or constraint
    // declared before .Bind would be dropped.
    return new ItemAnchor<T, TEnv>(
      Label,
      binding,
      checks: Checks,
      constraints: Constraints,
      observations: Observations,
      builtins: Builtins,
      traits: Traits
    );
  }

  /// <summary>
  /// This anchor as one that requires nothing of either half, so an opt-in
  /// can add the first requirement.
  /// </summary>
  internal ItemAnchor<T, TEnv, object, object> Requiring(string optIn)
  {
    if (Binding is not null || BindsPerEnvironment)
      throw new InvalidOperationException(
        $"Item '{Label}': declare .{optIn}() before .Bind(…), so every binding is checked "
          + "for the capability."
      );
    return new ItemAnchor<T, TEnv, object, object>(
      Label,
      bind: null,
      environmentBind: null,
      Checks,
      Constraints,
      Observations,
      Builtins,
      [],
      Traits
    );
  }
}

/// <summary>
/// Catalog-item entry point. <c>Item.Of&lt;T&gt;(label)</c> is the
/// single canonical entry — the type parameter expresses the
/// container shape (<c>IEnumerable&lt;TRow&gt;</c> for collections,
/// bare <c>T</c> for single values) which bindings dispatch on.
/// </summary>
/// <example>
/// <code>
/// public IItem&lt;IEnumerable&lt;CompanySchema&gt;&gt; Companies =&gt;
///   Declare(Item.Of&lt;IEnumerable&lt;CompanySchema&gt;&gt;("Companies")
///     .Bind(b =&gt; b.Csv().OnLocal(LocalRoot.Data).At("_01_Raw/Datasets/companies.csv")));
///
/// // An intermediate with no Bind lives in memory.
/// public IItem&lt;IEnumerable&lt;CompanySchema&gt;&gt; XTrain =&gt;
///   Declare(Item.Of&lt;IEnumerable&lt;CompanySchema&gt;&gt;("XTrain"));
/// </code>
/// </example>
public static partial class Item
{
  /// <summary>
  /// Begin a catalog-item declaration with a label, in a single-environment
  /// catalog. The type parameter <typeparamref name="T"/> declares the
  /// container type; bindings dispatch on its shape.
  /// </summary>
  public static ItemAnchor<T, SingleEnvironment> Of<T>(string label)
    where T : notnull => new(label);
}
