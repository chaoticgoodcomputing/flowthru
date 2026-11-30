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

    // Two fixtures naming one file: as JSON it holds typical rows; read as
    // CSV it doesn't conform. Each must run as itself.
    [JsonFixture("Fixtures/companies_typical.json")]
    [CsvFixture("Fixtures/companies_typical.json")]
    public void OneFileTwoFixtures() { }
  }
}

/// <summary>
/// ADR 0015 outcome semantics: the <c>[Fails]</c> set is exact,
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
