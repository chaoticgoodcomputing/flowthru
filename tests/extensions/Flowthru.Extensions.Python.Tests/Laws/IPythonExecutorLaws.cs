using Flowthru.Prelude;
using Flowthru.Step.Python;
using Flowthru.Tests.Kits;
using Flowthru.Validation.PreFlight;
using Flowthru.Validation.Runtime;

namespace Flowthru.Extensions.Python.Tests.Laws;

/// <summary>
/// Laws every <see cref="IPythonExecutor"/> must satisfy: it calls the
/// function it's asked to and returns its result, reads a step's
/// <c>@step</c> declaration, runs a service inspector to a verdict, runs
/// nothing until an effect runs, and reports a missing module or function as
/// a failed effect rather than an exception.
/// </summary>
/// <remarks>
/// The kit writes probe modules into a fresh directory and hands it to
/// <see cref="CreateExecutor"/>; the subclass puts it on the interpreter's
/// module search path. These laws need a real interpreter; the subclass gates
/// on one. Executors that are <see cref="IDisposable"/> are disposed after
/// each law.
/// </remarks>
[LawsFor(typeof(IPythonExecutor))]
public abstract class IPythonExecutorLaws
{
  /// <summary>Build an executor that can import modules under <paramref name="moduleRoot"/>.</summary>
  protected abstract IPythonExecutor CreateExecutor(string moduleRoot);

  private string _moduleRoot = null!;
  private readonly List<IPythonExecutor> _executors = [];

  [SetUp]
  public void WriteProbeModules()
  {
    _moduleRoot = Path.Combine(Path.GetTempPath(), $"flowthru-python-laws-{Guid.NewGuid():N}");
    var package = Path.Combine(_moduleRoot, "laws_probe");
    Directory.CreateDirectory(package);
    File.WriteAllText(Path.Combine(package, "__init__.py"), "");
    File.WriteAllText(
      Path.Combine(package, "steps.py"),
      """
      from flowthru import step

      @step(inputs=["int"], outputs=["int"])
      def double(n: int) -> int:
          return n * 2

      @step(inputs=["str"], outputs=["str"])
      def touch(path: str) -> str:
          open(path, "w").close()
          return path
      """
    );
    File.WriteAllText(Path.Combine(package, "healthy.py"), "class Healthy:\n    pass\n");
    File.WriteAllText(
      Path.Combine(package, "healthy_inspector.py"),
      """
      from flowthru import ValidationResult

      def inspect(svc):
          return ValidationResult.success()
      """
    );
    File.WriteAllText(Path.Combine(package, "broken.py"), "class Broken:\n    pass\n");
    File.WriteAllText(
      Path.Combine(package, "broken_inspector.py"),
      """
      from flowthru import ValidationResult, ValidationErrorType

      def inspect(svc):
          return ValidationResult.failure(
              source="Broken",
              error_type=ValidationErrorType.Misconfigured,
              message="laws probe: unhealthy",
          )
      """
    );
  }

  [TearDown]
  public void DisposeExecutors()
  {
    foreach (var executor in _executors)
      (executor as IDisposable)?.Dispose();
    _executors.Clear();
    if (Directory.Exists(_moduleRoot))
      Directory.Delete(_moduleRoot, recursive: true);
  }

  private IPythonExecutor Executor()
  {
    var executor = CreateExecutor(_moduleRoot);
    _executors.Add(executor);
    return executor;
  }

  private static async Task<T> Ok<T>(FlowIO<T> io)
  {
    var result = await io.Run();
    Assert.That(
      result,
      Is.InstanceOf<EffResult<T>.Success>(),
      () => $"Expected success, got {result}."
    );
    return ((EffResult<T>.Success)result).Value;
  }

