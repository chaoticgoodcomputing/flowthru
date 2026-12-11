using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;
using Flowthru.Step.Testing;

namespace Flowthru.FUnit.Tests.ItemTests;

public partial class ItemTestCatalog
{
  /// <summary>
  /// Item tests whose declared outcomes are wrong. Abstract, so no runner is
  /// generated; <see cref="ItemTestOutcomeTests"/> runs them and expects them
  /// to fail.
  /// </summary>
  [FUnitItemTests(nameof(Companies))]
  public abstract class MisdeclaredCompaniesTests : FUnitCatalogContext
  {
    [JsonFixture("Fixtures/companies_duplicate_id.json")]
    public void UndeclaredFailure() { }

    [JsonFixture("Fixtures/companies_typical.json")]
    [Fails(label: IdsUnique)]
    public void DeclaredFailureThatPasses() { }

    // FU200 reports the typo at build time; this test is of the test-time
    // backstop for items the analyzer can't attribute.
#pragma warning disable FU200
    [JsonFixture("Fixtures/companies_duplicate_id.json")]
    [Fails(label: "ids shuold be unique")]
    public void MistypedLabel() { }
#pragma warning restore FU200

    [JsonFixture("Fixtures/companies_missing_rating.json")]
    [Fails(label: BuiltinChecks.EveryRowShouldDeserialize)]
    [Passes(label: RatingInRange)]
    public void PassesOnASkippedCheck() { }

    [JsonFixture("Fixtures/companies_typical.json")]
    [Skips(label: RatingInRange)]
    public void SkipsOnAPassedCheck() { }

    [JsonFixture("Fixtures/companies_typical.json")]
    public void BodyAssertionFails() => Assert.Fail("body ran");

    // "should exist" fails before the load is attempted, so [FailsToLoad]
    // can't hold: the test must declare the built-in's failure instead.
    [JsonFixture("Fixtures/no_such_fixture.json")]
    [FailsToLoad]
    public void FailsToLoadBehindAFailedBuiltin() { }

    // Two fixtures naming one file: as JSON it holds typical rows; read as
    // CSV it doesn't conform. Each must run as itself.
    [JsonFixture("Fixtures/companies_typical.json")]
    [CsvFixture("Fixtures/companies_typical.json")]
    public void OneFileTwoFixtures() { }
  }
}

public partial class ItemTestCatalog
{
  /// <summary>
  /// Fixture tests of an item with no built-in check, whose fixtures may not
  /// load. Abstract, so no runner is generated; <see cref="ItemTestOutcomeTests"/>
  /// runs them.
  /// </summary>
  [FUnitItemTests(nameof(BareCompanies))]
  public abstract class UnloadableBareCompaniesTests : FUnitCatalogContext
  {
    [JsonFixture("Fixtures/no_such_fixture.json")]
    public void MissingFile() { }

    [JsonFixture("Fixtures/companies_malformed.json")]
    public void MalformedFile() { }

    [CsvFixture("Fixtures/companies_missing_rating_column.csv")]
    public void MissingColumn() { }

    [JsonFixture("Fixtures/companies_typical.json")]
    public void Typical() { }

    [JsonFixture("Fixtures/companies_typical.json")]
    [FailsToLoad]
    public void FailsToLoadButLoads() { }

    [JsonFixture("Fixtures/no_such_fixture.json")]
    [FailsToLoad(messageContaining: "nothing like this")]
    public void FailsToLoadWithTheWrongMessage() { }
  }
}

/// <summary>
/// Item-test outcome semantics: the <c>[Fails]</c> set is exact,
/// <c>[Passes]</c> needs ran-and-passed, <c>[Skips]</c> needs skipped, and an
/// unknown label fails with "did you mean …?".
/// </summary>
[TestFixture]
public class ItemTestOutcomeTests
{
  private sealed class Probe : ItemTestCatalog.MisdeclaredCompaniesTests
  {
    public void Run(string method, string fixture, int index = 0) =>
      RunItemTest(method, index, fixture);
  }

  private static string FailureOf(string method, string fixture)
  {
    using var probe = new Probe();
    return Assert.Throws<ItemTestFailedException>(() => probe.Run(method, fixture))!.Message;
  }

  private sealed class UnloadableProbe : ItemTestCatalog.UnloadableBareCompaniesTests
  {
    public void Run(string method, string fixture) => RunItemTest(method, 0, fixture);
  }

  private static string LoadFailureOf(string method, string fixture)
  {
    using var probe = new UnloadableProbe();
    return Assert.Throws<ItemTestFailedException>(() => probe.Run(method, fixture))!.Message;
  }

