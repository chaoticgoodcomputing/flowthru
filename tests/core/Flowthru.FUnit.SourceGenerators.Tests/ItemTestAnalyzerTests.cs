using System.Collections.Immutable;
using Flowthru.FUnit.SourceGenerators;
using Microsoft.CodeAnalysis;

namespace FUnit.SourceGenerators.Tests;

/// <summary>
/// Tests for <see cref="ItemTestAnalyzer"/>: the build-time checks on FUnit
/// item tests (ADR 0015).
/// </summary>
[TestFixture]
public class ItemTestAnalyzerTests
{
  // The stubs compile as their own assembly, named as Flowthru's: the analyzer
  // tells framework code from the user's by assembly.
  private static readonly Lazy<MetadataReference> FlowthruStubs =
    new(() => AnalyzerTestHarness.CompileReference("Flowthru.Core", ItemTestStubs.Source));

  private static async Task<ImmutableArray<Diagnostic>> Analyze(string consumer) =>
    await AnalyzerTestHarness.RunAnalyzerAsync(
      new ItemTestAnalyzer(),
      new[] { consumer },
      new[] { FlowthruStubs.Value }
    );

  /// <summary>
  /// A catalog whose Companies item declares two checks, with
  /// <paramref name="tests"/> as the body of its item-test class.
  /// </summary>
  private static string Catalog(string tests) =>
    $$"""
      using System.Collections.Generic;
      using Flowthru.Data.Catalog;
      using Flowthru.Data.Quality;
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
      {{tests}}
          }
        }
      }
      """;

