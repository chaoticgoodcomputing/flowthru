using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;
using Flowthru.Data.Storage;
using Flowthru.Flow;
using Flowthru.Hosting;
using Flowthru.Prelude;
using Flowthru.Validation.PreFlight;
using Flowthru.Validation.Runtime;
using Microsoft.Extensions.DependencyInjection;

namespace Flowthru.Core.Tests.Validation;

/// <summary>
/// Structural inspection reports as built-in checks, and the checks
/// form a prerequisite chain (resource, exists, conforms, deserializes,
/// declared). A failed link marks every later check Skipped, not Failed.
/// </summary>
[TestFixture]
[Category("Validation")]
public class BuiltinCheckFlowTests
{
  public sealed record Company(string Id, decimal Rating);

  private static readonly Company[] Rows = [new("C1", 0.5m), new("C2", 1m)];

  /// <summary>
  /// A catalog whose input is stored with the given inspection outcome and
  /// declares the built-ins <paramref name="builtins"/> adds (all three
  /// read-side ones by default).
  /// </summary>
  public sealed class CompaniesCatalog(
    ValidationResult stored,
    Func<
      ItemAnchor<IEnumerable<Company>, SingleEnvironment>,
      ItemAnchor<IEnumerable<Company>, SingleEnvironment>
    >? builtins = null,
    ValidationResult? copiedTarget = null
  ) : CatalogAbstract
  {
    public IItem<IEnumerable<Company>> Raw =>
      Declare(
        (builtins ?? AllReadSide)(Item.Of<IEnumerable<Company>>("Raw"))
          .CheckEach(condition: c => c.Rating >= 0m, label: "rating should not be negative")
          .Bind(_ => new InspectedBinding<IEnumerable<Company>>(Rows, stored))
      );

    public IItem<IEnumerable<Company>> Copied =>
      copiedTarget is null
        ? Declare(Item.Of<IEnumerable<Company>>("Copied"))
        : Declare(
          Item.Of<IEnumerable<Company>>("Copied")
            .Bind(_ => new InspectedBinding<IEnumerable<Company>>([], copiedTarget))
        );

    private static ItemAnchor<IEnumerable<Company>, SingleEnvironment> AllReadSide(
      ItemAnchor<IEnumerable<Company>, SingleEnvironment> item
    ) => item.CheckConformsToSchema().CheckEveryRowDeserializes();
  }