  [TestCase("MissingFile", "Fixtures/no_such_fixture.json")]
  [TestCase("MalformedFile", "Fixtures/companies_malformed.json")]
  [TestCase("MissingColumn", "Fixtures/companies_missing_rating_column.csv")]
  public void AFixtureThatDoesNotLoad_FailsATestWithNoOutcomes_NamingThePathAndTheError(
    string method,
    string fixture
  ) =>
    Assert.That(
      LoadFailureOf(method, fixture),
      Does.Contain($"fixture \"{fixture}\" couldn't be loaded").And.Contain("[FailsToLoad]")
    );

  [Test]
  public void TheLoadFailureMessage_CarriesTheLoadError() =>
    Assert.That(
      LoadFailureOf("MissingFile", "Fixtures/no_such_fixture.json"),
      Does.Contain("Load error: ").And.Contain("File not found at path:")
    );

  [Test]
  public void FailsToLoad_OnAFixtureThatLoads_FailsTheTest() =>
    Assert.That(
      LoadFailureOf("FailsToLoadButLoads", "Fixtures/companies_typical.json"),
      Does.Contain(
        "[FailsToLoad] expected the fixture \"Fixtures/companies_typical.json\" not to load, but it loaded"
      )
    );

  [Test]
  public void FailsToLoad_BehindAFailedBuiltin_SaysTheLoadWasNotAttempted()
  {
    var message = FailureOf("FailsToLoadBehindAFailedBuiltin", "Fixtures/no_such_fixture.json");
    Assert.That(
      message,
      Does.Contain("the load wasn't attempted: \"should exist\" failed first")
        .And.Contain("declare [Fails(label: \"should exist\")]")
        .And.Not.Contain("but it loaded")
    );
  }

  [Test]
  public void FailsToLoad_WithAMessageTheErrorDoesNotContain_FailsTheTest() =>
    Assert.That(
      LoadFailureOf("FailsToLoadWithTheWrongMessage", "Fixtures/no_such_fixture.json"),
      Does.Contain("expected the load error to contain \"nothing like this\"")
    );

  [Test]
  public void ABadFixture_FailsOnlyItsOwnTest()
  {
    using var probe = new UnloadableProbe();

    Assert.Throws<ItemTestFailedException>(
      () => probe.Run("MissingFile", "Fixtures/no_such_fixture.json")
    );
    Assert.DoesNotThrow(() => probe.Run("Typical", "Fixtures/companies_typical.json"));
  }

  [Test]
  public void StackedFixturesNamingOneFile_EachRunAsThemselves()
  {
    using var probe = new Probe();

    Assert.DoesNotThrow(
      () => probe.Run("OneFileTwoFixtures", "Fixtures/companies_typical.json", 0)
    );
    Assert.Throws<ItemTestFailedException>(
      () => probe.Run("OneFileTwoFixtures", "Fixtures/companies_typical.json", 1)
    );
  }

  [Test]
  public void AFailureTheTestDoesNotDeclare_FailsTheTest() =>
    Assert.That(
      FailureOf("UndeclaredFailure", "Fixtures/companies_duplicate_id.json"),
      Does.Contain("\"ids should be unique\" failed")
        .And.Contain("doesn't declare [Fails(label: \"ids should be unique\")]")
    );

  [Test]
  public void ADeclaredFailureThatPasses_FailsTheTest() =>
    Assert.That(
      FailureOf("DeclaredFailureThatPasses", "Fixtures/companies_typical.json"),
      Does.Contain("expected \"ids should be unique\" to be failed, but it passed")
    );

  [Test]
  public void AMistypedLabel_SuggestsTheCheck() =>
    Assert.That(
      FailureOf("MistypedLabel", "Fixtures/companies_duplicate_id.json"),
      Does.Contain("did you mean \"ids should be unique\"?")
    );

  [Test]
  public void PassesOnASkippedCheck_FailsTheTest() =>
    Assert.That(
      FailureOf("PassesOnASkippedCheck", "Fixtures/companies_missing_rating.json"),
      Does.Contain("expected \"rating should be between 0 and 1\" to be passed, but it was skipped")
    );

  [Test]
  public void SkipsOnAPassedCheck_FailsTheTest() =>
    Assert.That(
      FailureOf("SkipsOnAPassedCheck", "Fixtures/companies_typical.json"),
      Does.Contain("expected \"rating should be between 0 and 1\" to be skipped, but it passed")
    );

  [Test]
  public void TheBody_RunsAfterTheOutcomesHold()
  {
    using var probe = new Probe();
    var error = Assert.Throws<AssertionException>(
      () => probe.Run("BodyAssertionFails", "Fixtures/companies_typical.json")
    );
    Assert.That(error!.Message, Does.Contain("body ran"));
  }
}
