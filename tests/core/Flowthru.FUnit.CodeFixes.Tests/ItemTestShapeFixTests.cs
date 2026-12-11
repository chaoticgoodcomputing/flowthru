namespace Flowthru.FUnit.CodeFixes.Tests;

/// <summary>
/// Tests for the fixes of the item-test shape diagnostics (ADR 0015):
/// FU203 marks a forgotten test <c>[FUnitItemTest]</c>, FU204 drops the
/// <c>[FUnitItemTest]</c> that hides a method's fixtures, FU205 drops an
/// outcome attribute an inline test ignores, FU207 drops an outcome that
/// can't hold when the fixture doesn't load.
/// </summary>
[TestFixture]
[Category("CodeFixes")]
public class ItemTestShapeFixTests
{
  private static string Catalog(string tests) =>
    $$"""
      using System.Collections.Generic;
      using Flowthru.Data.Catalog;
      using Flowthru.Step.Testing;

      namespace Sample
      {
        public partial class Catalog : CatalogAbstract
        {
          public IItem<IEnumerable<Company>> Companies =>
            Declare(
              Item.Of<IEnumerable<Company>>("Companies")
                .Check(condition: r => r.RowCount(), label: "ids should be unique")
            );

          [FUnitItemTests(nameof(Companies))]
          public class CompaniesTests : FUnitCatalogContext
          {
            [JsonFixture("a.json")]
            [Fails(label: "ids should be unique")]
            public void DuplicateId() { }

      {{tests}}
          }
        }
      }
      """;

  [Test]
  public async Task Fu203_MarksTheMethodAnInlineTest()
  {
    await ItemTestFixHarness.VerifyAsync<Fu203MarkInlineItemTestFix>(
      Catalog(
        """
              public void {|FU203:Forgotten|}() { }
        """
      ),
      Catalog(
        """
              [FUnitItemTest]
              public void Forgotten() { }
        """
      )
    );
  }

  [Test]
  public async Task Fu204_DropsTheInlineMarkerSoTheFixturesRun()
  {
    await ItemTestFixHarness.VerifyAsync<Fu204RemoveInlineMarkerFix>(
      Catalog(
        """
              [FUnitItemTest]
              [JsonFixture("b.json")]
              public void {|FU204:Both|}() { }
        """
      ),
      Catalog(
        """
              [JsonFixture("b.json")]
              public void Both() { }
        """
      )
    );
  }

  [Test]
  public async Task Fu205_DropsTheIgnoredOutcomeAttribute()
  {
    await ItemTestFixHarness.VerifyAsync<Fu205RemoveIgnoredOutcomeFix>(
      Catalog(
        """
              [FUnitItemTest]
              [{|FU205:Fails(label: "ids should be unique")|}]
              public void InMemory() { }
        """
      ),
      Catalog(
        """
              [FUnitItemTest]
              public void InMemory() { }
        """
      )
    );
  }

  [Test]
  public async Task Fu205_DropsAnIgnoredFailsToLoad()
  {
    await ItemTestFixHarness.VerifyAsync<Fu205RemoveIgnoredOutcomeFix>(
      Catalog(
        """
              [FUnitItemTest]
              [{|FU205:FailsToLoad|}]
              public void InMemory() { }
        """
      ),
      Catalog(
        """
              [FUnitItemTest]
              public void InMemory() { }
        """
      )
    );
  }

  [Test]
  public async Task Fu207_DropsAnOutcomeThatCantHoldWhenTheFixtureDoesNotLoad()
  {
    await ItemTestFixHarness.VerifyAsync<Fu207RemoveUnreachableOutcomeFix>(
      Catalog(
        """
              [JsonFixture("missing.json")]
              [FailsToLoad]
              [{|FU207:Fails(label: "ids should be unique")|}]
              public void Missing() { }
        """
      ),
      Catalog(
        """
              [JsonFixture("missing.json")]
              [FailsToLoad]
              public void Missing() { }
        """
      )
    );
  }

  [Test]
  public async Task Fu206_DropsTheParametersFUnitCantPass()
  {
    await ItemTestFixHarness.VerifyAsync<Fu206FixTestSignatureFix>(
      Catalog(
        """
              [JsonFixture("b.json")]
              public void {|FU206:Typical|}(int count, string name) { }
        """
      ),
      Catalog(
        """
              [JsonFixture("b.json")]
              public void Typical() { }
        """
      )
    );
  }

  [Test]
  public async Task Fu206_KeepsTheReportParameter()
  {
    await ItemTestFixHarness.VerifyAsync<Fu206FixTestSignatureFix>(
      Catalog(
        """
              [JsonFixture("b.json")]
              public void {|FU206:Typical|}(int count, Flowthru.Data.Quality.ItemReport<Company> report) { }
        """
      ),
      Catalog(
        """
              [JsonFixture("b.json")]
              public void Typical(Flowthru.Data.Quality.ItemReport<Company> report) { }
        """
      )
    );
  }
}