  private static void AssertNoCompilerErrors(ImmutableArray<Diagnostic> diagnostics) =>
    Assert.That(
      diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error && !d.Id.StartsWith("FU")),
      Is.Empty
    );

  // ── FU200: unknown label ───────────────────────────────────────────────

  [Test]
  public async Task FailsNamingNoCheck_IsUnknownLabel()
  {
    var diagnostics = await Analyze(
      Catalog(
        """
        [JsonFixture("a.json")]
        [Fails(label: "ids should be uniqe")]
        public void DuplicateId() { }
        """
      )
    );

    AssertNoCompilerErrors(diagnostics);
    var fu200 = diagnostics.WithId("FU200").Single();
    Assert.That(fu200.Severity, Is.EqualTo(DiagnosticSeverity.Error));
    Assert.That(fu200.GetMessage(), Does.Contain("ids should be uniqe"));
    Assert.That(fu200.GetMessage(), Does.Contain("ids should be unique"));
    Assert.That(
      fu200
        .Location.SourceTree!.ToString()
        .Substring(fu200.Location.SourceSpan.Start, fu200.Location.SourceSpan.Length),
      Is.EqualTo("\"ids should be uniqe\"")
    );
  }

  [Test]
  public async Task OutcomesNamingDeclaredAndBuiltinChecks_AreKnown()
  {
    var diagnostics = await Analyze(
      Catalog(
        """
        [JsonFixture("a.json")]
        [Fails(label: "ids should be unique")]
        [Passes(label: "rating should not be negative")]
        public void DuplicateId() { }

        [JsonFixture("b.json")]
        [Fails(label: BuiltinChecks.ShouldConformToSchema)]
        [Skips(label: IdsUnique)]
        [Skips(label: "rating should not be negative")]
        public void MissingColumn() { }
        """
      )
    );

    AssertNoCompilerErrors(diagnostics);
    Assert.That(diagnostics.WithId("FU200"), Is.Empty);
  }

  [Test]
  public async Task ObservedLabels_AreCheckedAgainstTheObservations()
  {
    var diagnostics = await Analyze(
      ObservedCatalog(
        """
        [JsonFixture("a.json")]
        [Fails(label: "rating should not be negative")]
        public void Typical(ItemReport<Company> report)
        {
          report.Observed<decimal>(label: "mean rating");
          report.Observed<decimal>(label: "mean ratin");
          report.Observed<decimal>(label: "rating should not be negative");
        }
        """
      )
    );

    AssertNoCompilerErrors(diagnostics);
    var unknown = diagnostics.WithId("FU200").Select(d => d.GetMessage()).ToList();
    Assert.That(unknown, Has.Count.EqualTo(2), string.Join("\n", unknown));
    Assert.That(
      unknown[0],
      Does.Contain("has no observation labelled \"mean ratin\"")
        .And.Contain("did you mean \"mean rating\"")
    );
    Assert.That(
      unknown[1],
      Does.Contain("has no observation labelled \"rating should not be negative\"")
    );
  }

  [Test]
  public async Task AnObservation_IsNotAnUntestedCheck_NorAnOutcomeLabel()
  {
    var diagnostics = await Analyze(
      ObservedCatalog(
        """
        [JsonFixture("a.json")]
        [Fails(label: "rating should not be negative")]
        [Passes(label: "mean rating")]
        public void Negative() { }
        """
      )
    );

    AssertNoCompilerErrors(diagnostics);
    Assert.That(diagnostics.WithId("FU201"), Is.Empty);
    Assert.That(
      diagnostics.WithId("FU200").Single().GetMessage(),
      Does.Contain("has no check labelled \"mean rating\"")
    );
  }

  /// <summary>A catalog whose Companies item declares one check and one observation.</summary>
  private static string ObservedCatalog(string tests) =>
    $$"""
      using System.Collections.Generic;
      using System.Linq;
      using Flowthru.Data.Catalog;
      using Flowthru.Data.Quality;
      using Flowthru.Step.Testing;

      namespace Sample
      {
        public partial class Catalog : CatalogAbstract
        {
          public IItem<IEnumerable<Company>> Companies =>
            Declare(
              Item.Of<IEnumerable<Company>>("Companies")
                .CheckEach(condition: c => c.Rating >= 0m, label: "rating should not be negative")
                .Observe(metric: rows => rows.Count(), label: "mean rating")
            );

          [FUnitItemTests(nameof(Companies))]
          public class CompaniesTests : FUnitCatalogContext
          {
      {{tests}}
          }
        }
      }
      """;

  // ── FU201: untested check ──────────────────────────────────────────────

  [Test]
  public async Task ACheckNoTestFails_IsReportedAtItsLabel()
  {
    var diagnostics = await Analyze(
      Catalog(
        """
        [JsonFixture("a.json")]
        [Fails(label: IdsUnique)]
        [Passes(label: "rating should not be negative")]
        public void DuplicateId() { }
        """
      )
    );

    AssertNoCompilerErrors(diagnostics);
    var fu201 = diagnostics.WithId("FU201").Single();
    Assert.That(fu201.Severity, Is.EqualTo(DiagnosticSeverity.Warning));
    Assert.That(
      fu201.GetMessage(),
      Is.EqualTo("No test of item 'Companies' fails the check \"rating should not be negative\"")
    );
    Assert.That(
      fu201
        .Location.SourceTree!.ToString()
        .Substring(fu201.Location.SourceSpan.Start, fu201.Location.SourceSpan.Length),
      Is.EqualTo("\"rating should not be negative\"")
    );
  }

  [Test]
  public async Task AnInMemoryTestAssertingAFailure_CountsAsFailingTheCheck()
  {
    var diagnostics = await Analyze(
      Catalog(
        """
        [JsonFixture("a.json")]
        [Fails(label: IdsUnique)]
        public void DuplicateId() { }

        [FUnitItemTest]
        public void NegativeRating() =>
          _ = Evaluate(new[] { new Company("C1", -1m) }).FailedOnly(label: "rating should not be negative");
        """
      )
    );

    AssertNoCompilerErrors(diagnostics);
    Assert.That(diagnostics.WithId("FU201"), Is.Empty);
  }

  [Test]
  public async Task AnItemWithNoTestClass_IsNotReported()
  {
    var diagnostics = await Analyze(
      """
      using System.Collections.Generic;
      using Flowthru.Data.Catalog;

      namespace Sample
      {
        public partial class Catalog : CatalogAbstract
        {
          public IItem<IEnumerable<Company>> Companies =>
            Declare(
              Item.Of<IEnumerable<Company>>("Companies")
                .CheckEach(condition: c => c.Rating >= 0m, label: "rating should not be negative")
            );
        }
      }
      """
    );

    AssertNoCompilerErrors(diagnostics);
    Assert.That(diagnostics.WithId("FU201"), Is.Empty);
  }

  // ── FU202: fixture format can't hold the item ──────────────────────────

  /// <summary>A catalog with an item of type <paramref name="itemType"/> and one test using <paramref name="fixture"/>.</summary>
  private static string FormatCatalog(string itemType, string fixture) =>
    $$"""
      using System.Collections.Generic;
      using Flowthru.Data.Catalog;
      using Flowthru.Step.Testing;

      namespace Sample
      {
        public sealed class Plain { }

        [System.AttributeUsage(System.AttributeTargets.Method)]
        public sealed class YamlFixtureAttribute : FixtureAttribute
        {
          public YamlFixtureAttribute(string path) : base(path, "") { }
        }

        public partial class Catalog : CatalogAbstract
        {
          public IItem<{{itemType}}> Subject => Declare(Item.Of<{{itemType}}>("Subject"));

          [FUnitItemTests(nameof(Subject))]
          public class SubjectTests : FUnitCatalogContext
          {
            {{fixture}}
            public void Typical() { }
          }
        }
      }
      """;

  [TestCase(
    "IEnumerable<Order>",
    "[CsvFixture(\"orders.csv\")]",
    "CsvFixture can't hold item 'Subject': Order isn't a flat [FlowthruSchema] record"
  )]
  [TestCase(
    "Company",
    "[CsvFixture(\"company.csv\")]",
    "CsvFixture can't hold item 'Subject': it holds rows, and the item holds a single Company"
  )]
  [TestCase(
    "IEnumerable<Plain>",
    "[JsonFixture(\"plain.json\")]",
    "JsonFixture can't hold item 'Subject': Plain isn't a [FlowthruSchema] record"
  )]
  [TestCase(
    "Company",
    "[ExcelFixture(\"company.xlsx\")]",
    "ExcelFixture can't hold item 'Subject': it holds rows, and the item holds a single Company"
  )]
  [TestCase(
    "IEnumerable<Order>",
    "[ExcelFixture(\"orders.xlsx\", Sheet = \"Orders\")]",
    "ExcelFixture can't hold item 'Subject': Order isn't a flat [FlowthruSchema] record"
  )]
  [TestCase(
    "Company",
    "[ParquetFixture(\"company.parquet\")]",
    "ParquetFixture can't hold item 'Subject': it holds rows, and the item holds a single Company"
  )]
  [TestCase(
    "IEnumerable<Order>",
    "[ParquetFixture(\"orders.parquet\")]",
    "ParquetFixture can't hold item 'Subject': Order isn't a flat [FlowthruSchema] record"
  )]
  [TestCase(
    "IEnumerable<Company>",
    "[XmlFixture(\"companies.xml\")]",
    "XmlFixture can't hold item 'Subject': it holds a single value, and the item holds rows of Company"
  )]
  [TestCase(
    "Plain",
    "[XmlFixture(\"plain.xml\")]",
    "XmlFixture can't hold item 'Subject': Plain isn't a [FlowthruSchema] record"
  )]
  public async Task AFixtureFormatThatCantHoldTheItem_IsABuildError(
    string itemType,
    string fixture,
    string message
  )
  {
    var diagnostics = await Analyze(FormatCatalog(itemType, fixture));

    AssertNoCompilerErrors(diagnostics);
    var fu202 = diagnostics.WithId("FU202").Single();
    Assert.That(fu202.Severity, Is.EqualTo(DiagnosticSeverity.Error));
    Assert.That(fu202.GetMessage(), Is.EqualTo(message));
  }

  [TestCase("IEnumerable<Company>", "[CsvFixture(\"companies.csv\")]")]
  [TestCase("IEnumerable<Order>", "[JsonFixture(\"orders.json\")]")]
  [TestCase("Order", "[JsonFixture(\"order.json\")]")]
  [TestCase("IEnumerable<Plain>", "[YamlFixture(\"plain.yaml\")]")]
  [TestCase("IEnumerable<Company>", "[ExcelFixture(\"companies.xlsx\", Sheet = \"Companies\")]")]
  [TestCase("IEnumerable<Company>", "[ParquetFixture(\"companies.parquet\")]")]
  [TestCase("Order", "[XmlFixture(\"order.xml\")]")]
  public async Task AFixtureFormatThatCanHoldTheItem_OrDeclaresNoRule_IsQuiet(
    string itemType,
    string fixture
  )
  {
    var diagnostics = await Analyze(FormatCatalog(itemType, fixture));

    AssertNoCompilerErrors(diagnostics);
    Assert.That(diagnostics.WithId("FU202"), Is.Empty);
  }

  // ── FU203–FU205: test shape ────────────────────────────────────────────

  [Test]
  public async Task APublicMethodWithNeitherFixtureNorInlineMarker_IsNotATest()
  {
    var diagnostics = await Analyze(
      Catalog(
        """
        [JsonFixture("a.json")]
        [Fails(label: IdsUnique)]
        [Fails(label: "rating should not be negative")]
        public void DuplicateId() { }

        public void ForgotTheFixture() { }

        [Fails(label: IdsUnique)]
        internal void ForgotTheFixtureToo() { }

        private static Company Helper() => new Company("C1", 0m);
        public override string ToString() => "";
        """
      )
    );

    AssertNoCompilerErrors(diagnostics);
    Assert.That(
      diagnostics.WithId("FU203").Select(d => d.GetMessage()),
      Is.EquivalentTo(
        new[]
        {
          "'ForgotTheFixture' is not a test: add a fixture attribute ([JsonFixture], …) or [FUnitItemTest]",
          "'ForgotTheFixtureToo' is not a test: add a fixture attribute ([JsonFixture], …) or [FUnitItemTest]",
        }
      )
    );
    Assert.That(
      diagnostics.WithId("FU203").First().Severity,
      Is.EqualTo(DiagnosticSeverity.Warning)
    );
  }

  [Test]
  public async Task AnInlineTestWithAFixture_IgnoresTheFixture()
  {
    var diagnostics = await Analyze(
      Catalog(
        """
        [FUnitItemTest]
        [JsonFixture("a.json")]
        [Fails(label: IdsUnique)]
        [Fails(label: "rating should not be negative")]
        public void Both() { }
        """
      )
    );

    AssertNoCompilerErrors(diagnostics);
    var fu204 = diagnostics.WithId("FU204").Single();
    Assert.That(fu204.Severity, Is.EqualTo(DiagnosticSeverity.Warning));
    Assert.That(
      fu204.GetMessage(),
      Is.EqualTo(
        "'Both' is marked [FUnitItemTest], so its fixture attributes are ignored; remove [FUnitItemTest] to run it against the fixtures"
      )
    );
    // The fix (dropping [FUnitItemTest]) also makes the outcomes count; one warning is enough.
    Assert.That(diagnostics.WithId("FU205"), Is.Empty);
  }

  [Test]
  public async Task OutcomeAttributesOnAnInlineTest_AreIgnored()
  {
    var diagnostics = await Analyze(
      Catalog(
        """
        [JsonFixture("a.json")]
        [Fails(label: IdsUnique)]
        [Fails(label: "rating should not be negative")]
        public void DuplicateId() { }

        [FUnitItemTest]
        [Fails(label: IdsUnique)]
        public void InMemory() { }
        """
      )
    );

    AssertNoCompilerErrors(diagnostics);
    var fu205 = diagnostics.WithId("FU205").Single();
    Assert.That(fu205.Severity, Is.EqualTo(DiagnosticSeverity.Warning));
    Assert.That(
      fu205.GetMessage(),
      Is.EqualTo(
        "'InMemory' is marked [FUnitItemTest], so [Fails] is ignored; assert on the report Evaluate returns instead"
      )
    );
  }

  [Test]
  public async Task FailsToLoadOnAnInlineTest_IsIgnored()
  {
    var diagnostics = await Analyze(
      Catalog(
        """
        [JsonFixture("a.json")]
        [Fails(label: IdsUnique)]
        [Fails(label: "rating should not be negative")]
        public void DuplicateId() { }

        [FUnitItemTest]
        [FailsToLoad]
        public void InMemory() { }
        """
      )
    );

    AssertNoCompilerErrors(diagnostics);
    Assert.That(
      diagnostics.WithId("FU205").Single().GetMessage(),
      Does.StartWith("'InMemory' is marked [FUnitItemTest], so [FailsToLoad] is ignored")
    );
  }

  [Test]
  public async Task FailsToLoadWithoutAFixture_IsNotATest()
  {
    var diagnostics = await Analyze(
      Catalog(
        """
        [JsonFixture("a.json")]
        [Fails(label: IdsUnique)]
        [Fails(label: "rating should not be negative")]
        public void DuplicateId() { }

        [FailsToLoad]
        internal void ForgotTheFixture() { }
        """
      )
    );

    AssertNoCompilerErrors(diagnostics);
    Assert.That(
      diagnostics.WithId("FU203").Select(d => d.GetMessage()),
      Is.EqualTo(
        new[]
        {
          "'ForgotTheFixture' is not a test: add a fixture attribute ([JsonFixture], …) or [FUnitItemTest]",
        }
      )
    );
  }

  // ── FU207: [FailsToLoad] with an outcome of a declared check ───────────

  [Test]
  public async Task FailsToLoad_WithAnOutcomeOfADeclaredCheck_NeverHolds()
  {
    var diagnostics = await Analyze(
      Catalog(
        """
        [JsonFixture("a.json")]
        [Fails(label: IdsUnique)]
        [Fails(label: "rating should not be negative")]
        public void DuplicateId() { }

        [JsonFixture("missing.json")]
        [FailsToLoad]
        [Fails(label: IdsUnique)]
        [Passes(label: "rating should not be negative")]
        [Skips(label: IdsUnique)]
        public void Missing() { }
        """
      )
    );

    AssertNoCompilerErrors(diagnostics);
    var fu207 = diagnostics.WithId("FU207").ToList();
    Assert.That(
      fu207.Select(d => d.GetMessage()),
      Is.EquivalentTo(
        new[]
        {
          "'Missing' declares [FailsToLoad], so \"ids should be unique\" never runs and [Fails] can't hold",
          "'Missing' declares [FailsToLoad], so \"rating should not be negative\" never runs and [Passes] can't hold",
        }
      )
    );
    Assert.That(fu207.First().Severity, Is.EqualTo(DiagnosticSeverity.Error));
  }

  [Test]
  public async Task FailsToLoad_WithAnOutcomeOfABuiltin_IsAllowed()
  {
    // The built-ins run before the load: one can pass, and the last fails with the load error.
    var diagnostics = await Analyze(
      Catalog(
        """
        [JsonFixture("a.json")]
        [Fails(label: IdsUnique)]
        [Fails(label: "rating should not be negative")]
        public void DuplicateId() { }

        [JsonFixture("malformed.json")]
        [FailsToLoad]
        [Passes(label: BuiltinChecks.ShouldExist)]
        [Fails(label: BuiltinChecks.ShouldConformToSchema)]
        public void Malformed() { }
        """
      )
    );

    AssertNoCompilerErrors(diagnostics);
    Assert.That(diagnostics.WithId("FU207"), Is.Empty);
  }

  [Test]
  public async Task ChecksDeclaredInACheckGroup_AreAttributed()
  {
    var diagnostics = await Analyze(
      """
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
                .CheckGroup(at: 1, group: g => g
                  .CheckEach(condition: c => c.Rating >= 0m, label: "rating should not be negative")
                  .Check(condition: r => r.RowCount(), label: "ids should be unique"))
            );

          [FUnitItemTests(nameof(Companies))]
          public class CompaniesTests : FUnitCatalogContext
          {
            [JsonFixture("a.json")]
            [Fails(label: "ids should be unique")]
            [Skips(label: "rating should not be negativ")]
            public void DuplicateId() { }
          }
        }
      }
      """
    );

    AssertNoCompilerErrors(diagnostics);
    Assert.That(
      diagnostics.WithId("FU200").Single().Properties[ItemTestAnalyzer.SuggestionProperty],
      Is.EqualTo("rating should not be negative")
    );
    Assert.That(
      diagnostics.WithId("FU201").Single().GetMessage(),
      Does.Contain("rating should not be negative")
    );
  }

  [Test]
  public async Task ChecksAddedByAHelperMethod_KeepTheAnalyzerQuiet()
  {
    var diagnostics = await Analyze(
      """
      using System.Collections.Generic;
      using Flowthru.Data.Catalog;
      using Flowthru.Step.Testing;

      namespace Sample
      {
        public static class SharedChecks
        {
          public static ItemAnchor<IEnumerable<Company>, TEnv> WithIdChecks<TEnv>(
            this ItemAnchor<IEnumerable<Company>, TEnv> item) =>
            item.CheckEach(condition: c => c.Id.Length > 0, label: "ids should not be blank");
        }

        public partial class Catalog : CatalogAbstract
        {
          public IItem<IEnumerable<Company>> Companies =>
            Declare(
              Item.Of<IEnumerable<Company>>("Companies")
                .CheckEach(condition: c => c.Rating >= 0m, label: "rating should not be negative")
                .WithIdChecks()
            );

          [FUnitItemTests(nameof(Companies))]
          public class CompaniesTests : FUnitCatalogContext
          {
            [JsonFixture("a.json")]
            [Fails(label: "ids should not be blank")]
            public void BlankId() { }
          }
        }
      }
      """
    );

    AssertNoCompilerErrors(diagnostics);
    Assert.That(diagnostics.Where(d => d.Id.StartsWith("FU2")), Is.Empty);
  }

  [Test]
  public async Task AHelperInAFlowthruNamespace_IsStillTheUsersHelper()
  {
    // Framework code is Flowthru's assemblies, not the Flowthru.* namespace.
    var diagnostics = await Analyze(
      """
      using System.Collections.Generic;
      using Flowthru.Data.Catalog;
      using Flowthru.Step.Testing;

      namespace Flowthru.Shared
      {
        public static class SharedChecks
        {
          public static ItemAnchor<IEnumerable<Sample.Company>, TEnv> WithIdChecks<TEnv>(
            this ItemAnchor<IEnumerable<Sample.Company>, TEnv> item) =>
            item.CheckEach(condition: c => c.Id.Length > 0, label: "ids should not be blank");
        }
      }

      namespace Sample
      {
        using Flowthru.Shared;

        public partial class Catalog : CatalogAbstract
        {
          public IItem<IEnumerable<Company>> Companies =>
            Declare(
              Item.Of<IEnumerable<Company>>("Companies")
                .CheckEach(condition: c => c.Rating >= 0m, label: "rating should not be negative")
                .WithIdChecks()
            );

          [FUnitItemTests(nameof(Companies))]
          public class CompaniesTests : FUnitCatalogContext
          {
            [JsonFixture("a.json")]
            [Fails(label: "ids should not be blank")]
            public void BlankId() { }
          }
        }
      }
      """
    );

    AssertNoCompilerErrors(diagnostics);
    Assert.That(diagnostics.Where(d => d.Id.StartsWith("FU2")), Is.Empty);
  }

  [Test]
  public async Task ALabelThatIsNotAConstant_KeepsTheAnalyzerQuiet()
  {
    var diagnostics = await Analyze(
      """
      using System.Collections.Generic;
      using Flowthru.Data.Catalog;
      using Flowthru.Step.Testing;

      namespace Sample
      {
        public partial class Catalog : CatalogAbstract
        {
          private static readonly string Threshold = "0";

          public IItem<IEnumerable<Company>> Companies =>
            Declare(
              Item.Of<IEnumerable<Company>>("Companies")
                .CheckEach(condition: c => c.Rating >= 0m, label: $"rating should be at least {Threshold}")
            );

          [FUnitItemTests(nameof(Companies))]
          public class CompaniesTests : FUnitCatalogContext
          {
            [JsonFixture("a.json")]
            [Fails(label: "rating should be at least 0")]
            public void Negative() { }
          }
        }
      }
      """
    );

    AssertNoCompilerErrors(diagnostics);
    Assert.That(diagnostics.Where(d => d.Id.StartsWith("FU2")), Is.Empty);
  }

  [Test]
  public async Task AReworkedLabel_SuggestsTheOnlyCheckNoTestNames()
  {
    // "rating should not be negative" was reworded to the check below: too far
    // to be a typo, but it's the one check no test names any more.
    var diagnostics = await Analyze(
      """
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
                .CheckEach(condition: c => c.Rating >= 0m, label: "every company rating should be zero or more")
                .CheckEach(condition: c => c.Id.Length > 0, label: "ids should not be blank")
            );

          [FUnitItemTests(nameof(Companies))]
          public class CompaniesTests : FUnitCatalogContext
          {
            [JsonFixture("a.json")]
            [Fails(label: "rating should not be negative")]
            public void NegativeRating() { }

            [JsonFixture("b.json")]
            [Fails(label: "ids should not be blank")]
            public void BlankId() { }
          }
        }
      }
      """
    );

    AssertNoCompilerErrors(diagnostics);
    var fu200 = diagnostics.WithId("FU200").Single();
    Assert.That(
      fu200.Properties[ItemTestAnalyzer.SuggestionProperty],
      Is.EqualTo("every company rating should be zero or more")
    );
  }

  [Test]
  public async Task LabelsInTheTestBody_AreCheckedToo()
  {
    var diagnostics = await Analyze(
      Catalog(
        """
        [JsonFixture("a.json")]
        [Fails(label: IdsUnique)]
        public void DuplicateId(ItemReport<Company> report)
        {
          _ = report[label: "ids should be unique"];
          _ = report[label: BuiltinChecks.ShouldExist];
          _ = report.Skipped(label: "rating should not be negativ");
        }

        [FUnitItemTest]
        public void InMemory()
        {
          var report = Evaluate(new[] { new Company("C1", -1m) });
          _ = report.FailedOnly(label: "rating should not be negative");
          _ = report.Passed(label: BuiltinChecks.ShouldExist);
        }
        """
      )
    );

    AssertNoCompilerErrors(diagnostics);
    // In-memory rows have no storage, so built-in checks aren't reported there.
    Assert.That(
      diagnostics.WithId("FU200").Select(d => d.GetMessage()),
      Is.EquivalentTo(
        new[]
        {
          "Item 'Companies' has no check labelled \"rating should not be negativ\"; did you mean \"rating should not be negative\"?",
          "Item 'Companies' has no check labelled \"should exist\".",
        }
      )
    );
  }

  // ── FU206: fixture test signature ──────────────────────────────────────

  [TestCase("")]
  [TestCase("ItemReport<Company> report")]
  [TestCase("ItemReport report")]
  public async Task AFixtureTestTakingNothingOrTheReport_IsQuiet(string parameters)
  {
    var diagnostics = await Analyze(
      Catalog(
        $$"""
        [JsonFixture("a.json")]
        [Fails(label: IdsUnique)]
        [Fails(label: "rating should not be negative")]
        public void DuplicateId({{parameters}}) { }
        """
      )
    );

    AssertNoCompilerErrors(diagnostics);
    Assert.That(diagnostics.WithId("FU206"), Is.Empty);
  }

  [TestCase("int count")]
  [TestCase("string name")]
  [TestCase("ItemReport<Company> report, int count")]
  [TestCase("ref ItemReport report")]
  public async Task AFixtureTestWithAnyOtherSignature_IsReported(string parameters)
  {
    var diagnostics = await Analyze(
      Catalog(
        $$"""
        [JsonFixture("a.json")]
        [Fails(label: IdsUnique)]
        [Fails(label: "rating should not be negative")]
        public void DuplicateId({{parameters}}) { }
        """
      )
    );

    AssertNoCompilerErrors(diagnostics);
    var fu206 = diagnostics.WithId("FU206").Single();
    Assert.That(fu206.Severity, Is.EqualTo(DiagnosticSeverity.Error));
    Assert.That(
      fu206.GetMessage(),
      Is.EqualTo(
        "Fixture test 'DuplicateId' must take no parameters or one ItemReport<TRow>; FUnit has nothing else to pass it"
      )
    );
  }

  [Test]
  public async Task AnInlineTestWithParameters_IsNotFu206()
  {
    // The generated runner calls an inline test with no arguments, so a
    // parameter there is already a compile error.
    var diagnostics = await Analyze(
      Catalog(
        """
        [JsonFixture("a.json")]
        [Fails(label: IdsUnique)]
        [Fails(label: "rating should not be negative")]
        public void DuplicateId() { }

        [FUnitItemTest]
        public void InMemory(int count) { }
        """
      )
    );

    Assert.That(diagnostics.WithId("FU206"), Is.Empty);
  }
}
