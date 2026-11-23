namespace Flowthru.FUnit.CodeFixes.Tests;

/// <summary>
/// Tests for FU201's fix (<see cref="Fu201ScaffoldFailingTestFix"/>), which
/// scaffolds a test that fails an untested check, and FU202's
/// (<see cref="Fu202UseJsonFixtureFix"/>), which swaps a fixture format that
/// can't hold the item for JSON.
/// </summary>
[TestFixture]
[Category("CodeFixes")]
public class Fu201Fu202Tests
{
  [Test]
  public async Task Fu201_ScaffoldsAJsonFixtureTestThatFailsTheCheck()
  {
    await ItemTestFixHarness.VerifyAsync<Fu201ScaffoldFailingTestFix>(
      """
      using System.Collections.Generic;
      using Flowthru.Data.Catalog;
      using Flowthru.Step.Testing;

      namespace Sample
      {
        public partial class Catalog : CatalogAbstract
        {
          public const string IdsUnique = "ids should be unique";

          public IItem<IEnumerable<Company>> Companies =>
            Declare(
              Item.Of<IEnumerable<Company>>("Companies")
                .CheckEach(condition: c => c.Rating >= 0m, label: {|FU201:"rating should not be negative"|})
                .Check(condition: r => r.RowCount(), label: IdsUnique)
            );

          [FUnitItemTests(nameof(Companies))]
          public class CompaniesTests : FUnitCatalogContext
          {
            [JsonFixture("Fixtures/companies_duplicate_id.json")]
            [Fails(label: IdsUnique)]
            public void DuplicateId() { }
          }
        }
      }
      """,
      """
      using System.Collections.Generic;
      using Flowthru.Data.Catalog;
      using Flowthru.Step.Testing;

      namespace Sample
      {
        public partial class Catalog : CatalogAbstract
        {
          public const string IdsUnique = "ids should be unique";

          public IItem<IEnumerable<Company>> Companies =>
            Declare(
              Item.Of<IEnumerable<Company>>("Companies")
                .CheckEach(condition: c => c.Rating >= 0m, label: "rating should not be negative")
                .Check(condition: r => r.RowCount(), label: IdsUnique)
            );

          [FUnitItemTests(nameof(Companies))]
          public class CompaniesTests : FUnitCatalogContext
          {
            [JsonFixture("Fixtures/companies_duplicate_id.json")]
            [Fails(label: IdsUnique)]
            public void DuplicateId() { }

            // TODO: write rows that break this check, and only this one, to the fixture.
            [JsonFixture("Fixtures/companies_rating_should_not_be_negative.json")]
            [Fails(label: "rating should not be negative")]
            public void RatingShouldNotBeNegative_Fails() { }
          }
        }
      }
      """
    );
  }

  [Test]
  public async Task Fu202_SwapsTheFixtureForJson()
  {
    await ItemTestFixHarness.VerifyAsync<Fu202UseJsonFixtureFix>(
      """
      using System.Collections.Generic;
      using Flowthru.Data.Catalog;
      using Flowthru.Step.Testing;

      namespace Sample
      {
        public partial class Catalog : CatalogAbstract
        {
          public IItem<IEnumerable<Order>> Orders => Declare(Item.Of<IEnumerable<Order>>("Orders"));

          [FUnitItemTests(nameof(Orders))]
          public class OrdersTests : FUnitCatalogContext
          {
            [{|FU202:CsvFixture("Fixtures/orders_typical.csv", NullValues = new[] { "" })|}]
            public void Typical() { }
          }
        }
      }
      """,
      """
      using System.Collections.Generic;
      using Flowthru.Data.Catalog;
      using Flowthru.Step.Testing;

      namespace Sample
      {
        public partial class Catalog : CatalogAbstract
        {
          public IItem<IEnumerable<Order>> Orders => Declare(Item.Of<IEnumerable<Order>>("Orders"));

          [FUnitItemTests(nameof(Orders))]
          public class OrdersTests : FUnitCatalogContext
          {
            [JsonFixture("Fixtures/orders_typical.json")]
            public void Typical() { }
          }
        }
      }
      """
    );
  }
}
