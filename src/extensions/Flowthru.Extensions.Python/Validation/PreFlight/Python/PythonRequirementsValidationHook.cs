using Flowthru.Flow;
using Flowthru.Prelude;
using Flowthru.Step;
using Flowthru.Step.Python;
using Flowthru.Step.Python.Internal;
using Microsoft.Extensions.Options;

namespace Flowthru.Validation.PreFlight.Python;

/// <summary>
/// Pre-flight enforcement of the Python requirements algebra.
/// Collects every <see cref="IPythonCapability"/>
/// registered in the DI container plus the active
/// <see cref="IPythonLauncher"/>'s declared requirements, folds them
/// into per-package effective constraints, probes the configured venv
/// for installed packages, runs the launcher's own
/// <see cref="IPythonLauncher.Probe"/>, and emits typed
/// <see cref="PythonPreFlightError"/>s for missing packages or
/// version-constraint failures.
/// </summary>
/// <remarks>
/// <para>
/// One subprocess invocation total: the configured venv's
/// interpreter lists its installed distributions via
/// <c>importlib.metadata</c> (no <c>pip</c> needed). The result is
/// folded against every package-level requirement in one pass; the
/// hook accumulates failures rather than short-circuiting so the user
/// sees every missing or wrong-version dep at once.
/// </para>
/// <para>
/// When the probe cannot run (venv missing / broken interpreter /
/// subprocess failure), the hook reports a single
/// <see cref="PythonPreFlightError.ServiceInspectionFailed"/>
/// describing the gap rather than emitting per-requirement failures
/// — the underlying environment is broken in a way that precedes any
/// requirement check.
/// </para>
/// <para>
/// Symbolic conflict detection ("these declarers' constraints can
/// never coexist") is deferred to the design-time analyzer in slice 3.
/// In this slice an unsatisfiable intersection just surfaces as a
/// <see cref="PythonPreFlightError.VersionConstraintNotSatisfied"/>
/// whose constraint string includes every contributing clause, so
/// the user can spot the conflict from the message.
/// </para>
/// </remarks>
internal sealed class PythonRequirementsValidationHook : IFlowValidationHook
{
  private readonly IInstalledPackageProbe _probe;
  private readonly IEnumerable<IPythonCapability> _capabilities;
  private readonly IPythonLauncher _launcher;
  private readonly Func<string> _resolvePythonExe;

  /// <summary>
  /// Construct the hook with the capability sources it folds plus the
  /// probe that lists installed packages. All three dependencies
  /// resolve from the standard <c>UsePython()</c> DI registrations;
  /// tests substitute a stub probe to avoid spawning a real
  /// subprocess.
  /// </summary>
  public PythonRequirementsValidationHook(
    IInstalledPackageProbe probe,
    IEnumerable<IPythonCapability> capabilities,
    IPythonLauncher launcher,
    IOptions<PythonRuntimeOptions> options
  )
    : this(
      probe,
      capabilities,
      launcher,
      () => PythonEnvironmentResolver.ResolvePythonExe(options.Value)
    ) { }

  // Test seam: resolve the interpreter without touching a real venv.
  internal PythonRequirementsValidationHook(
    IInstalledPackageProbe probe,
    IEnumerable<IPythonCapability> capabilities,
    IPythonLauncher launcher,
    Func<string> resolvePythonExe
  )
  {
    _probe = probe ?? throw new ArgumentNullException(nameof(probe));
    _capabilities = capabilities ?? throw new ArgumentNullException(nameof(capabilities));
    _launcher = launcher ?? throw new ArgumentNullException(nameof(launcher));
    _resolvePythonExe =
      resolvePythonExe ?? throw new ArgumentNullException(nameof(resolvePythonExe));
  }

  /// <inheritdoc/>
  public string HookId => "python.requirements";

  /// <inheritdoc/>
  /// <remarks>Shallow: it runs the Python interpreter.</remarks>
  public ValidationDepth MinimumDepth => ValidationDepth.Shallow;

  /// <inheritdoc/>
  public FlowIO<Validated<PreFlightError, FlowUnit>> Validate(BuiltFlow flow)
  {
    if (flow is null)
      throw new ArgumentNullException(nameof(flow));

    // A flow with no Python step needs no venv, so a host that registers
    // Python support can still run its C#-only flows.
    if (!flow.Steps.Any(IsPythonStep))
      return FlowIO.Pure(Validated<PreFlightError, FlowUnit>.Pure(FlowUnit.Default));

    return FlowIO.LiftAsync<Validated<PreFlightError, FlowUnit>>(
      ct =>
        Task.Run(
          () =>
            Validated
              .ZipAll<PreFlightError, FlowUnit>(new[] { ProbeLauncher(), ValidateRequirements() })
              .Map(_ => FlowUnit.Default),
          ct
        ),
      source: HookId
    );
  }