  private static async Task<RuntimeError> Failed<T>(Func<FlowIO<T>> call)
  {
    FlowIO<T> io = null!;
    Assert.That(() => io = call(), Throws.Nothing, "Building the call must not throw.");
    var result = await io.Run();
    Assert.That(
      result,
      Is.InstanceOf<EffResult<T>.Failure>(),
      () => $"Expected a failure, got {result}."
    );
    return ((EffResult<T>.Failure)result).Error;
  }

  /// <summary>The executor runs at least one call at a time.</summary>
  [Test]
  public void MaxConcurrencyIsPositiveLaw() =>
    Assert.That(Executor().MaxConcurrency, Is.GreaterThanOrEqualTo(1));

  /// <summary>The interpreter version (part of cache identity) reads the same twice.</summary>
  [Test]
  public void InterpreterVersionIsStableLaw()
  {
    var executor = Executor();

    Assert.That(executor.GetInterpreterVersion(), Is.EqualTo(executor.GetInterpreterVersion()));
  }

  /// <summary>Invoking a step runs it on the input and returns its result.</summary>
  [Test]
  public async Task InvokeReturnsTheResultLaw() =>
    Assert.That(
      await Ok(Executor().Invoke<int, int>("laws_probe.steps", "double", 21)),
      Is.EqualTo(42)
    );

  /// <summary>Nothing runs until the returned effect runs.</summary>
  [Test]
  public async Task NothingRunsUntilTheEffectRunsLaw()
  {
    var marker = Path.Combine(_moduleRoot, "touched");
    var executor = Executor();

    var io = executor.Invoke<string, string>("laws_probe.steps", "touch", marker);
    await Task.Delay(100);
    Assert.That(File.Exists(marker), Is.False, "The call ran before its effect did.");

    await Ok(io);
    Assert.That(File.Exists(marker), Is.True);
  }

  /// <summary>Validating a step reads the schema names its <c>@step</c> declares.</summary>
  [Test]
  public async Task ValidateStepReadsTheDeclarationLaw()
  {
    var metadata = await Ok(Executor().ValidateStep("laws_probe.steps", "double"));

    Assert.That(metadata.Inputs, Is.EqualTo(new[] { "int" }));
    Assert.That(metadata.Outputs, Is.EqualTo(new[] { "int" }));
  }

  /// <summary>A module that doesn't exist fails the effect, for invoke and validate alike.</summary>
  [Test]
  public async Task MissingModuleFailsAsAValueLaw()
  {
    var executor = Executor();

    var invoke = await Failed(() => executor.Invoke<int, int>("laws_probe.absent", "double", 1));
    var validate = await Failed(() => executor.ValidateStep("laws_probe.absent", "double"));

    Assert.That(invoke.Message, Is.Not.Null.And.Not.Empty);
    Assert.That(validate.Message, Is.Not.Null.And.Not.Empty);
  }

  /// <summary>A function the module doesn't define fails the effect.</summary>
  [Test]
  public async Task MissingFunctionFailsAsAValueLaw()
  {
    var error = await Failed(() => Executor().ValidateStep("laws_probe.steps", "absent"));

    Assert.That(error.Message, Is.Not.Null.And.Not.Empty);
  }

  /// <summary>
  /// An inspector's verdict comes back as the effect's value: pass for a
  /// healthy service, errors for a broken one.
  /// </summary>
  [Test]
  public async Task InspectorVerdictIsTheValueLaw()
  {
    var executor = Executor();

    var healthy = await Ok(
      executor.InvokeInspector(
        new("laws_probe.healthy.Healthy", "laws_probe.healthy_inspector", "inspect")
      )
    );
    var broken = await Ok(
      executor.InvokeInspector(
        new("laws_probe.broken.Broken", "laws_probe.broken_inspector", "inspect")
      )
    );

    Assert.That(healthy.IsValid, Is.True);
    Assert.That(broken.IsValid, Is.False);
    Assert.That(
      ((Validated<PreFlightError, FlowUnit>.Invalid)broken).Errors,
      Has.All.Matches<PreFlightError>(e => !string.IsNullOrWhiteSpace(e.Message))
    );
  }
}
