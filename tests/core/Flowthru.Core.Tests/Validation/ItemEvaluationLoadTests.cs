using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;
using Flowthru.Data.Schema;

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
          .CheckEach(condition: c => c.Id.Length > 0, label: IdNotBlank)
          .Bind(b => b.Json().AtPath(path))
      );

    public IItem<IEnumerable<Company>> Existing =>
      Declare(
        Item.Of<IEnumerable<Company>>("Existing")
          .CheckExists()
          .CheckEach(condition: c => c.Id.Length > 0, label: IdNotBlank)
          .Bind(b => b.Json().AtPath(path))
      );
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
