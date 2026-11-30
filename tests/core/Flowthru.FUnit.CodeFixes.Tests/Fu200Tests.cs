namespace Flowthru.FUnit.CodeFixes.Tests;

/// <summary>
/// Tests for FU200's fix (<see cref="Fu200UseDeclaredLabelFix"/>): a test
/// naming a mistyped or reworded label is pointed at the check's label.
/// </summary>
[TestFixture]
[Category("CodeFixes")]
public class Fu200Tests
{
  private static string Catalog(string checkLabel, string tests) =>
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
                .Check(condition: r => r.RowCount(), label: {{checkLabel}})
            );

          [FUnitItemTests(nameof(Companies))]
          public class CompaniesTests : FUnitCatalogContext
          {
      {{tests}}
          }
        }
      }
      """;

  [Test]
  public async Task AMistypedLabel_IsCorrected()
  {
    await ItemTestFixHarness.VerifyAsync<Fu200UseDeclaredLabelFix>(
      Catalog(
        "{|FU201:\"ids should be unique\"|}",
        """
              [JsonFixture("a.json")]
              [Fails(label: {|FU200:"ids should be uniqe"|})]
              public void DuplicateId() { }
        """
      ),
      Catalog(
        "\"ids should be unique\"",
        """
              [JsonFixture("a.json")]
              [Fails(label: "ids should be unique")]
              public void DuplicateId() { }
        """
      )
    );
  }

  [Test]
  public async Task AfterACheckIsReworded_EveryTestNamingItIsUpdated()
  {
    await ItemTestFixHarness.VerifyAsync<Fu200UseDeclaredLabelFix>(
      Catalog(
        "{|FU201:\"company ids should never repeat\"|}",
        """
              [JsonFixture("a.json")]
              [Fails(label: {|FU200:"ids should be unique"|})]
              public void DuplicateId(Flowthru.Data.Quality.ItemReport<Company> report) =>
                _ = report[label: {|FU200:"ids should be unique"|}];

              [JsonFixture("b.json")]
              [Fails(label: {|FU200:"ids should be unique"|})]
              public void AnotherDuplicateId() { }
        """
      ),
      Catalog(
        "\"company ids should never repeat\"",
        """
              [JsonFixture("a.json")]
              [Fails(label: "company ids should never repeat")]
              public void DuplicateId(Flowthru.Data.Quality.ItemReport<Company> report) =>
                _ = report[label: "company ids should never repeat"];

              [JsonFixture("b.json")]
              [Fails(label: "company ids should never repeat")]
              public void AnotherDuplicateId() { }
        """
      )
    );
  }

  [Test]
  public async Task OnlyLabelArguments_AreUpdated()
  {
    await ItemTestFixHarness.VerifyAsync<Fu200UseDeclaredLabelFix>(
      Catalog(
        "{|FU201:\"company ids should never repeat\"|}",
        """
              [JsonFixture("a.json")]
              [Fails(label: {|FU200:"ids should be unique"|})]
              public void DuplicateId() => System.Console.WriteLine("ids should be unique");
        """
      ),
      Catalog(
        "\"company ids should never repeat\"",
        """
              [JsonFixture("a.json")]
              [Fails(label: "company ids should never repeat")]
              public void DuplicateId() => System.Console.WriteLine("ids should be unique");
        """
      )
    );
  }

  [Test]
  public async Task ALabelHeldInAConstant_IsFixedInTheConstant_NotInlined()
  {
    await ItemTestFixHarness.VerifyAsync<Fu200UseDeclaredLabelFix>(
      Catalog(
        "{|FU201:\"company ids should never repeat\"|}",
        """
              private const string Unique = "ids should be unique";

              [JsonFixture("a.json")]
              [Fails(label: {|FU200:Unique|})]
              public void DuplicateId() { }
        """
      ),
      Catalog(
        "\"company ids should never repeat\"",
        """
              private const string Unique = "company ids should never repeat";

              [JsonFixture("a.json")]
              [Fails(label: Unique)]
              public void DuplicateId() { }
        """
      )
    );
  }
}