  private static ServiceProvider Host(
    ValidationResult stored,
    Func<
      ItemAnchor<IEnumerable<Company>, SingleEnvironment>,
      ItemAnchor<IEnumerable<Company>, SingleEnvironment>
    >? builtins = null,
    ValidationResult? copiedTarget = null
  )
  {
    var services = new ServiceCollection();
    services.AddFlowthru(b =>
    {
      b.RegisterCatalog(_ => new CompaniesCatalog(stored, builtins, copiedTarget));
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
    return services.BuildServiceProvider();
  }

  private static readonly ExecutionOptions Deep = new() { ValidationDepth = ValidationDepth.Deep };

  [Test]
  public async Task MissingColumn_FailsSchemaConformance_AndSkipsTheLaterChecks()
  {
    var missingColumn = ValidationResult.Failure(
      "Raw",
      ValidationErrorType.SchemaMismatch,
      "column 'rating' is missing"
    );
    await using var sp = Host(missingColumn);

    var result = await sp.GetRequiredService<IFlowthruService>().RunAsync("main", Deep);

    Assert.That(result.IsSuccess, Is.False);
    var report = result.CheckReports.Single(r => r.ItemLabel == "Raw");
    Assert.That(
      report.Results.Select(r => (r.Label, r.Outcome)),
      Is.EqualTo(
        new[]
        {
          (BuiltinChecks.ShouldExist, CheckOutcome.Passed),
          (BuiltinChecks.ShouldConformToSchema, CheckOutcome.Failed),
          (BuiltinChecks.EveryRowShouldDeserialize, CheckOutcome.Skipped),
          ("rating should not be negative", CheckOutcome.Skipped),
        }
      )
    );
    Assert.That(report.FailedOnly(BuiltinChecks.ShouldConformToSchema), Is.True);
    Assert.That(report[BuiltinChecks.ShouldConformToSchema].Detail, Does.Contain("rating"));
    Assert.That(
      report["rating should not be negative"].Detail,
      Is.EqualTo("skipped: \"should conform to the schema\" failed")
    );
  }

  [Test]
  public async Task CleanInput_PassesEveryBuiltinCheck_AndRunsTheDeclaredChecks()
  {
    await using var sp = Host(ValidationResult.Success());

    var result = await sp.GetRequiredService<IFlowthruService>().RunAsync("main", Deep);

    Assert.That(result.IsSuccess, Is.True);
    var report = result.CheckReports.Single(r => r.ItemLabel == "Raw");
    Assert.That(report.Results.Select(r => r.Outcome), Is.All.EqualTo(CheckOutcome.Passed));
    Assert.That(
      report.Results.Select(r => r.Label),
      Is.EqualTo(
        new[]
        {
          BuiltinChecks.ShouldExist,
          BuiltinChecks.ShouldConformToSchema,
          BuiltinChecks.EveryRowShouldDeserialize,
          "rating should not be negative",
        }
      )
    );
  }

  [Test]
  public async Task ShallowPreFlight_ReportsTheShallowBuiltins_ThenTheSampleTier()
  {
    await using var sp = Host(ValidationResult.Success());

    var result = await sp.GetRequiredService<IFlowthruService>()
      .RunAsync("main", new ExecutionOptions { ValidationDepth = ValidationDepth.Shallow });

    var report = result.CheckReports.Single(r => r.ItemLabel == "Raw");
    Assert.That(
      report.Results.Select(r => r.Label),
      Is.EqualTo(
        new[]
        {
          BuiltinChecks.ShouldExist,
          BuiltinChecks.ShouldConformToSchema,
          // An Auto row check on an input runs on the pre-flight sample.
          "rating should not be negative",
        }
      )
    );
  }

  [Test]
  public async Task MissingInput_FailsShouldExist_AndSkipsEverythingAfter()
  {
    var missing = ValidationResult.Failure(
      "Raw",
      ValidationErrorType.NotFound,
      "no file at raw.csv"
    );
    await using var sp = Host(missing);

    var result = await sp.GetRequiredService<IFlowthruService>().RunAsync("main", Deep);

    var report = result.CheckReports.Single(r => r.ItemLabel == "Raw");
    Assert.That(report.Failed(BuiltinChecks.ShouldExist), Is.True);
    Assert.That(
      report.Results.Skip(1).Select(r => r.Outcome),
      Is.All.EqualTo(CheckOutcome.Skipped)
    );
    // The existing error shape is unchanged: a missing input is still MissingInput.
    var cause = ((RuntimeError.PreFlightFailed)result.FirstFailure!.Error).Cause;
    Assert.That(cause, Is.InstanceOf<PreFlightError.MissingInput>());
  }

  // ── Opt-in (maintainer decision 2026-11-30) ───────────────────────────

  private static readonly ValidationResult Missing = ValidationResult.Failure(
    "Raw",
    ValidationErrorType.NotFound,
    "no file at raw.csv"
  );

  [Test]
  public async Task AnItemThatDeclaresNoBuiltin_StillChecksItExists()
  {
    await using var sp = Host(Missing, builtins: item => item);

    var result = await sp.GetRequiredService<IFlowthruService>().RunAsync("main", Deep);

    Assert.That(result.IsSuccess, Is.False);
    var report = result.CheckReports.Single(r => r.ItemLabel == "Raw");
    Assert.That(
      report.Results.Select(r => (r.Label, r.Outcome)),
      Is.EqualTo(
        new[]
        {
          (BuiltinChecks.ShouldExist, CheckOutcome.Failed),
          ("rating should not be negative", CheckOutcome.Skipped),
        }
      )
    );
    var cause = ((RuntimeError.PreFlightFailed)result.FirstFailure!.Error).Cause;
    Assert.That(cause, Is.InstanceOf<PreFlightError.MissingInput>());
  }

  [Test]
  public async Task AnItemOptedOutOfCheckExists_RunsNoBuiltin()
  {
    // The probe would report the input missing, but the item opted out.
    await using var sp = Host(Missing, builtins: item => item.WithoutCheckExists());

    var result = await sp.GetRequiredService<IFlowthruService>().RunAsync("main", Deep);

    Assert.That(result.IsSuccess, Is.True);
    var report = result.CheckReports.Single(r => r.ItemLabel == "Raw");
    Assert.That(
      report.Results.Select(r => r.Label),
      Is.EqualTo(new[] { "rating should not be negative" })
    );
  }

  [Test]
  public async Task TheChain_HoldsAmongDeclaredBuiltins_AnUndeclaredLinksFailureFallsToTheNext()
  {
    // Only "every row should deserialize" runs (the item opted out of "should
    // exist"), so the missing file (an exists failure) fails it, and the
    // declared check is skipped.
    await using var sp = Host(
      Missing,
      builtins: item => item.WithoutCheckExists().CheckEveryRowDeserializes()
    );

    var result = await sp.GetRequiredService<IFlowthruService>().RunAsync("main", Deep);

    Assert.That(result.IsSuccess, Is.False);
    var report = result.CheckReports.Single(r => r.ItemLabel == "Raw");
    Assert.That(
      report.Results.Select(r => (r.Label, r.Outcome)),
      Is.EqualTo(
        new[]
        {
          (BuiltinChecks.EveryRowShouldDeserialize, CheckOutcome.Failed),
          ("rating should not be negative", CheckOutcome.Skipped),
        }
      )
    );
    var cause = ((RuntimeError.PreFlightFailed)result.FirstFailure!.Error).Cause;
    Assert.That(cause, Is.InstanceOf<PreFlightError.MissingInput>());
  }

  [Test]
  public async Task AProbeThatThrew_FailsTheFirstDeclaredBuiltin_EvenWhenItIsOnlyExists()
  {
    // An exception in the probe can't be classified; it must not pass silently.
    var threw = ValidationResult.FromException("Raw", new InvalidOperationException("boom"));
    await using var sp = Host(threw, builtins: item => item);

    var result = await sp.GetRequiredService<IFlowthruService>().RunAsync("main", Deep);

    Assert.That(result.IsSuccess, Is.False);
    var report = result.CheckReports.Single(r => r.ItemLabel == "Raw");
    Assert.That(
      report.Results.Select(r => (r.Label, r.Outcome)),
      Is.EqualTo(
        new[]
        {
          (BuiltinChecks.ShouldExist, CheckOutcome.Failed),
          ("rating should not be negative", CheckOutcome.Skipped),
        }
      )
    );
    Assert.That(report[BuiltinChecks.ShouldExist].Detail, Does.Contain("boom"));
  }

  [Test]
  public async Task AnErrorPastTheLastDeclaredBuiltin_IsDropped()
  {
    // Only exists is declared; a schema mismatch belongs to a link nobody asked for.
    var missingColumn = ValidationResult.Failure(
      "Raw",
      ValidationErrorType.SchemaMismatch,
      "column 'rating' is missing"
    );
    await using var sp = Host(missingColumn, builtins: item => item);

    var result = await sp.GetRequiredService<IFlowthruService>().RunAsync("main", Deep);

    Assert.That(result.IsSuccess, Is.True);
    var report = result.CheckReports.Single(r => r.ItemLabel == "Raw");
    Assert.That(
      report.Results.Select(r => (r.Label, r.Outcome)),
      Is.EqualTo(
        new[]
        {
          (BuiltinChecks.ShouldExist, CheckOutcome.Passed),
          ("rating should not be negative", CheckOutcome.Passed),
        }
      )
    );
  }

  [Test]
  public async Task DepthSelectsBuiltinTiers_DeserializesWaitsForDeep()
  {
    await using var sp = Host(ValidationResult.Success());
    var service = sp.GetRequiredService<IFlowthruService>();

    var shallow = await service.RunAsync(
      "main",
      new ExecutionOptions { ValidationDepth = ValidationDepth.Shallow }
    );
    var deep = await service.RunAsync("main", Deep);

    Assert.That(
      shallow.CheckReports.Single(r => r.ItemLabel == "Raw").Results.Select(r => r.Label),
      Does.Not.Contain(BuiltinChecks.EveryRowShouldDeserialize)
    );
    Assert.That(
      deep.CheckReports.Single(r => r.ItemLabel == "Raw").Results.Select(r => r.Label),
      Does.Contain(BuiltinChecks.EveryRowShouldDeserialize)
    );
  }

  [Test]
  public async Task ABuiltinPinnedOnDemand_DoesNotRunAtPreFlight()
  {
    await using var sp = Host(Missing, builtins: item => item.CheckExists(at: CheckAt.OnDemand));

    var result = await sp.GetRequiredService<IFlowthruService>().RunAsync("main", Deep);

    Assert.That(result.IsSuccess, Is.True);
    var check = await sp.GetRequiredService<IFlowthruService>().CheckAsync();
    Assert.That(check.HasErrors, Is.True);
    Assert.That(
      check.Items.Single(i => i.ItemLabel == "Raw").Results.Select(r => (r.Label, r.Outcome)),
      Is.EqualTo(new[] { (BuiltinChecks.ShouldExist, CheckOutcome.Failed) })
    );
  }

  [Test]
  public async Task AnOutputThatDeclaresNoWriteTarget_IsNotProbed()
  {
    var unreachable = ValidationResult.Failure(
      "Copied",
      ValidationErrorType.WriteAccessDenied,
      "read-only bucket"
    );
    await using var sp = Host(ValidationResult.Success(), copiedTarget: unreachable);

    var result = await sp.GetRequiredService<IFlowthruService>().RunAsync("main", Deep);

    Assert.That(result.IsSuccess, Is.True);
    Assert.That(result.CheckReports.Any(r => r.ItemLabel == "Copied"), Is.False);
  }

  /// <summary>
  /// A binding over an in-memory value whose shallow and deep inspection
  /// return <see cref="Inspection"/>, as a file with that defect would.
  /// </summary>
  private sealed record InspectedBinding<T>(T Value, ValidationResult Inspection) : IBinding<T>
    where T : notnull
  {
    public IReadOnlyList<global::Flowthru.Data.Quality.ResourceCheck> ResourceChecks => [];
    public IReadOnlyList<global::Flowthru.Validation.Runtime.ServiceDependency> ServiceDependencies =>
      [];
    public global::Flowthru.Data.Quality.StructuralChecks<T> StructuralChecks =>
      global::Flowthru.Data.Quality.StructuralChecks<T>.Standard;
    public global::Flowthru.Data.Catalog.BindingTraits Traits =>
      global::Flowthru.Data.Catalog.BindingTraits.Default;

    public string Format => "inspected";

    public IReadOnlyDictionary<string, string> Values { get; } = new Dictionary<string, string>();

    public IReadOnlyList<string> AcceptedKeys => [];

    public IBinding<T> WithValues(IReadOnlyDictionary<string, string> values) => this;

    public IStorageAdapter<T> CreateAdapter(BindingContext context)
    {
      var adapter = new MemoryStorageAdapter<T>();
      adapter.Save(Value).Run().GetAwaiter().GetResult();
      return new InspectedAdapter<T>(adapter, Inspection);
    }
  }
}

/// <summary>A storage adapter whose inspections return a fixed result.</summary>
internal sealed class InspectedAdapter<T>(IStorageAdapter<T> inner, ValidationResult inspection)
  : IStorageAdapter<T>
{
  public StorageTraits Traits => inner.Traits;

  public FlowIO<T> Load() => inner.Load();

  public FlowIO<FlowUnit> Save(T data) => inner.Save(data);

  public FlowIO<bool> Exists() => inner.Exists();

  public FlowIO<ValidationResult> ProbeSample(int sampleSize) => FlowIO.Pure(inspection);

  public FlowIO<ValidationResult> ProbeAllRows() => FlowIO.Pure(inspection);

  public FlowIO<ValidationResult> ProbeWriteTarget() => FlowIO.Pure(inspection);
}
