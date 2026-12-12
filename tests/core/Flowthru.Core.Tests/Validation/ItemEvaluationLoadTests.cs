using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;
using Flowthru.Data.Schema;
using Flowthru.Data.Storage;
using Flowthru.Prelude;
using Flowthru.Validation.Runtime;

namespace Flowthru.Core.Tests.Validation;

/// <summary>
/// An item whose stored data can't be loaded is evaluated in full (as FUnit
/// item tests do): the report says the data didn't load and why, instead of
/// only skipping the checks that couldn't run.
/// </summary>
[TestFixture]
[Category("Validation")]
public class ItemEvaluationLoadTests
{
  public sealed record Company(string Id) : IStructuredSerializable;

  private const string IdNotBlank = "id should not be blank";

  public sealed class Catalog(string path) : CatalogAbstract
  {
    public IItem<IEnumerable<Company>> Bare =>
      Declare(
        Item.Of<IEnumerable<Company>>("Bare")
          .WithoutCheckExists()
          .CheckEach(condition: c => c.Id.Length > 0, label: IdNotBlank)
          .Bind(b => b.Json().AtPath(path))
      );

    public IItem<IEnumerable<Company>> Existing =>
      Declare(
        Item.Of<IEnumerable<Company>>("Existing")
          .CheckEach(condition: c => c.Id.Length > 0, label: IdNotBlank)
          .Bind(b => b.Json().AtPath(path))
      );
  }

  private const string DriftLabel = "column types should match the model";

  /// <summary>Reads with a type-drift warning, then fails to load.</summary>
  public sealed class DriftingCatalog : CatalogAbstract
  {
    public IItem<int> Drifting =>
      Declare(
        Item.Of<int>("Drifting")
          .CheckConformsToSchema()
          .Check(condition: v => v > 0, label: "value should be positive")
          .Bind(_ => new DriftingBinding())
      );
  }

  private sealed record DriftingBinding : IBinding<int>
  {
    public IReadOnlyList<ResourceCheck> ResourceChecks => [];
    public IReadOnlyList<ServiceDependency> ServiceDependencies => [];
    public StructuralChecks<int> StructuralChecks =>
      StructuralChecks<int>.Standard.WithReadWarning(
        DriftLabel,
        e => e.ErrorType == ValidationErrorType.TypeMismatch
      );
    public BindingTraits Traits => BindingTraits.Default;
    public string Format => "drifting";
    public IReadOnlyDictionary<string, string> Values { get; } = new Dictionary<string, string>();

    public IReadOnlyList<string> AcceptedKeys => [];

    public IBinding<int> WithValues(IReadOnlyDictionary<string, string> values) => this;

    public IStorageAdapter<int> CreateAdapter(BindingContext context) => new Adapter();

    private sealed class Adapter : IStorageAdapter<int>
    {
      private static readonly ValidationResult Drifted = ValidationResult.Failure(
        "Drifting",
        ValidationErrorType.TypeMismatch,
        "Price: numeric(18,6) vs numeric"
      );

      public StorageTraits Traits => new();

      public FlowIO<int> Load() => FlowIO.Lift<int>(() => throw new IOException("unreadable"));

      public FlowIO<FlowUnit> Save(int data) => FlowIO.Pure(FlowUnit.Default);

      public FlowIO<bool> Exists() => FlowIO.Pure(true);

      public FlowIO<ValidationResult> ProbeSample(int sampleSize) => FlowIO.Pure(Drifted);

      public FlowIO<ValidationResult> ProbeAllRows() => FlowIO.Pure(Drifted);

      public FlowIO<ValidationResult> ProbeWriteTarget() => FlowIO.Pure(ValidationResult.Success());
    }
  }

  private string _dir = null!;

  [SetUp]
  public void SetUp()
  {
    _dir = Path.Combine(Path.GetTempPath(), $"flowthru-load-{Guid.NewGuid():N}");
    Directory.CreateDirectory(_dir);
  }

  [TearDown]
  public void TearDown() => Directory.Delete(_dir, recursive: true);

  private string Write(string name, string contents)
  {
    var path = Path.Combine(_dir, name);
    File.WriteAllText(path, contents);
    return path;
  }

  [Test]
  public async Task LoadableData_IsReportedLoaded()
  {
    var path = Write("good.json", """[{ "Id": "C1" }]""");

    var report = await ItemEvaluation.FullyAsync(new Catalog(path).Bare);

    Assert.That(report.Loaded, Is.True);
    Assert.That(report.LoadError, Is.Null);
  }

  [Test]
  public async Task WithNoBuiltin_AMissingFile_IsALoadFailure()
  {
    var report = await ItemEvaluation.FullyAsync(
      new Catalog(Path.Combine(_dir, "missing.json")).Bare
    );

    Assert.That(report.Loaded, Is.False);
    Assert.That(report.LoadError, Is.Not.Null);
    Assert.That(report.LoadError!.Message, Is.Not.Empty);
    Assert.That(report.Skipped(IdNotBlank), Is.True);
  }

  [Test]
  public async Task WithABuiltinThatPasses_AMalformedFile_FailsTheBuiltin_AndIsALoadFailure()
  {
    var path = Write("malformed.json", "[{ \"Id\": ");

    var report = await ItemEvaluation.FullyAsync(new Catalog(path).Existing);

    Assert.That(report.Loaded, Is.False);
    Assert.That(report.LoadError!.Message, Is.Not.Empty);
    Assert.That(report.Failed(BuiltinChecks.ShouldExist), Is.True);
    Assert.That(report.Skipped(IdNotBlank), Is.True);
  }

  [Test]
  public async Task AFailedLoad_KeepsTheBindingsReadWarnings()
  {
    var report = await ItemEvaluation.FullyAsync(new DriftingCatalog().Drifting);

    Assert.That(report.Loaded, Is.False);
    Assert.That(report[DriftLabel].Failed, Is.True, "the drift warning is still reported");
    Assert.That(report[DriftLabel].Severity, Is.EqualTo(CheckSeverity.Warn));
  }

  [Test]
  public async Task TheLoadState_SurvivesTheTypedView()
  {
    var report = await ItemEvaluation.FullyAsync(
      new Catalog(Path.Combine(_dir, "missing.json")).Bare
    );

    var typed = new ItemReport<Company>(report);

    Assert.That(typed.Loaded, Is.False);
    Assert.That(typed.LoadError, Is.SameAs(report.LoadError));
  }
}
