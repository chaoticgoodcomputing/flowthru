using Flowthru.Core.CodeFixes;
using Flowthru.Core.SourceGenerators.Schema.Column;
using Flowthru.Tests.Helpers;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp.Testing;
using Microsoft.CodeAnalysis.Testing;

namespace Flowthru.Core.CodeFixes.Tests;

/// <summary>
/// Tests for FT1006: two <c>[FlowthruColumn]</c> declarations of one NewType
/// give it different definitions; the fix removes one.
/// </summary>
[TestFixture]
[Category("CodeFixes")]
public class Ft1006Tests
{
  private const string Stubs = """
    namespace System.Runtime.CompilerServices
    {
        internal static class IsExternalInit { }
    }

    namespace Flowthru.Data.Schema
    {
        [System.AttributeUsage(System.AttributeTargets.Property)]
        public sealed class FlowthruColumnAttribute : System.Attribute
        {
            public FlowthruColumnAttribute(System.Type backingType) { }
            public string? Definition { get; set; }
        }
    }

    namespace TestProject
    {
        public readonly record struct CompanyId(string Value);
    }
    """;

  private static string Schemas(string company, string review) =>
    Stubs
    + $$"""

      #nullable enable
      namespace TestProject
      {
          using Flowthru.Data.Schema;

          public class Company
          {
              {{company}}
              public CompanyId Id { get; init; }
          }

          public class Review
          {
              {{review}}
              public CompanyId? CompanyId { get; init; }
          }
      }
      """;

  [Test]
  public async Task ConflictingDefinitions_AreReported_AndTheFixRemovesOne()
  {
    var source = Schemas(
      """[FlowthruColumn(typeof(string), {|#0:Definition = "https://a.example/CompanyId"|})]""",
      """[FlowthruColumn(typeof(string), {|#1:Definition = "https://b.example/CompanyId"|})]"""
    );
    var fixedSource = Schemas(
      """[FlowthruColumn(typeof(string))]""",
      """[FlowthruColumn(typeof(string), Definition = "https://b.example/CompanyId")]"""
    );
    var expected = new[] { 0, 1 }
      .Select(i =>
        new DiagnosticResult(ColumnGeneratorDiagnostics.ConflictingDefinition)
          .WithLocation(i)
          .WithArguments(
            "CompanyId",
            "\"https://a.example/CompanyId\", \"https://b.example/CompanyId\""
          )
      )
      .ToArray();

    var test = new CSharpCodeFixTest<
      ColumnDefinitionConflictAnalyzer,
      Ft1006RemoveConflictingDefinitionFix,
      NUnit4Verifier
    >
    {
      TestCode = source,
      FixedCode = fixedSource,
      CodeActionIndex = 0,
      // The fix is offered at each site; FixOne applies it at the first.
      // A compilation-end diagnostic is non-local; the IDE still offers its fix.
      CodeFixTestBehaviors =
        CodeFixTestBehaviors.FixOne
        | CodeFixTestBehaviors.SkipFixAllCheck
        | CodeFixTestBehaviors.SkipLocalDiagnosticCheck,
    };
    test.ExpectedDiagnostics.AddRange(expected);
    test.FixedState.ExpectedDiagnostics.Clear();
    await test.RunAsync();
  }

  private static string Schema(string name, string property) =>
    $$"""
      #nullable enable
      namespace TestProject
      {
          using Flowthru.Data.Schema;

          public class {{name}}
          {
              {{property}}
          }
      }
      """;

  [Test]
  public async Task FixAll_AcrossDocuments_KeepsTheLastDefinitionOfEachNewType()
  {
    // Each fix removes the first definition, so the last one stands; Fix All
    // in any scope lands on the same code. The verifier skips Fix All when a
    // fix offers none, so require one first.
    Assert.That(
      new Ft1006RemoveConflictingDefinitionFix().GetFixAllProvider()?.GetSupportedFixAllScopes(),
      Does.Contain(FixAllScope.Solution)
    );
    var stubs =
      Stubs + "\nnamespace TestProject { public readonly record struct RegionId(string Value); }\n";
    const string companyA = "\"https://a.example/CompanyId\"";
    const string companyB = "\"https://b.example/CompanyId\"";
    const string companyC = "\"https://c.example/CompanyId\"";
    const string regionA = "\"https://a.example/RegionId\"";
    const string regionB = "\"https://b.example/RegionId\"";

    string Company(string definition) =>
      $"[FlowthruColumn(typeof(string){definition})] public CompanyId Id {{ get; init; }}";
    string Region(string definition) =>
      $"[FlowthruColumn(typeof(string){definition})] public RegionId? Region {{ get; init; }}";

    var test = new CSharpCodeFixTest<
      ColumnDefinitionConflictAnalyzer,
      Ft1006RemoveConflictingDefinitionFix,
      NUnit4Verifier
    >
    {
      CodeFixTestBehaviors = CodeFixTestBehaviors.SkipLocalDiagnosticCheck,
    };
    test.TestState.Sources.Add(("/0/Stubs.cs", stubs));
    test.TestState.Sources.Add(
      ("/0/A.cs", Schema("A", Company($", {{|#0:Definition = {companyA}|}}")))
    );
    test.TestState.Sources.Add(
      (
        "/0/B.cs",
        Schema(
          "B",
          Company($", {{|#1:Definition = {companyB}|}}")
            + "\n"
            + Region($", {{|#2:Definition = {regionA}|}}")
        )
      )
    );
    test.TestState.Sources.Add(
      (
        "/0/C.cs",
        Schema(
          "C",
          Company($", {{|#3:Definition = {companyC}|}}")
            + "\n"
            + Region($", {{|#4:Definition = {regionB}|}}")
        )
      )
    );
    var companies = $"{companyA}, {companyB}, {companyC}";
    var regions = $"{regionA}, {regionB}";
    test.ExpectedDiagnostics.AddRange(
      new[]
      {
        (0, "CompanyId", companies),
        (1, "CompanyId", companies),
        (3, "CompanyId", companies),
      }
        .Concat(new[] { (2, "RegionId", regions), (4, "RegionId", regions) })
        .Select(e =>
          new DiagnosticResult(ColumnGeneratorDiagnostics.ConflictingDefinition)
            .WithLocation(e.Item1)
            .WithArguments(e.Item2, e.Item3)
        )
    );

    foreach (var state in new[] { test.FixedState, test.BatchFixedState })
    {
      state.Sources.Add(("/0/Stubs.cs", stubs));
      state.Sources.Add(("/0/A.cs", Schema("A", Company(""))));
      state.Sources.Add(("/0/B.cs", Schema("B", Company("") + "\n" + Region(""))));
      state.Sources.Add(
        (
          "/0/C.cs",
          Schema(
            "C",
            Company($", Definition = {companyC}") + "\n" + Region($", Definition = {regionB}")
          )
        )
      );
    }
    await test.RunAsync();
  }

