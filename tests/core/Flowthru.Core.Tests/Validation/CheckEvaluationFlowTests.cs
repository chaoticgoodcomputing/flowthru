using Flowthru.Core.Tests.Diagnostics;
using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;
using Flowthru.Data.Storage;
using Flowthru.Flow;
using Flowthru.Hosting;
using Flowthru.Prelude;
using Flowthru.Validation.PreFlight;
using Flowthru.Validation.Runtime;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Flowthru.Core.Tests.Validation;

/// <summary>
/// An input item's checks (here pinned to the full pre-flight tier)
/// run at deep pre-flight, a written item's checks run before it is saved. An
/// <see cref="CheckSeverity.Error"/> failure stops the run or the step;
/// <see cref="CheckSeverity.Warn"/> is logged; <see cref="CheckSeverity.Info"/>
/// is neither.
/// </summary>
[TestFixture]
[Category("Validation")]
public class CheckEvaluationFlowTests
{
  public sealed record Company(string Id, decimal Rating);

  private static readonly Company[] BadRatings = [new("C1", 0.5m), new("C2", -1m)];

  /// <summary>
  /// A catalog whose input already holds <see cref="BadRatings"/> (as a raw
  /// file would) and whose output is checked the same way.
  /// </summary>
  public sealed class CompaniesCatalog(CheckSeverity severity) : CatalogAbstract
  {
    public IItem<IEnumerable<Company>> Raw =>
      Declare(
        Item.Of<IEnumerable<Company>>("Raw")
          .CheckEach(
            condition: c => c.Rating >= 0m,
            label: "raw rating should not be negative",
            // Pinned to the full pre-flight tier, so the copy step's own
            // output check is what these tests see at run time.
            at: CheckAt.PreFlightFull,
            severity: severity
          )
          .Bind(_ => new PreloadedBinding<IEnumerable<Company>>(BadRatings))
      );

    public IItem<IEnumerable<Company>> Copied =>
      Declare(
        Item.Of<IEnumerable<Company>>("Copied")
          .CheckEach(
            condition: c => c.Rating >= 0m,
            label: "copied rating should not be negative",
            severity: severity
          )
      );
  }

  private static (ServiceProvider Provider, CapturingLoggerProvider Capture) Host(
    CheckSeverity severity,
    out Func<CompaniesCatalog> catalog
  )
  {
    var capture = new CapturingLoggerProvider();
    var services = new ServiceCollection();
    services.AddLogging(b => b.AddProvider(capture).SetMinimumLevel(LogLevel.Trace));
    services.AddFlowthru(b =>
    {
      b.RegisterCatalog(_ => new CompaniesCatalog(severity));
      b.RegisterFlow<CompaniesCatalog>(
        "main",
        c =>
          FlowBuilder.CreateFlow(
            "main",
            p =>
              p.AddStep<IEnumerable<Company>, IEnumerable<Company>>(
                "copy",
                rows => rows,
                c.Raw,
                c.Copied
              )
          )
      );
    });
    var sp = services.BuildServiceProvider();
    catalog = () => sp.GetRequiredService<CompaniesCatalog>();
    return (sp, capture);
  }

  private static readonly ExecutionOptions Deep = new() { ValidationDepth = ValidationDepth.Deep };

  // ── Inputs: deep pre-flight ─────────────────────────────────────────────

  [Test]
  public async Task InputErrorCheck_FailsDeepPreFlight_AndNoStepRuns()
  {
    var (sp, _) = Host(CheckSeverity.Error, out var catalog);
    await using var _sp = sp;

    var result = await sp.GetRequiredService<IFlowthruService>().RunAsync("main", Deep);

    Assert.That(result.IsSuccess, Is.False);
    var failed = result.StepResults.OfType<StepResult.Failed>().Single();
    var cause = ((RuntimeError.PreFlightFailed)failed.Error).Cause;
    var checkFailed = (PreFlightError.CheckFailed)cause;
    Assert.That(checkFailed.ItemId, Is.EqualTo("Raw"));
    Assert.That(checkFailed.CheckId, Is.EqualTo("raw-rating-should-not-be-negative"));
    Assert.That(
      checkFailed.Message,
      Is.EqualTo("Raw: raw rating should not be negative (1 of 2 rows fail)")
    );
    Assert.That(await catalog().Copied.Exists().Run(), Is.EqualTo(Success(false)));
  }

