using Flowthru.FUnit.SourceGenerators;
using Flowthru.Tests.Helpers;
using FUnit.SourceGenerators.Tests;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp.Testing;
using Microsoft.CodeAnalysis.Testing;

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

  private const string CatalogSource = """
    using System.Collections.Generic;
    using Flowthru.Data.Catalog;

    namespace Sample
    {
      public partial class Catalog : CatalogAbstract
      {
        public IItem<IEnumerable<Company>> Companies =>
          Declare(
            Item.Of<IEnumerable<Company>>("Companies")
              .CheckEach(condition: c => c.Rating >= 0m, label: {|FU201:"rating should not be negative"|})
              .Check(condition: r => r.RowCount(), label: {|FU201:"ids should be unique"|})
          );

        public IItem<IEnumerable<Order>> Orders =>
          Declare(
            Item.Of<IEnumerable<Order>>("Orders")
              .Check(condition: r => r.RowCount(), label: {|FU201:"orders should exist"|})
          );
      }
    }
    """;

  private static string TestsSource(string companies, string orders) =>
    $$"""
      using Flowthru.Data.Catalog;
      using Flowthru.Step.Testing;

      namespace Sample
      {
        public partial class Catalog
        {
          [FUnitItemTests(nameof(Companies))]
          public class CompaniesTests : FUnitCatalogContext
          {
            [JsonFixture("Fixtures/companies_typical.json")]
            public void Typical() { }
      {{companies}}  }
        }

        public partial class Catalog
        {
          [FUnitItemTests(nameof(Orders))]
          public class OrdersTests : FUnitCatalogContext
          {
            [JsonFixture("Fixtures/orders_typical.json")]
            public void Typical() { }
      {{orders}}  }
        }
      }
      """;

  private static string Scaffold(string item, string label, string name) =>
    $$"""

            // TODO: write rows that break this check, and only this one, to the fixture.
            [JsonFixture("Fixtures/{{item}}_{{label.Replace(' ', '_')}}.json")]
            [Fails(label: "{{label}}")]
            public void {{name}}_Fails() { }
      
      """;

  [Test]
  public async Task Fu201_FixAll_ScaffoldsEveryCheckIntoTestClassesInAnotherDocument()
  {
    // The verifier skips Fix All when a fix offers none, so require one first.
    Assert.That(
      new Fu201ScaffoldFailingTestFix().GetFixAllProvider()?.GetSupportedFixAllScopes(),
      Does.Contain(FixAllScope.Solution)
    );

    var test =
      new CSharpCodeFixTest<ItemTestAnalyzer, Fu201ScaffoldFailingTestFix, NUnit4Verifier>();
    var stubs = new ProjectState("Flowthru.Core", LanguageNames.CSharp, "/stubs/", "cs");
    stubs.Sources.Add(("Stubs.cs", ItemTestStubs.Source));
    test.TestState.AdditionalProjects.Add("Flowthru.Core", stubs);
    test.TestState.AdditionalProjectReferences.Add("Flowthru.Core");
    test.TestState.Sources.Add(("/0/Catalog.cs", CatalogSource));
    test.TestState.Sources.Add(("/0/CatalogTests.cs", TestsSource("", "")));

    // One fix at a time and Fix All agree: tests are added in label order.
    var fixedCatalog = CatalogSource.Replace("{|FU201:", "").Replace("\"|}", "\"");
    var fixedTests = TestsSource(
      Scaffold("companies", "rating should not be negative", "RatingShouldNotBeNegative")
        + Scaffold("companies", "ids should be unique", "IdsShouldBeUnique"),
      Scaffold("orders", "orders should exist", "OrdersShouldExist")
    );
    foreach (var state in new[] { test.FixedState, test.BatchFixedState })
    {
      state.Sources.Add(("/0/Catalog.cs", fixedCatalog));
      state.Sources.Add(("/0/CatalogTests.cs", fixedTests));
    }
    await test.RunAsync();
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