  [Test]
  public async Task FixAll_AcrossProjects_KeepsEachProjectsLastDefinition()
  {
    // Each project keeps its own last definition: a NewType's definitions
    // conflict only within a project.
    const string first = "\"https://a.example/CompanyId\"";
    const string second = "\"https://b.example/CompanyId\"";
    const string third = "\"https://c.example/CompanyId\"";

    string Company(string definition) =>
      $"[FlowthruColumn(typeof(string){definition})] public CompanyId Id {{ get; init; }}";

    var test = new CSharpCodeFixTest<
      ColumnDefinitionConflictAnalyzer,
      Ft1006RemoveConflictingDefinitionFix,
      NUnit4Verifier
    >
    {
      CodeFixTestBehaviors = CodeFixTestBehaviors.SkipLocalDiagnosticCheck,
    };
    var other = new ProjectState("Other", Microsoft.CodeAnalysis.LanguageNames.CSharp, "/1/", "cs");
    test.TestState.Sources.Add(("/0/Stubs.cs", Stubs));
    test.TestState.Sources.Add(
      ("/0/A.cs", Schema("A", Company($", {{|#0:Definition = {first}|}}")))
    );
    test.TestState.Sources.Add(
      ("/0/B.cs", Schema("B", Company($", {{|#1:Definition = {second}|}}")))
    );
    test.TestState.AdditionalProjects.Add("Other", other);
    other.Sources.Add(("/1/Stubs.cs", Stubs));
    other.Sources.Add(("/1/A.cs", Schema("A", Company($", {{|#2:Definition = {second}|}}"))));
    other.Sources.Add(("/1/B.cs", Schema("B", Company($", {{|#3:Definition = {third}|}}"))));
    test.ExpectedDiagnostics.AddRange(
      new[]
      {
        (0, $"{first}, {second}"),
        (1, $"{first}, {second}"),
        (2, $"{second}, {third}"),
        (3, $"{second}, {third}"),
      }.Select(e =>
        new DiagnosticResult(ColumnGeneratorDiagnostics.ConflictingDefinition)
          .WithLocation(e.Item1)
          .WithArguments("CompanyId", e.Item2)
      )
    );

    foreach (var state in new[] { test.FixedState, test.BatchFixedState })
    {
      state.Sources.Add(("/0/Stubs.cs", Stubs));
      state.Sources.Add(("/0/A.cs", Schema("A", Company(""))));
      state.Sources.Add(("/0/B.cs", Schema("B", Company($", Definition = {second}"))));
      var fixedOther = new ProjectState(
        "Other",
        Microsoft.CodeAnalysis.LanguageNames.CSharp,
        "/1/",
        "cs"
      );
      fixedOther.Sources.Add(("/1/Stubs.cs", Stubs));
      fixedOther.Sources.Add(("/1/A.cs", Schema("A", Company(""))));
      fixedOther.Sources.Add(("/1/B.cs", Schema("B", Company($", Definition = {third}"))));
      state.AdditionalProjects.Add("Other", fixedOther);
    }
    await test.RunAsync();
  }

  [Test]
  public async Task OneDefinition_RepeatedOrWrittenOnce_IsFine()
  {
    var source = Schemas(
      """[FlowthruColumn(typeof(string), Definition = "https://a.example/CompanyId")]""",
      """[FlowthruColumn(typeof(string))]"""
    );

    await new CSharpAnalyzerTest<ColumnDefinitionConflictAnalyzer, NUnit4Verifier>
    {
      TestCode = source,
    }.RunAsync();
  }
}