  [Test]
  public async Task InputChecks_DoNotRunAtShallowPreFlight()
  {
    // A PreFlightFull check runs at deep pre-flight only; the copy step then
    // fails on its own output check, proving the input check didn't stop it.
    var (sp, _) = Host(CheckSeverity.Error, out _);
    await using var _sp = sp;

    var result = await sp.GetRequiredService<IFlowthruService>()
      .RunAsync("main", new ExecutionOptions { ValidationDepth = ValidationDepth.Shallow });

    var failed = result.StepResults.OfType<StepResult.Failed>().Single();
    Assert.That(failed.StepLabel, Is.EqualTo("copy"));
  }

  // ── Outputs: before write ───────────────────────────────────────────────

  [Test]
  public async Task OutputErrorCheck_FailsTheStep_AndWritesNothing()
  {
    var (sp, _) = Host(CheckSeverity.Error, out var catalog);
    await using var _sp = sp;

    var result = await sp.GetRequiredService<IFlowthruService>()
      .RunAsync("main", new ExecutionOptions { ValidationDepth = ValidationDepth.None });

    var failed = result.StepResults.OfType<StepResult.Failed>().Single();
    Assert.That(failed.StepLabel, Is.EqualTo("copy"));
    var checkFailed = (RuntimeError.CheckFailed)((RuntimeError.StepFailed)failed.Error).Cause;
    Assert.That(checkFailed.ItemLabel, Is.EqualTo("Copied"));
    Assert.That(checkFailed.CheckLabel, Is.EqualTo("copied rating should not be negative"));
    Assert.That(await catalog().Copied.Exists().Run(), Is.EqualTo(Success(false)));
  }

  // ── Warn and Info ───────────────────────────────────────────────────────

  [Test]
  public async Task WarnChecks_AreLogged_AndTheRunContinues()
  {
    var (sp, capture) = Host(CheckSeverity.Warn, out var catalog);
    await using var _sp = sp;

    var result = await sp.GetRequiredService<IFlowthruService>().RunAsync("main", Deep);

    Assert.That(result.IsSuccess, Is.True);
    var warnings = capture.Entries.Where(e => e.Level == LogLevel.Warning).Select(e => e.Message);
    Assert.That(
      warnings,
      Has.Some.Contains("Raw: raw rating should not be negative (1 of 2 rows fail)")
    );
    Assert.That(
      warnings,
      Has.Some.Contains("Copied: copied rating should not be negative (1 of 2 rows fail)")
    );
    Assert.That(await catalog().Copied.Exists().Run(), Is.EqualTo(Success(true)));
  }

  [Test]
  public async Task InfoChecks_AreNotSurfaced_AndTheRunContinues()
  {
    var (sp, capture) = Host(CheckSeverity.Info, out var catalog);
    await using var _sp = sp;

    var result = await sp.GetRequiredService<IFlowthruService>().RunAsync("main", Deep);

    Assert.That(result.IsSuccess, Is.True);
    Assert.That(
      capture.Entries.Select(e => e.Message),
      Has.None.Contains("rating should not be negative")
    );
    Assert.That(await catalog().Copied.Exists().Run(), Is.EqualTo(Success(true)));
  }

  private static EffResult<bool> Success(bool value) => new EffResult<bool>.Success(value);

  /// <summary>An in-memory binding that already holds a value, like a raw file.</summary>
  private sealed record PreloadedBinding<T>(T Value) : IBinding<T>
    where T : notnull
  {
    public IReadOnlyList<global::Flowthru.Data.Quality.ResourceCheck> ResourceChecks => [];
    public IReadOnlyList<global::Flowthru.Validation.Runtime.ServiceDependency> ServiceDependencies =>
      [];
    public global::Flowthru.Data.Quality.StructuralChecks<T> StructuralChecks =>
      global::Flowthru.Data.Quality.StructuralChecks<T>.Standard;
    public global::Flowthru.Data.Catalog.BindingTraits Traits =>
      global::Flowthru.Data.Catalog.BindingTraits.Default;

    public string Format => "preloaded";

    public IReadOnlyDictionary<string, string> Values { get; } = new Dictionary<string, string>();

    public IReadOnlyList<string> AcceptedKeys => [];

    public IBinding<T> WithValues(IReadOnlyDictionary<string, string> values) => this;

    public IStorageAdapter<T> CreateAdapter(BindingContext context)
    {
      var adapter = new MemoryStorageAdapter<T>();
      adapter.Save(Value).Run().GetAwaiter().GetResult();
      return adapter;
    }
  }
}
