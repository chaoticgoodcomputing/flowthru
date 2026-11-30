using Flowthru.FUnit.SourceGenerators;

namespace FUnit.SourceGenerators.Tests;

/// <summary>
/// Tests for <see cref="ItemTestRunnerGenerator"/>: item tests (ADR 0015)
/// become one framework test per fixture, plus a forward per inline
/// <c>[FUnitItemTest]</c>.
/// </summary>
[TestFixture]
public class ItemTestRunnerGeneratorTests
{
  private const string Stubs = """
    namespace Flowthru.Data.Catalog
    {
      [System.AttributeUsage(System.AttributeTargets.Method, AllowMultiple = true)]
      public abstract class FixtureAttribute : System.Attribute
      {
        protected FixtureAttribute(string path, string sourceFilePath) { }
      }

      public sealed class JsonFixtureAttribute : FixtureAttribute
      {
        public JsonFixtureAttribute(string path, string sourceFilePath = "") : base(path, sourceFilePath) { }
      }
    }

    namespace Flowthru.Step.Testing
    {
      public sealed class FUnitItemTestsAttribute : System.Attribute
      {
        public FUnitItemTestsAttribute(string itemName) { }
      }

      public sealed class FUnitItemTestAttribute : System.Attribute { }

      public sealed class FailsAttribute : System.Attribute
      {
        public FailsAttribute(string label) { }
      }

      public class FUnitCatalogContext
      {
        protected void RunItemTest(string methodName, int fixtureIndex, string fixturePath) { }
      }
    }

    namespace Sample
    {
      public class Report { }
    }
    """;

  private static string? Runner(string consumer)
  {
    var result = AnalyzerTestHarness.RunGenerator(
      new ItemTestRunnerGenerator(),
      new[] { Stubs, consumer },
      System.Array.Empty<System.Reflection.Assembly>(),
      new[] { TestFrameworkStubs.NUnit }
    );
    return result.GeneratedSources.FirstOrDefault(g => g.HintName.Contains("NUnitRunner")).Source;
  }

  [Test]
  public void OneFixture_EmitsOneTestThatRunsIt()
  {
    var runner = Runner(
      """
      using Flowthru.Data.Catalog;
      using Flowthru.Step.Testing;

      namespace Sample
      {
        public partial class Catalog
        {
          [FUnitItemTests("Companies")]
          public class CompaniesTests : FUnitCatalogContext
          {
            [JsonFixture("Fixtures/typical.json")]
            public void Typical() { }
          }
        }
      }
      """
    );

    Assert.That(runner, Is.Not.Null);
    Assert.That(runner, Does.Contain("[NUnit.Framework.TestFixture]"));
    Assert.That(runner, Does.Contain(": Catalog.CompaniesTests"));
    Assert.That(
      runner,
      Does.Contain(
        "public new void Typical() => RunItemTest(\"Typical\", 0, \"Fixtures/typical.json\");"
      ),
      runner
    );
  }

  [Test]
  public void StackedFixtures_EmitOneTestPerFixture()
  {
    var runner = Runner(
      """
      using Flowthru.Data.Catalog;
      using Flowthru.Step.Testing;

      namespace Sample
      {
        public partial class Catalog
        {
          [FUnitItemTests("Companies")]
          public class CompaniesTests : FUnitCatalogContext
          {
            [JsonFixture("Fixtures/rating_over_one.json")]
            [JsonFixture("Fixtures/negative-rating.json")]
            [Fails(label: "rating should be between 0 and 1")]
            public void OutOfRange(Report report) { }
          }
        }
      }
      """
    );

    Assert.That(
      runner,
      Does.Contain(
        "public void OutOfRange__rating_over_one() => RunItemTest(\"OutOfRange\", 0, \"Fixtures/rating_over_one.json\");"
      ),
      runner
    );
    Assert.That(
      runner,
      Does.Contain(
        "public void OutOfRange__negative_rating() => RunItemTest(\"OutOfRange\", 1, \"Fixtures/negative-rating.json\");"
      ),
      runner
    );
  }

  [Test]
  public void FixtureTestTakingTheReport_IsNotHidden()
  {
    var runner = Runner(
      """
      using Flowthru.Data.Catalog;
      using Flowthru.Step.Testing;

      namespace Sample
      {
        public partial class Catalog
        {
          [FUnitItemTests("Companies")]
          public class CompaniesTests : FUnitCatalogContext
          {
            [JsonFixture("Fixtures/dup.json")]
            public void Duplicate(Report report) { }
          }
        }
      }
      """
    );

    Assert.That(
      runner,
      Does.Contain(
        "public void Duplicate() => RunItemTest(\"Duplicate\", 0, \"Fixtures/dup.json\");"
      ),
      runner
    );
  }

  [Test]
  public void InlineItemTest_IsForwarded()
  {
    var runner = Runner(
      """
      using Flowthru.Step.Testing;

      namespace Sample
      {
        public partial class Catalog
        {
          [FUnitItemTests("Companies")]
          public class CompaniesTests : FUnitCatalogContext
          {
            [FUnitItemTest]
            public void BlankRating() { }

            public void NotATest() { }
          }
        }
      }
      """
    );

    Assert.That(
      runner,
      Does.Contain("public new void BlankRating() => base.BlankRating();"),
      runner
    );
    Assert.That(runner, Does.Not.Contain("NotATest"), runner);
  }

  [Test]
  public void AbstractTestClass_GetsNoRunner()
  {
    var runner = Runner(
      """
      using Flowthru.Data.Catalog;
      using Flowthru.Step.Testing;

      namespace Sample
      {
        public partial class Catalog
        {
          [FUnitItemTests("Companies")]
          public abstract class CompaniesTests : FUnitCatalogContext
          {
            [JsonFixture("Fixtures/typical.json")]
            public void Typical() { }
          }
        }
      }
      """
    );

    Assert.That(runner, Is.Null);
  }

  [Test]
  public void NoTestFramework_EmitsNothing()
  {
    var result = AnalyzerTestHarness.RunGenerator(
      new ItemTestRunnerGenerator(),
      new[]
      {
        Stubs,
        """
        namespace Sample
        {
          [Flowthru.Step.Testing.FUnitItemTests("Companies")]
          public class CompaniesTests : Flowthru.Step.Testing.FUnitCatalogContext
          {
            [Flowthru.Data.Catalog.JsonFixture("a.json")]
            public void A() { }
          }
        }
        """,
      }
    );

    Assert.That(result.GeneratedSources, Is.Empty);
  }
}