  private static bool IsPythonStep(IStepNode step)
  {
    var type = step.GetType();
    return type.IsGenericType && type.GetGenericTypeDefinition() == typeof(PythonStep<,>);
  }

  // The launcher's own checks (its binary, GPU count, config file), against
  // the interpreter its Build will receive. When the interpreter can't be
  // resolved ValidateRequirements reports it, so this passes.
  private Validated<PreFlightError, FlowUnit> ProbeLauncher()
  {
    string pyExe;
    try
    {
      pyExe = _resolvePythonExe();
    }
    catch
    {
      return Validated<PreFlightError, FlowUnit>.Pure(FlowUnit.Default);
    }
    return _launcher.Probe(pyExe);
  }

  private Validated<PreFlightError, FlowUnit> ValidateRequirements()
  {
    var allRequirements = _capabilities
      .SelectMany(c => c.Requirements ?? Array.Empty<PythonPackageRequirement>())
      .Concat(_launcher.Requirements ?? Array.Empty<PythonPackageRequirement>())
      .ToList();

    if (allRequirements.Count == 0)
    {
      // No capability declares anything — the algebra has nothing to
      // enforce. Common in tests with bare DirectPythonLauncher and
      // no base capability registered.
      return Validated<PreFlightError, FlowUnit>.Pure(FlowUnit.Default);
    }

    try
    {
      _ = _resolvePythonExe();
    }
    catch (Exception ex)
    {
      return EnvironmentFailure(ex.Message);
    }

    var folded = PythonRequirementsAlgebra.Fold(allRequirements);

    var installed = _probe.TryProbe();
    if (installed is null)
    {
      // Venv unreachable — surface as a single inspection failure
      // rather than fan out per-requirement failures. The user
      // resolves by fixing the venv, not by chasing 13 separate
      // missing-package diagnostics.
      return EnvironmentFailure(
        "Could not probe installed packages via the venv interpreter (`importlib.metadata`). "
          + "Check that the configured venv path is valid and its Python interpreter runs."
      );
    }

    // Match under PEP 503 normalization: the probe reports "typing_extensions"
    // where a requirement says "typing-extensions". A probe that reports one
    // name twice under two spellings keeps the first.
    var byName = new Dictionary<string, string>(StringComparer.Ordinal);
    foreach (var (name, version) in installed)
      byName.TryAdd(PythonPackageNames.Normalize(name), version);

    var failures = new List<PreFlightError>();
    foreach (var req in folded)
    {
      var declarers = req.Declarers.Select(d => d.ToString()).ToList();

      if (!byName.TryGetValue(PythonPackageNames.Normalize(req.Package), out var installedRaw))
      {
        failures.Add(
          new PreFlightError.External(
            new PythonPreFlightError.MissingRequirement(
              Package: req.Package,
              RequiredConstraint: req.Constraint.ToString(),
              Declarers: declarers
            )
          )
        );
        continue;
      }

      // Empty constraint always satisfies — the declarer asked for
      // "any version", and we found a version, so we're done.
      if (req.Constraint.Clauses.Length == 0)
        continue;

      if (!PythonVersion.TryParse(installedRaw, out var installedVersion))
      {
        // pip reported a version our parser can't represent (likely
        // an epoch / local / post / dev tail). Be lenient: don't
        // fail validation just because we can't model the exact
        // installed string — the requirement may well be satisfied
        // by what pip considers a compatible version. Slice 3
        // tightens this by delegating to packaging via subprocess.
        continue;
      }

      if (!req.Constraint.Satisfies(installedVersion))
      {
        failures.Add(
          new PreFlightError.External(
            new PythonPreFlightError.VersionConstraintNotSatisfied(
              Package: req.Package,
              InstalledVersion: installedRaw,
              RequiredConstraint: req.Constraint.ToString(),
              Declarers: declarers
            )
          )
        );
      }
    }

    return failures.Count == 0
      ? Validated<PreFlightError, FlowUnit>.Pure(FlowUnit.Default)
      : Validated<PreFlightError, FlowUnit>.Fail(failures);
  }

  private static Validated<PreFlightError, FlowUnit> EnvironmentFailure(string detail) =>
    Validated<PreFlightError, FlowUnit>.Fail(
      new PreFlightError.External(
        new PythonPreFlightError.ServiceInspectionFailed(ServiceClassPath: "(venv)", Detail: detail)
      )
    );
}
